using MaksIT.Core.Abstractions.Webapi;


namespace MaksIT.PostClient.Contracts.Health;


public class HealthReadyResponse : ResponseModelBase {
  public string Status { get; init; } = "ready";

  public DateTimeOffset? LastPassUtc { get; init; }

  public string? LastError { get; init; }
}
