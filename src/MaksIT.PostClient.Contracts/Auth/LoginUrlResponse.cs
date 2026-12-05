using MaksIT.Core.Abstractions.Webapi;


namespace MaksIT.PostClient.Contracts.Auth;


public class LoginUrlResponse : ResponseModelBase {
  public required string Url { get; init; }
}
