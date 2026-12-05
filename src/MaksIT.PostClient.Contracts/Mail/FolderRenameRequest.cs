using MaksIT.Core.Abstractions.Webapi;


namespace MaksIT.PostClient.Contracts.Mail;


public class FolderRenameRequest : RequestModelBase {
  public string? Folder { get; set; }

  public string? ParentFolder { get; set; }

  public string? Name { get; set; }
}
