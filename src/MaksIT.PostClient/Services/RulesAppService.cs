using Microsoft.Extensions.Logging;
using MaksIT.Core.Sagas;
using MaksIT.PostClient.Engine.Mail;
using MaksIT.PostClient.Shared.Config;
using MaksIT.PostClient.Shared.Mail;
using MaksIT.Results;


namespace MaksIT.PostClient.Services;


public interface IRulesAppService {
  Result<IReadOnlyList<MailRule>> List();

  Task<Result<IReadOnlyList<MailRule>>> PutAsync(
    IReadOnlyList<MailRule>? rules,
    CancellationToken cancellationToken = default);
}


public sealed class RulesAppService(
  ILogger<RulesAppService> logger,
  ConfigurationFileService files,
  MailSyncEngine engine
) : IRulesAppService {
  public Result<IReadOnlyList<MailRule>> List() {
    files.Reload();
    return Result<IReadOnlyList<MailRule>>.Ok(files.Current.Rules);
  }

  public async Task<Result<IReadOnlyList<MailRule>>> PutAsync(
    IReadOnlyList<MailRule>? rules,
    CancellationToken cancellationToken = default) {
    var configuration = files.Reload();
    var previous = configuration.Rules.ToList();
    var next = (rules ?? []).ToList();
    var sagaContext = new LocalSagaContext();
    sagaContext.Set("previous", previous);
    sagaContext.Set("next", next);

    var sagaBuilder = new LocalSagaBuilder(logger);
    sagaBuilder.AddStep(
      name: "Step1. Save rules",
      execute: (ctx, _) => {
        var configurationToSave = files.Reload();
        configurationToSave.Rules = ctx.Get<List<MailRule>>("next") ?? [];
        files.Save(configurationToSave);
        var ok = Result<IReadOnlyList<MailRule>>.Ok(configurationToSave.Rules);
        ctx.Set("final", ok);
        return Task.FromResult(ok);
      },
      outputKey: "saveResult",
      compensate: (ctx, _) => {
        var rollback = files.Reload();
        rollback.Rules = ctx.Get<List<MailRule>>("previous") ?? [];
        files.Save(rollback);
        return Task.CompletedTask;
      });
    sagaBuilder.AddAction(
      name: "Step2. Request sync pass",
      execute: (_, _) => {
        engine.RequestPass();
        return Task.CompletedTask;
      });

    try {
      await sagaBuilder.Build().ExecuteAsync(sagaContext, cancellationToken).ConfigureAwait(false);
    }
    catch (Exception ex) {
      return Result<IReadOnlyList<MailRule>>.UnprocessableEntity(null, ex.Message);
    }

    return sagaContext.Get<Result<IReadOnlyList<MailRule>>>("final")
      ?? Result<IReadOnlyList<MailRule>>.InternalServerError(null, "Rules saga produced no result.");
  }
}
