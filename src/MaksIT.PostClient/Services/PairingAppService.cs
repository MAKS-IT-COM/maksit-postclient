using MaksIT.PostClient.Contracts.Pairing;
using MaksIT.PostClient.Shared.Tls;
using MaksIT.Results;


namespace MaksIT.PostClient.Services;


public interface IPairingAppService {
  Result<PairingStatusResponse> Status();

  Result<ApiConnectionInfo> Connection();
}


public sealed class PairingAppService(ApiConnectionInfo connection) : IPairingAppService {
  public Result<PairingStatusResponse> Status() =>
    Result<PairingStatusResponse>.Ok(new PairingStatusResponse { NeedsPairing = true });

  public Result<ApiConnectionInfo> Connection() =>
    Result<ApiConnectionInfo>.Ok(connection);
}
