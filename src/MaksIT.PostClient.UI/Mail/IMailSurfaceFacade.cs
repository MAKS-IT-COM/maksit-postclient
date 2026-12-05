using MaksIT.PostClient.UI.ViewModels;


namespace MaksIT.PostClient.UI.Mail;


/// <summary>Facade: views call this for open-folder and DnD; no sync orchestration in code-behind.</summary>
public interface IMailSurfaceFacade {
  void OpenFolder(string mailboxId, string folder);

  bool CanDropMessages(FolderNodeViewModel? dest, string sourceMailboxId, string fromFolder);

  Task DropMessagesAsync(
    FolderNodeViewModel dest,
    string sourceMailboxId,
    string fromFolder,
    IReadOnlyList<uint> ids);

  bool CanDropFolder(FolderNodeViewModel? dest, string sourceMailboxId, string sourceFolder);

  Task DropFoldersAsync(
    FolderNodeViewModel dest,
    IReadOnlyList<(string MailboxId, string Folder)> sources);
}
