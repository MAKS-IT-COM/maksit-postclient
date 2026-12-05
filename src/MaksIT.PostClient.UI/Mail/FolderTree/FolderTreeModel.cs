using MaksIT.PostClient.Contracts.Mail;
using MaksIT.PostClient.UI.ViewModels;


namespace MaksIT.PostClient.UI.Mail.FolderTree;


public sealed class FolderTreeModel {
  private readonly Dictionary<string, List<FolderRowViewModel>> _folders =
    new(StringComparer.OrdinalIgnoreCase);
  private readonly SnapshotFolderMerge _snapshot = new();
  private readonly LiveListFolderMerge _live = new();

  public IReadOnlyList<FolderRowViewModel> FoldersFor(string mailboxId) {
    if (string.IsNullOrWhiteSpace(mailboxId) || !_folders.TryGetValue(mailboxId, out var rows))
      return [];
    return rows;
  }

  public List<FolderRowViewModel> MutableFolders(string mailboxId) {
    if (!_folders.TryGetValue(mailboxId, out var rows)) {
      rows = [];
      _folders[mailboxId] = rows;
    }

    return rows;
  }

  public void Replace(string mailboxId, IReadOnlyList<FolderRowViewModel> rows) =>
    _folders[mailboxId] = rows.ToList();

  public bool TryGet(string mailboxId, out List<FolderRowViewModel> rows) =>
    _folders.TryGetValue(mailboxId, out rows!);

  public FolderMergeResult ApplySnapshot(string mailboxId, IReadOnlyList<MailFolderInfo> incoming) =>
    Apply(mailboxId, incoming, _snapshot);

  public FolderMergeResult ApplyLiveList(string mailboxId, IReadOnlyList<MailFolderInfo> incoming) =>
    Apply(mailboxId, incoming, _live);

  public FolderMergeResult Apply(
    string mailboxId,
    IReadOnlyList<MailFolderInfo> incoming,
    IFolderMergeStrategy strategy) {
    ArgumentException.ThrowIfNullOrWhiteSpace(mailboxId);
    ArgumentNullException.ThrowIfNull(incoming);
    ArgumentNullException.ThrowIfNull(strategy);
    var current = MutableFolders(mailboxId);
    return strategy.Apply(mailboxId, current, incoming);
  }

  public void RemoveMailbox(string mailboxId) =>
    _folders.Remove(mailboxId);
}
