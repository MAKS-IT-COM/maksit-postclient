using MaksIT.PostClient.Contracts.Mail;
using MaksIT.PostClient.UI.ViewModels;


namespace MaksIT.PostClient.UI.Mail.FolderTree;


public static class FolderTreeMerge {
  public static FolderMergeResult Apply(
    IList<FolderRowViewModel> current,
    IReadOnlyList<MailFolderInfo> incoming,
    bool preserveMissing) {
    if (current.Count == 0) {
      foreach (var folder in incoming)
        current.Add(ToRow(folder));
      return incoming.Count == 0 ? FolderMergeResult.Unchanged : FolderMergeResult.StructureChanged;
    }

    var byName = new Dictionary<string, FolderRowViewModel>(StringComparer.OrdinalIgnoreCase);
    foreach (var row in current) {
      if (!byName.TryAdd(row.FullName, row))
        byName[row.FullName] = row;
    }

    var merged = new List<FolderRowViewModel>(incoming.Count);
    var structureChanged = !preserveMissing && current.Count != incoming.Count;
    var countsChanged = false;
    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    foreach (var folder in incoming) {
      seen.Add(folder.FullName);
      if (byName.TryGetValue(folder.FullName, out var existing)) {
        if (!existing.Name.Equals(folder.Name, StringComparison.Ordinal)
            || existing.Delimiter != folder.Delimiter
            || existing.CanCreateChildren != folder.CanCreateChildren)
          structureChanged = true;
        existing.Name = folder.Name;
        existing.Delimiter = folder.Delimiter;
        existing.CanCreateChildren = folder.CanCreateChildren;
        if (existing.Unread != folder.Unread || existing.Total != folder.Total) {
          existing.Unread = folder.Unread;
          existing.Total = folder.Total;
          countsChanged = true;
        }

        merged.Add(existing);
      }
      else {
        structureChanged = true;
        merged.Add(ToRow(folder));
      }
    }

    foreach (var row in current) {
      if (seen.Contains(row.FullName))
        continue;
      if (preserveMissing) {
        merged.Add(row);
        continue;
      }

      structureChanged = true;
    }

    current.Clear();
    foreach (var row in merged)
      current.Add(row);

    if (structureChanged)
      return FolderMergeResult.StructureChanged;
    if (countsChanged)
      return FolderMergeResult.CountsUpdated;
    return FolderMergeResult.Unchanged;
  }

  private static FolderRowViewModel ToRow(MailFolderInfo folder) =>
    new() {
      FullName = folder.FullName,
      Name = folder.Name,
      Unread = folder.Unread,
      Total = folder.Total,
      Delimiter = folder.Delimiter,
      CanCreateChildren = folder.CanCreateChildren
    };
}
