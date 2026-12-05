using MaksIT.Core.Abstractions.Webapi;


namespace MaksIT.PostClient.Contracts.Pairing;


public class PairingStatusResponse : ResponseModelBase {
  public bool NeedsPairing { get; init; } = true;
}
