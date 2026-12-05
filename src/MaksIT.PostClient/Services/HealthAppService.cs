using MaksIT.PostClient.Contracts.Health;
using MaksIT.PostClient.Engine.Mail;
using MaksIT.Results;


namespace MaksIT.PostClient.Services;


public interface IHealthAppService {
  Result<HealthLiveResponse> Live();

  Result<HealthReadyResponse> Ready();
}


public sealed class HealthAppService(MailSyncEngine engine) : IHealthAppService {
  public Result<HealthLiveResponse> Live() =>
    Result<HealthLiveResponse>.Ok(new HealthLiveResponse());

  public Result<HealthReadyResponse> Ready() =>
    Result<HealthReadyResponse>.Ok(new HealthReadyResponse {
      Status = "ready",
      LastPassUtc = engine.LastPassUtc == default ? null : engine.LastPassUtc,
      LastError = string.IsNullOrEmpty(engine.LastPassError) ? null : engine.LastPassError
    });
}
