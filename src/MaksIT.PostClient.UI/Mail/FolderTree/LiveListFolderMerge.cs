using MaksIT.PostClient.Contracts.Mail;
using MaksIT.PostClient.UI.ViewModels;


namespace MaksIT.PostClient.UI.Mail.FolderTree;


/// <summary>Live LIST: authoritative add + delete.</summary>
public sealed class LiveListFolderMerge : IFolderMergeStrategy {
  public FolderMergeResult Apply(
    string mailboxId,
    IList<FolderRowViewModel> current,
    IReadOnlyList<MailFolderInfo> incoming) {
    ArgumentNullException.ThrowIfNull(current);
    ArgumentNullException.ThrowIfNull(incoming);
    return FolderTreeMerge.Apply(current, incoming, preserveMissing: false);
  }
}
