namespace MaksIT.PostClient.UI.Mail.OpenFolder;


public sealed class DelegateFolderContentSync(Func<string, string, CancellationToken, Task> sync)
  : IFolderContentSync {
  public Task SyncAsync(string mailboxId, string folder, CancellationToken token) =>
    sync(mailboxId, folder, token);
}
