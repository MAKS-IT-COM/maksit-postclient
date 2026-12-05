using MaksIT.Core.Abstractions.Webapi;


namespace MaksIT.PostClient.Contracts.Mail;


public class FlagMessagesRequest : RequestModelBase {
  public string? Folder { get; set; }

  public List<uint>? Ids { get; set; }

  public bool? Seen { get; set; }

  public bool? Flagged { get; set; }

  public bool Deleted { get; set; }
}
