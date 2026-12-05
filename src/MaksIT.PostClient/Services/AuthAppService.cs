using Microsoft.Extensions.Logging;
using MaksIT.Core.Sagas;
using MaksIT.PostClient.Contracts.Auth;
using MaksIT.PostClient.Engine.Auth;
using MaksIT.PostClient.Engine.Mail;
using MaksIT.PostClient.Shared.Auth;
using MaksIT.PostClient.Shared.Config;
using MaksIT.Results;


namespace MaksIT.PostClient.Services;


public interface IAuthAppService {
  Result<LoginUrlResponse> LoginUrl(string kind);

  Task<Result<AuthCompleteResponse>> CompleteAsync(
    AuthCompleteRequest request,
    CancellationToken cancellationToken = default);
}


public sealed class AuthAppService(
  ILogger<AuthAppService> logger,
  IMailAuthService auth,
  ConfigurationFileService files,
  MailSyncEngine engine
) : IAuthAppService {
  public Result<LoginUrlResponse> LoginUrl(string kind) =>
    Result<LoginUrlResponse>.Ok(new LoginUrlResponse { Url = auth.DesktopLoginUrl(kind) });

  public async Task<Result<AuthCompleteResponse>> CompleteAsync(
    AuthCompleteRequest request,
    CancellationToken cancellationToken = default) {
    if (request is null || string.IsNullOrWhiteSpace(request.MailboxId))
      return Result<AuthCompleteResponse>.BadRequest(null, "MailboxId is required.");

    var mailboxId = request.MailboxId.Trim();
    var configuration = files.Reload();
    var box = configuration.FindMailbox(mailboxId);
    var priorNeedsReauth = box?.NeedsReauth ?? false;
    var priorShared = box?.Shared ?? true;
    var priorAddress = box?.Address ?? "";
    var hadTokens = auth.HasTokens(mailboxId);

    var sagaContext = new LocalSagaContext();
    sagaContext.Set("mailboxId", mailboxId);
    sagaContext.Set("priorNeedsReauth", priorNeedsReauth);
    sagaContext.Set("priorShared", priorShared);
    sagaContext.Set("priorAddress", priorAddress);
    sagaContext.Set("hadTokens", hadTokens);

    var sagaBuilder = new LocalSagaBuilder(logger);
    sagaBuilder.AddStep(
      name: "Step1. Complete Hub sign-in",
      execute: async (ctx, ct) => {
        var completed = await auth.CompleteHubSignInAsync(
          request.Json ?? "",
          request.AuthKind ?? "",
          ct).ConfigureAwait(false);
        ctx.Set("completed", completed);
        return completed;
      },
      outputKey: "completed");

    sagaBuilder.AddStep(
      name: "Step2. Save Hub tokens",
      execute: (ctx, _) => {
        var completed = ctx.Get<Result<OAuthTokenSet>>("completed");
        if (completed is null || !completed.IsSuccess || completed.Value is null) {
          var err = completed?.ToResultOfType<AuthCompleteResponse>(null)
            ?? Result<AuthCompleteResponse>.UnprocessableEntity(null, "Hub sign-in failed.");
          ctx.Set("final", err);
          return Task.FromResult(err);
        }

        var saved = auth.SaveTokens(mailboxId, completed.Value);
        ctx.Set("tokensSaved", saved.IsSuccess);
        if (!saved.IsSuccess) {
          var err = saved.ToResultOfType<AuthCompleteResponse>(null);
          ctx.Set("final", err);
          return Task.FromResult(err);
        }

        return Task.FromResult(Result<AuthCompleteResponse>.Ok(new AuthCompleteResponse {
          Email = completed.Value.Email,
          Provider = completed.Value.Provider
        }));
      },
      outputKey: "savedResponse");

    sagaBuilder.AddStep(
      name: "Step3. Update mailbox and request pass",
      execute: (ctx, _) => {
        var savedResponse = ctx.Get<Result<AuthCompleteResponse>>("savedResponse");
        if (savedResponse is null || !savedResponse.IsSuccess) {
          ctx.Set("final", savedResponse
            ?? Result<AuthCompleteResponse>.InternalServerError(null, "Token save produced no result."));
          return Task.FromResult(ctx.Get<Result<AuthCompleteResponse>>("final")!);
        }

        var completed = ctx.Get<Result<OAuthTokenSet>>("completed");
        var configurationToSave = files.Reload();
        var target = configurationToSave.FindMailbox(mailboxId);
        if (target is not null) {
          ctx.Set("configSaved", true);
          target.NeedsReauth = false;
          target.Shared = true;
          if (!string.IsNullOrWhiteSpace(completed?.Value?.Email))
            target.Address = completed.Value.Email;
          files.Save(configurationToSave);
        }

        engine.RequestPass();
        ctx.Set("final", savedResponse);
        return Task.FromResult(savedResponse);
      });

    await sagaBuilder.Build().ExecuteAsync(sagaContext, cancellationToken).ConfigureAwait(false);

    var final = sagaContext.Get<Result<AuthCompleteResponse>>("final")
      ?? sagaContext.Get<Result<AuthCompleteResponse>>("savedResponse");
    if (final is null)
      return Result<AuthCompleteResponse>.InternalServerError(null, "Auth saga produced no result.");

    if (!final.IsSuccess) {
      logger.LogWarning("Auth complete saga failed for mailbox {MailboxId}; compensating", mailboxId);
      if (sagaContext.Get<bool>("tokensSaved") && !sagaContext.Get<bool>("hadTokens"))
        auth.DeleteTokens(mailboxId);

      if (sagaContext.Get<bool>("configSaved")) {
        var rollback = files.Reload();
        var target = rollback.FindMailbox(mailboxId);
        if (target is not null) {
          target.NeedsReauth = sagaContext.Get<bool>("priorNeedsReauth");
          target.Shared = sagaContext.Get<bool>("priorShared");
          target.Address = sagaContext.Get<string>("priorAddress") ?? target.Address;
          files.Save(rollback);
        }
      }
    }

    return final;
  }
}
