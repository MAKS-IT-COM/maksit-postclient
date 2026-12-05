using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using MaksIT.PostClient.Shared.Auth;


namespace MaksIT.PostClient.Shared.Tls;


public sealed class ApiConnectionInfo {
  public string BaseUrl { get; set; } = "https://127.0.0.1:7843";

  public string Thumbprint { get; set; } = "";

  public int Port { get; set; } = 7843;
}


public sealed class ApiProvisionResult {
  public required ApiConnectionInfo Connection { get; init; }

  public required string ApiKey { get; init; }

  public required bool CreatedApiKey { get; init; }
}


/// <summary>
/// Self-signed TLS material for the local Api host (FileZilla Server-style pin).
/// </summary>
public static class InstallCertificate {
  public const int DefaultPort = 7843;
  public const int PortScanLimit = 200;
  public const string Password = "PostClientLocalTls";
  public const string ProvisionConnectionSwitch = "--provision-connection";
  public const string PortSwitch = "--port";

  public static X509Certificate2 Ensure(out ApiConnectionInfo connection) {
    var provisioned = ProvisionConnection(preferredPort: null, createKeyIfMissing: true);
    connection = provisioned.Connection;
    return LoadOrCreateCertificate();
  }

  /// <summary>
  /// Host install / first bind: pick a free loopback port, write connection.json, ensure Api key, write pairing.txt.
  /// </summary>
  public static ApiProvisionResult ProvisionConnection(
    int? preferredPort = null,
    bool createKeyIfMissing = true,
    bool requirePreferredPort = false) {
    Directory.CreateDirectory(SharedMailPaths.Root());
    Directory.CreateDirectory(SharedMailPaths.TlsDirectory());
    var cert = LoadOrCreateCertificate();
    var existing = TryReadConnection();
    var preferred = preferredPort is > 0 and <= 65535
      ? preferredPort.Value
      : existing is { Port: > 0 and <= 65535 }
        ? existing.Port
        : DefaultPort;
    if (requirePreferredPort && preferredPort is > 0 and <= 65535 && !IsLoopbackPortFree(preferredPort.Value))
      throw new InvalidOperationException("Port " + preferredPort.Value + " is busy on loopback.");
    var port = requirePreferredPort && preferredPort is > 0
      ? preferredPort.Value
      : ResolveListenPort(preferred);
    var connection = new ApiConnectionInfo {
      Port = port,
      BaseUrl = "https://127.0.0.1:" + port,
      Thumbprint = cert.Thumbprint ?? ""
    };
    WriteConnection(connection);

    var store = new SharedSecretStore();
    var existingKey = store.Get(FileSecretStore.ApiKeySecretKey);
    var created = false;
    string apiKey;
    if (existingKey.IsSuccess && !string.IsNullOrWhiteSpace(existingKey.Value))
      apiKey = existingKey.Value!;
    else if (createKeyIfMissing) {
      apiKey = CreateApiKey();
      var saved = store.Put(FileSecretStore.ApiKeySecretKey, apiKey);
      if (!saved.IsSuccess)
        throw new InvalidOperationException(string.Join("; ", saved.Messages));
      created = true;
    }
    else
      throw new InvalidOperationException("Api key is missing. Run provision again.");

    WritePairingFile(connection, apiKey);
    return new ApiProvisionResult {
      Connection = connection,
      ApiKey = apiKey,
      CreatedApiKey = created
    };
  }

  public static int ResolveListenPort(int preferred) {
    var start = preferred is > 0 and <= 65535 ? preferred : DefaultPort;
    for (var i = 0; i < PortScanLimit; i++) {
      var candidate = start + i;
      if (candidate > 65535)
        break;
      if (IsLoopbackPortFree(candidate))
        return candidate;
    }

    throw new InvalidOperationException(
      "No free loopback port found from " + start + " within " + PortScanLimit + " candidates.");
  }

