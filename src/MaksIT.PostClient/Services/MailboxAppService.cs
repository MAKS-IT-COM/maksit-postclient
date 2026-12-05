using System.Text.Json;
using Microsoft.Extensions.Logging;
using MaksIT.Core.Sagas;
using MaksIT.PostClient.Engine.Auth;
using MaksIT.PostClient.Engine.Mail;
using MaksIT.PostClient.Shared.App;
using MaksIT.PostClient.Shared.Archive;
using MaksIT.PostClient.Shared.Auth;
using MaksIT.PostClient.Shared.Config;
using MaksIT.PostClient.Shared.Mail;
using MaksIT.Results;


namespace MaksIT.PostClient.Services;


public interface IMailboxAppService {
  Result<IReadOnlyList<MailboxAccount>> List();

  Task<Result<MailboxAccount>> UpsertAsync(
    MailboxAccount box,
    CancellationToken cancellationToken = default);

  Result Delete(string id);

  Task<Result<MailboxQuota?>> GetQuotaAsync(string id, CancellationToken cancellationToken = default);

  Result<MailboxAccount> ClearReauth(string id);
}


public sealed class MailboxAppService(
  ILogger<MailboxAppService> logger,
  ConfigurationFileService files,
  ISecretStore secrets,
  IMailAuthService auth,
  MailHostOperations host
) : IMailboxAppService {
  private static readonly JsonSerializerOptions CloneJson = new() {
    PropertyNameCaseInsensitive = true
  };

  public Result<IReadOnlyList<MailboxAccount>> List() {
    files.Reload();
    return Result<IReadOnlyList<MailboxAccount>>.Ok(files.Current.Mailboxes);
  }

  public async Task<Result<MailboxAccount>> UpsertAsync(
    MailboxAccount box,
    CancellationToken cancellationToken = default) {
    ArgumentNullException.ThrowIfNull(box);
    var configuration = files.Reload();
    if (string.IsNullOrWhiteSpace(box.Id))
      box.Id = Guid.NewGuid().ToString("N");
    box.Shared = true;

    var previousSnapshot = CloneMailboxes(configuration.Mailboxes);
    var previousBox = configuration.FindMailbox(box.Id);
    var previousClone = previousBox is null ? null : CloneMailbox(previousBox);

    var sagaContext = new LocalSagaContext();
    sagaContext.Set("box", box);
    sagaContext.Set("previousSnapshot", previousSnapshot);
    sagaContext.Set("previousClone", previousClone);

    var sagaBuilder = new LocalSagaBuilder(logger);
    sagaBuilder.AddStep(
      name: "Step1. Upsert mailbox config",
      execute: (ctx, _) => {
        var next = ctx.Get<MailboxAccount>("box")!;
        var configurationToSave = files.Reload();
        var existing = configurationToSave.FindMailbox(next.Id);
        if (existing is null)
          configurationToSave.Mailboxes.Add(next);
        else {
          var index = configurationToSave.Mailboxes.IndexOf(existing);
          configurationToSave.Mailboxes[index] = next;
        }

        ctx.Set("configurationPending", configurationToSave);
        return Task.FromResult(Result<MailboxAccount>.Ok(next));
      },
      outputKey: "upserted");

    sagaBuilder.AddStep(
      name: "Step2. Place shared store",
      execute: (ctx, _) => {
        var next = ctx.Get<MailboxAccount>("box")!;
        var placed = SharedMailboxStore.Place(next, shared: true, SharedMailPaths.AccountDirectory(next.Id));
        if (!placed.IsSuccess) {
          var err = placed.ToResultOfType<MailboxAccount>(null);
          ctx.Set("final", err);
          return Task.FromResult(err);
        }

        ctx.Set("placed", true);
        return Task.FromResult(Result<MailboxAccount>.Ok(next));
      },
      outputKey: "placedResult");

    sagaBuilder.AddStep(
      name: "Step3. Save configuration",
      execute: (ctx, _) => {
        var placedResult = ctx.Get<Result<MailboxAccount>>("placedResult");
        if (placedResult is null || !placedResult.IsSuccess) {
          ctx.Set("final", placedResult
            ?? Result<MailboxAccount>.InternalServerError(null, "Place produced no result."));
          return Task.FromResult(ctx.Get<Result<MailboxAccount>>("final")!);
        }

        var configurationToSave = ctx.Get<Configuration>("configurationPending") ?? files.Reload();
        files.Save(configurationToSave);
        ctx.Set("saved", true);
        var ok = Result<MailboxAccount>.Ok(ctx.Get<MailboxAccount>("box")!);
        ctx.Set("final", ok);
        return Task.FromResult(ok);
      });

    await sagaBuilder.Build().ExecuteAsync(sagaContext, cancellationToken).ConfigureAwait(false);

    var final = sagaContext.Get<Result<MailboxAccount>>("final")
      ?? sagaContext.Get<Result<MailboxAccount>>("placedResult");
    if (final is null)
      return Result<MailboxAccount>.InternalServerError(null, "Mailbox upsert saga produced no result.");

    if (!final.IsSuccess) {
      logger.LogWarning("Mailbox upsert saga failed for {MailboxId}; compensating", box.Id);
      if (sagaContext.Get<bool>("saved") || sagaContext.Get<bool>("placed")) {
        var rollback = files.Reload();
        rollback.Mailboxes = sagaContext.Get<List<MailboxAccount>>("previousSnapshot") ?? [];
        files.Save(rollback);
        var prior = sagaContext.Get<MailboxAccount?>("previousClone");
        if (prior is not null)
          SharedMailboxStore.Place(prior, shared: prior.Shared, SharedMailPaths.AccountDirectory(prior.Id));
      }
    }

    return final;
  }

  public Result Delete(string id) {
    var configuration = files.Reload();
    var box = configuration.FindMailbox(id);
    if (box is null)
      return Result.NotFound();
    configuration.Mailboxes.Remove(box);
    files.Save(configuration);
    auth.DeleteTokens(id);
    secrets.Delete(FileSecretStore.MailboxKey(id));
    return Result.NoContent();
  }

  public Task<Result<MailboxQuota?>> GetQuotaAsync(string id, CancellationToken cancellationToken = default) =>
    host.GetQuotaAsync(id, cancellationToken);

  public Result<MailboxAccount> ClearReauth(string id) {
    var configuration = files.Reload();
    var box = configuration.FindMailbox(id);
    if (box is null)
      return Result<MailboxAccount>.NotFound(null);
    box.NeedsReauth = false;
    files.Save(configuration);
    return Result<MailboxAccount>.Ok(box);
  }

  private static List<MailboxAccount> CloneMailboxes(IEnumerable<MailboxAccount> source) =>
    source.Select(CloneMailbox).Where(item => item is not null).Cast<MailboxAccount>().ToList();

  private static MailboxAccount? CloneMailbox(MailboxAccount source) {
    var json = JsonSerializer.Serialize(source, CloneJson);
    return JsonSerializer.Deserialize<MailboxAccount>(json, CloneJson);
  }
}
