using MaksIT.Core.Abstractions.Webapi;


namespace MaksIT.PostClient.Contracts.Health;


public class HealthLiveResponse : ResponseModelBase {
  public string Status { get; init; } = "live";
}
