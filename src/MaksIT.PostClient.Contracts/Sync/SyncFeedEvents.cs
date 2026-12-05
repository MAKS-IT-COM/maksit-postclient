namespace MaksIT.PostClient.Contracts.Sync;


/// <summary>Raised when a headless sync pass finishes (success or soft failure).</summary>
public sealed class SyncPassCompletedEvent {
  public required DateTimeOffset PassUtc { get; init; }

  public string? LastError { get; init; }
}


/// <summary>Raised when archive headers for a mailbox folder were updated during sync.</summary>
public sealed class ArchiveFolderChangedEvent {
  public required string MailboxId { get; init; }

  public required string Folder { get; init; }
}
