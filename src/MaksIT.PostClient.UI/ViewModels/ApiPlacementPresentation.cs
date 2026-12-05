namespace MaksIT.PostClient.UI.ViewModels;


/// <summary>
/// Shared Rules / Retention / Indices copy for local vs remote Api.
/// </summary>
public static class ApiPlacementPresentation {
  public static string Title(UiCopy copy) {
    var placement = LocalApiHost.Placement();
    if (placement == ApiPlacement.Local) {
      var url = LocalApiHost.DisplayBaseUrl();
      return string.IsNullOrWhiteSpace(url)
        ? copy.ApiPlacementLocal
        : string.Format(copy.ApiPlacementLocalUrl, url);
    }

    if (placement == ApiPlacement.Remote) {
      var url = LocalApiHost.DisplayBaseUrl();
      return string.IsNullOrWhiteSpace(url)
        ? copy.ApiPlacementRemote
        : string.Format(copy.ApiPlacementRemoteUrl, url);
    }

    return copy.ApiPlacementUnknown;
  }

  public static string Hint(UiCopy copy) {
    var placement = LocalApiHost.Placement();
    if (placement == ApiPlacement.Local)
      return copy.ApiPlacementLocalHint;
    if (placement == ApiPlacement.Remote)
      return copy.ApiPlacementRemoteHint;
    return copy.ApiPlacementUnknownHint;
  }

  public static string ServerScopeTitle(UiCopy copy) {
    var placement = LocalApiHost.Placement();
    if (placement == ApiPlacement.Local)
      return copy.RulesScopeServerLocal;
    if (placement == ApiPlacement.Remote)
      return copy.RulesScopeServerRemote;
    return copy.RulesScopeServer;
  }

  public static string IndicesDeviceHint(UiCopy copy, MailPolicyScope scope) {
    var local = LocalApiHost.Placement() == ApiPlacement.Local;
    var remote = LocalApiHost.Placement() == ApiPlacement.Remote;
    if (scope == MailPolicyScope.Client) {
      if (local)
        return copy.IndicesDeviceHintClientLocal;
      if (remote)
        return copy.IndicesDeviceHintClientRemote;
      return copy.IndicesDeviceHintClientUnknown;
    }

    if (local)
      return copy.IndicesDeviceHintServerLocal;
    if (remote)
      return copy.IndicesDeviceHintServerRemote;
    return copy.IndicesDeviceHintServerUnknown;
  }

  public static string? PortStatus(UiCopy copy) {
    var port = LocalApiHost.DisplayPort();
    return port is null ? null : string.Format(copy.ApiPortStatus, port.Value);
  }
}
