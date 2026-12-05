namespace MaksIT.PostClient.Shared.Mail;


public static class MailFolderStats {
  public static string Line(string? name, int total, int unread, int shown = 0) {
    var folder = string.IsNullOrWhiteSpace(name) ? UiLocale.Copy.Folders : name.Trim();
    return UiLocale.Copy.StatsLine(folder, total, unread, shown);
  }

  /// <summary>
  /// Counts for the open folder. Prefer archive, then painted rows.
  /// When both are empty: keep previous STATUS unless <paramref name="confirmEmpty"/>
  /// (open/sync finished and the folder is still empty locally).
  /// </summary>
  public static bool TryResolveOpenedCounts(
    int archiveTotal,
    int archiveUnread,
    int paintedTotal,
    int paintedUnread,
    bool confirmEmpty,
    out int total,
    out int unread) {
    if (archiveTotal > 0 || archiveUnread > 0) {
      total = archiveTotal;
      unread = archiveUnread;
      return true;
    }

    if (paintedTotal > 0) {
      total = paintedTotal;
      unread = paintedUnread;
      return true;
    }

    total = 0;
    unread = 0;
    return confirmEmpty;
  }

  /// <summary>
  /// Folder-tree counts from IMAP STATUS vs local archive.
  /// Archive wins when it has mail. When empty, zeros only if the archive is authoritative
  /// (folder cataloged / PreferGmail); otherwise keep STATUS.
  /// </summary>
  public static (int Total, int Unread) ResolveListedCounts(
    int statusTotal,
    int statusUnread,
    int archiveTotal,
    int archiveUnread,
    bool archiveAuthoritative) {
    if (archiveTotal > 0 || archiveUnread > 0)
      return (archiveTotal, archiveUnread);
    if (archiveAuthoritative)
      return (0, 0);
    return (statusTotal, statusUnread);
  }
}
