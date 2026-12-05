using MaksIT.Core.Abstractions.Webapi;


namespace MaksIT.PostClient.Contracts.Mail;


public class FolderEmptyRequest : RequestModelBase {
  public string? Folder { get; set; }

  public string? TrashFolder { get; set; }
}
