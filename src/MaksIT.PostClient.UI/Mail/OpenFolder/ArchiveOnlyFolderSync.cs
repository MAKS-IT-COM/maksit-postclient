namespace MaksIT.PostClient.UI.Mail.OpenFolder;


/// <summary>Remote mailboxes: Api sync owns IMAP; UI only reloads from archive.</summary>
public sealed class ArchiveOnlyFolderSync : IFolderContentSync {
  public Task SyncAsync(string mailboxId, string folder, CancellationToken token) =>
    Task.CompletedTask;
}
