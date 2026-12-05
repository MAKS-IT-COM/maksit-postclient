using System.Text.Json;
using MaksIT.PostClient.Shared.Tls;


namespace MaksIT.PostClient.Shared.Auth;


/// <summary>
/// Uniform client pairing: user-scoped connection hint + user Api key secret.
/// Detect local only prefills from the machine store when readable.
/// </summary>
public static class ApiClientPairing {
  public const string ConnectionEnv = "POSTCLIENT_CONNECTION_FILE";

  public static string UserConnectionFile() {
    var fromEnv = Environment.GetEnvironmentVariable(ConnectionEnv);
    if (!string.IsNullOrWhiteSpace(fromEnv))
      return Path.GetFullPath(fromEnv.Trim());
    return Path.Combine(AppPaths.ConfigDirectory(), "connection.json");
  }

  public static bool IsPaired() {
    var connection = TryReadUserConnection();
    if (connection is null
        || string.IsNullOrWhiteSpace(connection.BaseUrl)
        || string.IsNullOrWhiteSpace(connection.Thumbprint))
      return false;
    return !string.IsNullOrWhiteSpace(TryGetUserApiKey());
  }

  public static ApiConnectionInfo? TryReadUserConnection() {
    var path = UserConnectionFile();
    if (!File.Exists(path))
      return null;
    try {
      return JsonSerializer.Deserialize<ApiConnectionInfo>(File.ReadAllText(path));
    }
    catch {
      return null;
    }
  }

  public static void WriteUserConnection(ApiConnectionInfo connection) {
    ArgumentNullException.ThrowIfNull(connection);
    var path = UserConnectionFile();
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(
      path,
      JsonSerializer.Serialize(connection, new JsonSerializerOptions { WriteIndented = true }));
  }

  public static string? TryGetUserApiKey() {
    var store = new FileSecretStore();
    var result = store.Get(FileSecretStore.ApiKeySecretKey);
    return result.IsSuccess && !string.IsNullOrWhiteSpace(result.Value) ? result.Value : null;
  }

  public static void SaveUserApiKey(string apiKey) {
    if (string.IsNullOrWhiteSpace(apiKey))
      throw new ArgumentException("Api key is required.", nameof(apiKey));
    var store = new FileSecretStore();
    var saved = store.Put(FileSecretStore.ApiKeySecretKey, apiKey.Trim());
    if (!saved.IsSuccess)
      throw new InvalidOperationException(string.Join("; ", saved.Messages));
  }

  public static string? TryGetMachineApiKey() {
    var store = new SharedSecretStore();
    var result = store.Get(FileSecretStore.ApiKeySecretKey);
    return result.IsSuccess && !string.IsNullOrWhiteSpace(result.Value) ? result.Value : null;
  }

  /// <summary>
  /// Prefill from machine connection.json + machine Api key when the client can read them.
  /// </summary>
  public static bool TryDetectLocal(out ApiConnectionInfo connection, out string apiKey) {
    connection = new ApiConnectionInfo();
    apiKey = "";
    var machine = InstallCertificate.TryReadConnection();
    if (machine is null
        || string.IsNullOrWhiteSpace(machine.BaseUrl)
        || string.IsNullOrWhiteSpace(machine.Thumbprint)
        || machine.Port <= 0)
      return false;
    var key = TryGetMachineApiKey();
    if (string.IsNullOrWhiteSpace(key))
      return false;
    connection = new ApiConnectionInfo {
      BaseUrl = machine.BaseUrl.Trim().TrimEnd('/'),
      Port = machine.Port,
      Thumbprint = machine.Thumbprint
    };
    apiKey = key;
    return true;
  }

