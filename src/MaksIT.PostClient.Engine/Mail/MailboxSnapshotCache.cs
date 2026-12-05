using System.Collections.Concurrent;
using MaksIT.PostClient.Contracts.Mail;
using MaksIT.PostClient.Shared.Mail;


namespace MaksIT.PostClient.Engine.Mail;


/// <summary>
/// In-memory quota/folder snapshot filled during a sync pass; served by GET /api/sync/status without IMAP.
/// Folder count overrides (from archive after sync) survive a later LIST/STATUS Set.
/// </summary>
public sealed class MailboxSnapshotCache {
  private readonly ConcurrentDictionary<string, MailboxSnapshot> _items =
    new(StringComparer.OrdinalIgnoreCase);

  private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, FolderCountOverride>> _overrides =
    new(StringComparer.OrdinalIgnoreCase);

  public void Set(string mailboxId, IReadOnlyList<MailFolderInfo> folders, MailboxQuota? quota) {
    ArgumentException.ThrowIfNullOrWhiteSpace(mailboxId);
    ArgumentNullException.ThrowIfNull(folders);
    _items[mailboxId] = new MailboxSnapshot {
      Folders = ApplyOverrides(mailboxId, folders),
      Quota = quota,
      SnapshotUtc = DateTimeOffset.UtcNow
    };
  }

  public void UpdateFolderCounts(string mailboxId, string folder, int total, int unread) {
    ArgumentException.ThrowIfNullOrWhiteSpace(mailboxId);
    if (string.IsNullOrWhiteSpace(folder))
      return;

    var name = folder.Trim();
    var map = _overrides.GetOrAdd(
      mailboxId,
      static _ => new ConcurrentDictionary<string, FolderCountOverride>(StringComparer.OrdinalIgnoreCase));
    map[name] = new FolderCountOverride(total, unread);

    if (!_items.TryGetValue(mailboxId, out var snap))
      return;

    _items[mailboxId] = new MailboxSnapshot {
      Folders = ApplyOverrides(mailboxId, snap.Folders),
      Quota = snap.Quota,
      SnapshotUtc = DateTimeOffset.UtcNow
    };
  }

  public void Remove(string mailboxId) {
    _items.TryRemove(mailboxId, out _);
    _overrides.TryRemove(mailboxId, out _);
  }

  public IReadOnlyDictionary<string, MailboxSnapshot> Snapshot() =>
    new Dictionary<string, MailboxSnapshot>(_items, StringComparer.OrdinalIgnoreCase);

  private IReadOnlyList<MailFolderInfo> ApplyOverrides(
    string mailboxId,
    IReadOnlyList<MailFolderInfo> folders) {
    if (!_overrides.TryGetValue(mailboxId, out var map) || map.IsEmpty)
      return folders.ToList();

    var list = new List<MailFolderInfo>(folders.Count);
    foreach (var folder in folders) {
      if (map.TryGetValue(folder.FullName, out var counts)) {
        list.Add(new MailFolderInfo {
          FullName = folder.FullName,
          Name = folder.Name,
          Unread = counts.Unread,
          Total = counts.Total,
          Kind = folder.Kind,
          Delimiter = folder.Delimiter,
          CanCreateChildren = folder.CanCreateChildren
        });
        continue;
      }

      list.Add(folder);
    }

    return list;
  }

  private readonly record struct FolderCountOverride(int Total, int Unread);
}


public sealed class MailboxSnapshot {
  public required IReadOnlyList<MailFolderInfo> Folders { get; init; }

  public MailboxQuota? Quota { get; init; }

  public DateTimeOffset SnapshotUtc { get; init; }
}
