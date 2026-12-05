using MaksIT.PostClient.Contracts.Mail;
using MaksIT.PostClient.Contracts.Sync;


namespace MaksIT.PostClient.UI.Mail.FolderTree;


/// <summary>Adapter: sync status mailbox row -> folder infos for SnapshotFolderMerge.</summary>
public static class SyncStatusFolderAdapter {
  public static IReadOnlyList<MailFolderInfo> ToFolderInfos(SyncMailboxStatus item) {
    ArgumentNullException.ThrowIfNull(item);
    return item.Folders ?? [];
  }
}
