namespace MaksIT.PostClient.Shared.Mail;


/// <summary>
/// One-level vs nested folder rules for create-folder UI and parent selection.
/// </summary>
public static class MailFolderNesting {
  public static bool MailboxAllowsNested(
    MailFolderLayout layout,
    IEnumerable<(string FullName, char Delimiter, bool CanCreateChildren)> folders) {
    ArgumentNullException.ThrowIfNull(layout);
    ArgumentNullException.ThrowIfNull(folders);
    if (!layout.SupportsNestedFolders)
      return false;
    var saw = false;
    var anyChildren = false;
    foreach (var folder in folders) {
      saw = true;
      if (folder.CanCreateChildren)
        anyChildren = true;
      if (MailFolderPath.Parent(folder.FullName, folder.Delimiter) is not null)
        return true;
    }

    if (!saw)
      return true;
    return anyChildren;
  }

  public static bool ShowNewFolder(
    bool isAccount,
    bool isAllEmails,
    bool mailboxAllowsNested,
    string? folderName,
    string? folderFullName,
    bool folderCanCreateChildren) {
    if (isAllEmails)
      return false;
    if (isAccount)
      return true;
    if (!mailboxAllowsNested || !folderCanCreateChildren)
      return false;
    return MailFolderRole.CanHoldFolders(folderName, folderFullName);
  }

  public static string? CreateParent(
    bool isAccount,
    bool mailboxAllowsNested,
    string? folderName,
    string? folderFullName,
    bool folderCanCreateChildren) {
    if (isAccount || !mailboxAllowsNested || !folderCanCreateChildren)
      return null;
    if (!MailFolderRole.CanHoldFolders(folderName, folderFullName))
      return null;
    return string.IsNullOrWhiteSpace(folderFullName) ? null : folderFullName;
  }
}
