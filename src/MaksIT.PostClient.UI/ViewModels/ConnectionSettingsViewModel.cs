using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MaksIT.PostClient.Client.Api;
using MaksIT.PostClient.Shared.Auth;
using MaksIT.PostClient.Shared.Tls;


namespace MaksIT.PostClient.UI.ViewModels;


public sealed partial class ConnectionSettingsViewModel : ObservableObject {
  private readonly UiCopy _copy;
  private readonly Action? _paired;
  private int _checkGate;

  public ConnectionSettingsViewModel(UiCopy copy, Action? paired = null) {
    _copy = copy ?? throw new ArgumentNullException(nameof(copy));
    _paired = paired;
    RefreshFromStore();
  }

  public UiCopy Copy => _copy;

  [ObservableProperty]
  private string statusText = "";

  [ObservableProperty]
  private string portText = "";

  [ObservableProperty]
  private string baseUrlText = "";

  [ObservableProperty]
  private string thumbprintText = "";

  [ObservableProperty]
  private string apiKey = "";

  [ObservableProperty]
  private string pairingPaste = "";

  [ObservableProperty]
  private string message = "";

  [ObservableProperty]
  private bool isPaired;

  [ObservableProperty]
  [NotifyCanExecuteChangedFor(nameof(CheckReachabilityCommand))]
  [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
  [NotifyCanExecuteChangedFor(nameof(DetectLocalCommand))]
  private bool isChecking;

  public void RefreshFromStore() {
    IsPaired = ApiClientPairing.IsPaired();
    StatusText = IsPaired ? _copy.ConnectionStatusPaired : _copy.ConnectionStatusUnpaired;
    var info = ApiClientPairing.TryReadUserConnection() ?? LocalApiHost.TryReadDisplayConnection();
    if (info is null) {
      PortText = _copy.ConnectionPortUnknown;
      BaseUrlText = "";
      ThumbprintText = "";
    }
    else {
      PortText = info.Port > 0 ? info.Port.ToString() : _copy.ConnectionPortUnknown;
      BaseUrlText = string.IsNullOrWhiteSpace(info.BaseUrl) ? "" : info.BaseUrl.Trim().TrimEnd('/');
      ThumbprintText = info.Thumbprint ?? "";
    }

    if (IsPaired)
      ApiKey = ApiClientPairing.TryGetUserApiKey() ?? "";
  }

  [RelayCommand(CanExecute = nameof(CanInteract))]
  private void DetectLocal() {
    Message = "";
    if (!ApiClientPairing.TryDetectLocal(out var connection, out var key)) {
      Message = _copy.ConnectionDetectFailed;
      return;
    }

    PortText = connection.Port.ToString();
    BaseUrlText = connection.BaseUrl.TrimEnd('/');
    ThumbprintText = connection.Thumbprint;
    ApiKey = key;
    PairingPaste = "";
    Message = _copy.ConnectionDetectOk;
  }

  [RelayCommand(CanExecute = nameof(CanInteract))]
  private async Task ApplyAsync() {
    Message = "";
    ApiConnectionInfo connection;
    string key;
    if (!string.IsNullOrWhiteSpace(PairingPaste)
        && ApiClientPairing.TryParsePairingText(PairingPaste, out var pasted, out var pastedKey)) {
      connection = pasted;
      key = pastedKey;
    }
    else {
      key = ApiKey.Trim();
      if (string.IsNullOrWhiteSpace(key)) {
        Message = _copy.ConnectionApplyNeedKey;
        return;
      }

      if (string.IsNullOrWhiteSpace(BaseUrlText) || string.IsNullOrWhiteSpace(ThumbprintText)) {
        Message = _copy.ConnectionApplyNeedDetect;
        return;
      }

      _ = int.TryParse(PortText, out var port);
      connection = new ApiConnectionInfo {
        BaseUrl = BaseUrlText.Trim().TrimEnd('/'),
        Thumbprint = ThumbprintText.Trim(),
        Port = port
      };
    }

    try {
      ApiClientPairing.Apply(connection, key);
    }
    catch (Exception ex) {
      Message = ex.Message;
      return;
    }

    using var client = PostClientApiClient.TryCreateFromConnectionFile();
    if (client is null) {
      Message = _copy.ConnectionApplyFailed;
      RefreshFromStore();
      return;
    }

    var verify = await client.VerifyPairingAsync().ConfigureAwait(true);
    RefreshFromStore();
    if (!verify.IsSuccess) {
      ApplyVerifyStatus(verify.StatusCode, string.Join("; ", verify.Messages));
      Message = StatusText;
      return;
    }

    StatusText = _copy.ConnectionStatusConnected;
    Message = _copy.ConnectionApplyOk;
    _paired?.Invoke();
  }

  [RelayCommand(CanExecute = nameof(CanInteract))]
  private async Task CheckReachabilityAsync() {
    if (Interlocked.CompareExchange(ref _checkGate, 1, 0) != 0)
      return;

    IsChecking = true;
    try {
      RefreshFromStore();
      Message = "";
      if (!IsPaired) {
        StatusText = _copy.ConnectionStatusUnpaired;
        return;
      }

      StatusText = _copy.ConnectionStatusChecking;
      using var client = PostClientApiClient.TryCreateFromConnectionFile();
      if (client is null) {
        StatusText = _copy.ConnectionStatusUnreachable;
        Message = _copy.ConnectionApplyFailed;
        return;
      }

      var verify = await client.VerifyPairingAsync().ConfigureAwait(true);
      if (verify.IsSuccess) {
        StatusText = _copy.ConnectionStatusConnected;
        return;
      }

      ApplyVerifyStatus(verify.StatusCode, string.Join("; ", verify.Messages));
    }
    finally {
      IsChecking = false;
      Interlocked.Exchange(ref _checkGate, 0);
    }
  }

  private bool CanInteract() =>
    !IsChecking;

  private void ApplyVerifyStatus(HttpStatusCode status, string detail) {
    if (status == HttpStatusCode.Unauthorized) {
      StatusText = _copy.ConnectionStatusAuthFailed;
      if (!string.IsNullOrWhiteSpace(detail))
        Message = detail;
      return;
    }

    StatusText = _copy.ConnectionStatusUnreachable;
    if (!string.IsNullOrWhiteSpace(detail))
      Message = detail;
  }
}
