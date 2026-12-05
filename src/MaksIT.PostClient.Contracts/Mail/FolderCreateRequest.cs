using MaksIT.Core.Abstractions.Webapi;


namespace MaksIT.PostClient.Contracts.Mail;


public class FolderCreateRequest : RequestModelBase {
  public string? Name { get; set; }

  public string? ParentFolder { get; set; }
}
