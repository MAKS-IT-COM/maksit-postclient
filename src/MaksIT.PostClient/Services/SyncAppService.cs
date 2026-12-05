using MaksIT.PostClient.Contracts.Sync;
using MaksIT.PostClient.Engine.Mail;
using MaksIT.PostClient.Shared.Config;
using MaksIT.Results;


namespace MaksIT.PostClient.Services;


public interface ISyncAppService {
  Result<SyncStatusResponse> Status();

  Task<Result<SyncPassResponse>> RunPassAsync(CancellationToken cancellationToken = default);

  Result Wake();
}


public sealed class SyncAppService(
  ConfigurationFileService files,
  MailSyncEngine engine,
  MailboxSnapshotCache snapshots
) : ISyncAppService {
  public Result<SyncStatusResponse> Status() {
    files.Reload();
    var cached = snapshots.Snapshot();
    var feed = engine.DrainFeed();
    return Result<SyncStatusResponse>.Ok(new SyncStatusResponse {
      LastPassUtc = engine.LastPassUtc == default ? null : engine.LastPassUtc,
      LastError = string.IsNullOrEmpty(engine.LastPassError) ? null : engine.LastPassError,
      PassRunning = engine.PassRunning,
      WakePending = engine.WakePending,
      PassCompleted = feed.PassCompleted,
      ArchiveChanges = feed.ArchiveChanges,
      Mailboxes = files.Current.Mailboxes.Select(box => {
        cached.TryGetValue(box.Id, out var snap);
        return new SyncMailboxStatus {
          Id = box.Id,
          Label = box.Label ?? "",
          InitialSyncCompleted = box.InitialSyncCompleted,
          NeedsReauth = box.NeedsReauth,
          Quota = snap?.Quota,
          Folders = snap?.Folders ?? [],
          SnapshotUtc = snap?.SnapshotUtc,
          HubBackoff = engine.HubBackoff.TryGetValue(box.Id, out var state)
            ? new SyncHubBackoff {
              Failures = state.Failures,
              NextAttemptUtc = state.NextAttemptUtc,
              LastError = string.IsNullOrEmpty(state.LastError) ? null : state.LastError
            }
            : null
        };
      }).ToList()
    });
  }

  public async Task<Result<SyncPassResponse>> RunPassAsync(CancellationToken cancellationToken = default) {
    var ran = await engine.TryRunPassAsync(cancellationToken).ConfigureAwait(false);
    return Result<SyncPassResponse>.Ok(new SyncPassResponse {
      Ok = true,
      AlreadyRunning = !ran,
      PassRunning = engine.PassRunning || !ran,
      LastPassUtc = engine.LastPassUtc == default ? null : engine.LastPassUtc,
      LastError = string.IsNullOrEmpty(engine.LastPassError) ? null : engine.LastPassError
    });
  }

  public Result Wake() {
    engine.RequestPass();
    return Result.Accepted();
  }
}
