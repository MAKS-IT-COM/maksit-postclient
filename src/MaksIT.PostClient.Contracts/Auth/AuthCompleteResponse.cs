using MaksIT.Core.Abstractions.Webapi;


namespace MaksIT.PostClient.Contracts.Auth;


public class AuthCompleteResponse : ResponseModelBase {
  public string? Email { get; init; }

  public string? Provider { get; init; }
}
