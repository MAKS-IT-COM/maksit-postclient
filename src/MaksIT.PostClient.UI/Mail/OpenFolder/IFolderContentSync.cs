namespace MaksIT.PostClient.UI.Mail.OpenFolder;


/// <summary>Strategy: how to refresh folder content after archive paint.</summary>
public interface IFolderContentSync {
  Task SyncAsync(string mailboxId, string folder, CancellationToken token);
}
