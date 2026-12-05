using MaksIT.PostClient.Engine.Query;


namespace MaksIT.PostClient.UI.Mail.OpenFolder;


/// <summary>Paint + sync hooks owned by the workspace; only OpenFolderSession calls these for the list.</summary>
public interface IOpenFolderHost {
  Task<IReadOnlyList<MailArchiveHeader>> ListArchiveAsync(
    string mailboxId,
    string folder,
    CancellationToken token);

  Task PaintArchiveAsync(
    string mailboxId,
    string folder,
    IReadOnlyList<MailArchiveHeader> rows,
    int generation,
    CancellationToken token);

  IFolderContentSync ResolveSync(string mailboxId);

  void OnOpenFolderStatus(string status);

  void OnOpenFolderIdle();
}
