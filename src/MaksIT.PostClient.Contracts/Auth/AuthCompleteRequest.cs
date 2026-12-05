using MaksIT.Core.Abstractions.Webapi;


namespace MaksIT.PostClient.Contracts.Auth;


public class AuthCompleteRequest : RequestModelBase {
  public string? MailboxId { get; set; }

  public string? AuthKind { get; set; }

  public string? Json { get; set; }
}
