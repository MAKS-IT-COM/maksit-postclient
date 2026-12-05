using MaksIT.PostClient.Contracts.Mail;
using MaksIT.PostClient.UI.ViewModels;


namespace MaksIT.PostClient.UI.Mail.FolderTree;


public enum FolderMergeResult {
  Unchanged,
  CountsUpdated,
  StructureChanged
}


public interface IFolderMergeStrategy {
  FolderMergeResult Apply(
    string mailboxId,
    IList<FolderRowViewModel> current,
    IReadOnlyList<MailFolderInfo> incoming);
}