  public static bool IsLoopbackPortFree(int port) {
    if (port is < 1 or > 65535)
      return false;
    TcpListener? listener = null;
    try {
      listener = new TcpListener(IPAddress.Loopback, port);
      listener.Start();
      return true;
    }
    catch (SocketException) {
      return false;
    }
    finally {
      try {
        listener?.Stop();
      }
      catch {
      }
    }
  }

  public static ApiConnectionInfo? TryReadConnection() {
    var path = SharedMailPaths.ConnectionFile();
    if (!File.Exists(path))
      return null;
    try {
      return JsonSerializer.Deserialize<ApiConnectionInfo>(File.ReadAllText(path));
    }
    catch {
      return null;
    }
  }

  public static void WriteConnection(ApiConnectionInfo connection) {
    ArgumentNullException.ThrowIfNull(connection);
    var path = SharedMailPaths.ConnectionFile();
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(
      path,
      JsonSerializer.Serialize(connection, new JsonSerializerOptions { WriteIndented = true }));
  }

  public static void WritePairingFile(ApiConnectionInfo connection, string apiKey) {
    ArgumentNullException.ThrowIfNull(connection);
    var path = SharedMailPaths.PairingFile();
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    var text = new StringBuilder();
    text.AppendLine("BaseUrl=" + connection.BaseUrl.TrimEnd('/'));
    text.AppendLine("Port=" + connection.Port);
    text.AppendLine("Thumbprint=" + connection.Thumbprint);
    text.AppendLine("ApiKey=" + apiKey);
    File.WriteAllText(path, text.ToString());
    SharedSecretStore.Protect(path);
  }

  public static bool TryParsePortArgument(string[] args, out int? port, out string? error) {
    port = null;
    error = null;
    for (var i = 0; i < args.Length; i++) {
      if (!string.Equals(args[i], PortSwitch, StringComparison.OrdinalIgnoreCase))
        continue;
      if (i + 1 >= args.Length) {
        error = PortSwitch + " requires a number.";
        return false;
      }

      if (!int.TryParse(args[i + 1], out var value) || value is < 1 or > 65535) {
        error = "Port must be between 1 and 65535.";
        return false;
      }

      port = value;
      return true;
    }

    return true;
  }

  private static X509Certificate2 LoadOrCreateCertificate() {
    Directory.CreateDirectory(SharedMailPaths.TlsDirectory());
    var pfx = SharedMailPaths.TlsCertificateFile();
    if (File.Exists(pfx))
      return X509CertificateLoader.LoadPkcs12FromFile(pfx, Password, X509KeyStorageFlags.Exportable);

    var cert = Create();
    File.WriteAllBytes(pfx, cert.Export(X509ContentType.Pfx, Password));
    SharedSecretStore.Protect(pfx);
    return cert;
  }

  private static string CreateApiKey() {
    var bytes = RandomNumberGenerator.GetBytes(32);
    return Convert.ToHexString(bytes).ToLowerInvariant();
  }

  private static X509Certificate2 Create() {
    using var key = RSA.Create(2048);
    var request = new CertificateRequest(
      "CN=MaksIT Postclient Api",
      key,
      HashAlgorithmName.SHA256,
      RSASignaturePadding.Pkcs1);
    request.CertificateExtensions.Add(
      new X509BasicConstraintsExtension(false, false, 0, false));
    request.CertificateExtensions.Add(
      new X509KeyUsageExtension(
        X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
        true));
    var san = new SubjectAlternativeNameBuilder();
    san.AddDnsName("localhost");
    san.AddIpAddress(IPAddress.Loopback);
    san.AddIpAddress(IPAddress.IPv6Loopback);
    request.CertificateExtensions.Add(san.Build());
    var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
    return X509CertificateLoader.LoadPkcs12(
      cert.Export(X509ContentType.Pfx, Password),
      Password,
      X509KeyStorageFlags.Exportable);
  }
}
