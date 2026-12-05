using MaksIT.Core.Abstractions.Webapi;


namespace MaksIT.PostClient.Contracts.Mail;


public class SendMailResponse : ResponseModelBase {
  public bool Ok { get; init; } = true;

  public string? MessageId { get; init; }
}
