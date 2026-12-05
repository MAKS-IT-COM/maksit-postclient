using System.Net;
using MaksIT.PostClient.Shared.Auth;
using MaksIT.PostClient.Shared.Tls;


namespace MaksIT.PostClient.Shared.App;


public enum ApiPlacement {
  Unknown,
  Local,
  Remote
}


/// <summary>
/// Detects whether Postclient Api is on this PC or remote.
/// Prefer the user-paired connection; fall back to machine connection.json for Detect/info.
/// </summary>
public static class LocalApiHost {
  /// <summary>
  /// True when the install wrote a loopback Api connection under the shared machine root.
  /// </summary>
  public static bool IsCoLocated() =>
    Placement() == ApiPlacement.Local
    && (File.Exists(SharedMailPaths.ConfigurationFile())
      || Directory.Exists(SharedMailPaths.AccountsDirectory())
      || File.Exists(SharedMailPaths.ConnectionFile())
      || File.Exists(ApiClientPairing.UserConnectionFile()));

  /// <summary>
  /// Local = loopback BaseUrl or port-only install; Remote = non-loopback BaseUrl; Unknown = no connection file.
  /// </summary>
  public static ApiPlacement Placement() {
    var info = TryReadDisplayConnection();
    if (info is null)
      return ApiPlacement.Unknown;
    if (!string.IsNullOrWhiteSpace(info.BaseUrl))
      return IsLoopback(info.BaseUrl) ? ApiPlacement.Local : ApiPlacement.Remote;
    return info.Port > 0 ? ApiPlacement.Local : ApiPlacement.Unknown;
  }

  public static string? DisplayBaseUrl() {
    var info = TryReadDisplayConnection();
    if (info is null)
      return null;
    if (!string.IsNullOrWhiteSpace(info.BaseUrl))
      return info.BaseUrl.Trim().TrimEnd('/');
    if (info.Port > 0)
      return "https://127.0.0.1:" + info.Port;
    return null;
  }

  public static int? DisplayPort() {
    var info = TryReadDisplayConnection();
    if (info is null)
      return null;
    if (info.Port > 0)
      return info.Port;
    if (!string.IsNullOrWhiteSpace(info.BaseUrl)
        && Uri.TryCreate(info.BaseUrl.Trim(), UriKind.Absolute, out var uri)
        && uri.Port > 0)
      return uri.Port;
    return null;
  }

  public static ApiConnectionInfo? TryReadDisplayConnection() =>
    ApiClientPairing.TryReadUserConnection() ?? InstallCertificate.TryReadConnection();

  public static bool IsLoopback(string? baseUrl) {
    if (string.IsNullOrWhiteSpace(baseUrl))
      return false;
    if (!Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var uri))
      return false;
    if (uri.IsLoopback)
      return true;
    if (IPAddress.TryParse(uri.Host, out var address))
      return IPAddress.IsLoopback(address);
    return string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase);
  }
}
