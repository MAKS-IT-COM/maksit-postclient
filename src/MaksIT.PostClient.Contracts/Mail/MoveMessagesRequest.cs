using MaksIT.Core.Abstractions.Webapi;


namespace MaksIT.PostClient.Contracts.Mail;


public class MoveMessagesRequest : RequestModelBase {
  public string? FromFolder { get; set; }

  public string? ToFolder { get; set; }

  public List<uint>? Ids { get; set; }
}
