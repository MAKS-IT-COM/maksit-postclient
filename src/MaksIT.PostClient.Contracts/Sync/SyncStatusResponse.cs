using MaksIT.Core.Abstractions.Webapi;
using MaksIT.PostClient.Contracts.Mail;
using MaksIT.PostClient.Shared.Mail;


namespace MaksIT.PostClient.Contracts.Sync;


public class SyncStatusResponse : ResponseModelBase {
  public DateTimeOffset? LastPassUtc { get; init; }

  public string? LastError { get; init; }

  public bool PassRunning { get; init; }

  public bool WakePending { get; init; }

  public IReadOnlyList<SyncMailboxStatus> Mailboxes { get; init; } = [];

  /// <summary>Drained PassCompleted feed item for UI Observer (null when none since last status).</summary>
  public SyncPassCompletedEvent? PassCompleted { get; init; }

  /// <summary>Drained ArchiveChanged feed items for UI Observer since last status.</summary>
  public IReadOnlyList<ArchiveFolderChangedEvent> ArchiveChanges { get; init; } = [];
}


public class SyncPassResponse : ResponseModelBase {
  public bool Ok { get; init; } = true;

  public bool AlreadyRunning { get; init; }

  public bool PassRunning { get; init; }

  public DateTimeOffset? LastPassUtc { get; init; }

  public string? LastError { get; init; }
}


public class SyncMailboxStatus : ResponseModelBase {
  public required string Id { get; init; }

  public string Label { get; init; } = "";

  public bool NeedsReauth { get; init; }

  public bool InitialSyncCompleted { get; init; }

  public MailboxQuota? Quota { get; init; }

  public IReadOnlyList<MailFolderInfo> Folders { get; init; } = [];

  public DateTimeOffset? SnapshotUtc { get; init; }

  public SyncHubBackoff? HubBackoff { get; init; }
}


public class SyncHubBackoff : ResponseModelBase {
  public int Failures { get; init; }

  public DateTimeOffset NextAttemptUtc { get; init; }

  public string? LastError { get; init; }
}
