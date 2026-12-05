using MaksIT.PostClient.Contracts.Sync;


namespace MaksIT.PostClient.Engine.Mail;


/// <summary>
/// Observer subject buffer for UI sync contracts.
/// Status polls drain PassCompleted / ArchiveChanged without guessing from LastPassUtc alone.
/// </summary>
public sealed class SyncFeedBuffer {
  private readonly object _gate = new();
  private readonly List<ArchiveFolderChangedEvent> _archive = [];
  private SyncPassCompletedEvent? _pass;
  private long _passSequence;

  public long PassSequence {
    get {
      lock (_gate)
        return _passSequence;
    }
  }

  public void NoteArchiveChanged(string mailboxId, string folder) {
    if (string.IsNullOrWhiteSpace(mailboxId) || string.IsNullOrWhiteSpace(folder))
      return;
    lock (_gate) {
      for (var i = 0; i < _archive.Count; i++) {
        var row = _archive[i];
        if (row.MailboxId.Equals(mailboxId, StringComparison.OrdinalIgnoreCase)
            && row.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase))
          return;
      }

      _archive.Add(new ArchiveFolderChangedEvent {
        MailboxId = mailboxId,
        Folder = folder
      });
    }
  }

  public void NotePassCompleted(DateTimeOffset passUtc, string? lastError) {
    lock (_gate) {
      _passSequence++;
      _pass = new SyncPassCompletedEvent {
        PassUtc = passUtc,
        LastError = string.IsNullOrWhiteSpace(lastError) ? null : lastError
      };
    }
  }

  public SyncFeedDrain Drain() {
    lock (_gate) {
      var pass = _pass;
      _pass = null;
      var archive = (IReadOnlyList<ArchiveFolderChangedEvent>)_archive.ToList();
      _archive.Clear();
      return new SyncFeedDrain(pass, archive);
    }
  }
}


public readonly record struct SyncFeedDrain(
  SyncPassCompletedEvent? PassCompleted,
  IReadOnlyList<ArchiveFolderChangedEvent> ArchiveChanges);