  /// <summary>
  /// Same-machine UI+Api: when user connection.json still points at an old loopback port
  /// after the host rebinds, adopt the current machine BaseUrl/Port (and key).
  /// Does not change an intentional remote (non-loopback) pairing.
  /// </summary>
  public static bool TryRefreshStaleLoopbackPairing() {
    if (!TryDetectLocal(out var machine, out var key))
      return false;
    if (!IsLoopbackUrl(machine.BaseUrl))
      return false;

    var user = TryReadUserConnection();
    if (user is null
        || string.IsNullOrWhiteSpace(user.BaseUrl)
        || string.IsNullOrWhiteSpace(user.Thumbprint)) {
      Apply(machine, key);
      return true;
    }

    if (!IsLoopbackUrl(user.BaseUrl))
      return false;

    var userUrl = user.BaseUrl.Trim().TrimEnd('/');
    var machineUrl = machine.BaseUrl.Trim().TrimEnd('/');
    var sameEndpoint = string.Equals(userUrl, machineUrl, StringComparison.OrdinalIgnoreCase)
      && user.Port == machine.Port
      && string.Equals(user.Thumbprint, machine.Thumbprint, StringComparison.OrdinalIgnoreCase);
    var userKey = TryGetUserApiKey();
    var sameKey = !string.IsNullOrWhiteSpace(userKey)
      && string.Equals(userKey, key, StringComparison.Ordinal);
    if (sameEndpoint && sameKey)
      return false;

    Apply(machine, key);
    return true;
  }

  public static bool IsLoopbackUrl(string? baseUrl) {
    if (string.IsNullOrWhiteSpace(baseUrl))
      return false;
    return Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var uri) && uri.IsLoopback;
  }

  public static void Apply(ApiConnectionInfo connection, string apiKey) {
    ArgumentNullException.ThrowIfNull(connection);
    if (string.IsNullOrWhiteSpace(apiKey))
      throw new ArgumentException("Api key is required.", nameof(apiKey));
    if (string.IsNullOrWhiteSpace(connection.BaseUrl))
      throw new ArgumentException("BaseUrl is required.", nameof(connection));
    if (string.IsNullOrWhiteSpace(connection.Thumbprint))
      throw new ArgumentException("Thumbprint is required.", nameof(connection));
    if (connection.Port <= 0 && Uri.TryCreate(connection.BaseUrl, UriKind.Absolute, out var uri))
      connection.Port = uri.Port;
    WriteUserConnection(connection);
    SaveUserApiKey(apiKey);
  }

  public static bool TryParsePairingText(string text, out ApiConnectionInfo connection, out string apiKey) {
    connection = new ApiConnectionInfo();
    apiKey = "";
    if (string.IsNullOrWhiteSpace(text))
      return false;
    string? baseUrl = null;
    string? thumbprint = null;
    string? key = null;
    var port = 0;
    foreach (var raw in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)) {
      var line = raw.Trim();
      if (line.Length == 0 || line.StartsWith('#'))
        continue;
      var eq = line.IndexOf('=');
      if (eq <= 0)
        continue;
      var name = line[..eq].Trim();
      var value = line[(eq + 1)..].Trim();
      if (string.Equals(name, "BaseUrl", StringComparison.OrdinalIgnoreCase))
        baseUrl = value.TrimEnd('/');
      else if (string.Equals(name, "Thumbprint", StringComparison.OrdinalIgnoreCase))
        thumbprint = value;
      else if (string.Equals(name, "ApiKey", StringComparison.OrdinalIgnoreCase))
        key = value;
      else if (string.Equals(name, "Port", StringComparison.OrdinalIgnoreCase)
               && int.TryParse(value, out var parsed))
        port = parsed;
    }

    if (string.IsNullOrWhiteSpace(baseUrl)
        || string.IsNullOrWhiteSpace(thumbprint)
        || string.IsNullOrWhiteSpace(key))
      return false;
    if (port <= 0 && Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri))
      port = uri.Port;
    connection = new ApiConnectionInfo {
      BaseUrl = baseUrl,
      Thumbprint = thumbprint,
      Port = port
    };
    apiKey = key;
    return true;
  }
}
