using System.Net;
using System.Net.Sockets;
using MaksIT.PostClient.Shared.Auth;
using MaksIT.PostClient.Shared.Tls;


namespace MaksIT.PostClient.Tests.Tls;


[Collection(ProcessEnvironment.Name)]
public class InstallCertificateTests {
  [Fact]
  public void ResolveListenPort_UsesPreferredWhenFree() {
    var port = FreeLoopbackPort();
    Assert.Equal(port, InstallCertificate.ResolveListenPort(port));
  }

  [Fact]
  public void ResolveListenPort_SkipsBusyPreferred() {
    var busy = FreeLoopbackPort();
    var listener = new TcpListener(IPAddress.Loopback, busy);
    listener.Start();
    try {
      var resolved = InstallCertificate.ResolveListenPort(busy);
      Assert.NotEqual(busy, resolved);
      Assert.True(resolved > busy);
    }
    finally {
      listener.Stop();
    }
  }

  [Fact]
  public void ProvisionConnection_WritesConnectionKeyAndPairing() {
    var previousShared = Environment.GetEnvironmentVariable(SharedMailPaths.Env);
    var root = Path.Combine(Path.GetTempPath(), "postclient-provision-" + Guid.NewGuid().ToString("N"));
    Environment.SetEnvironmentVariable(SharedMailPaths.Env, root);
    SharedMailPaths.ResetWindowsRootCache();
    try {
      var preferred = FreeLoopbackPort();
      var result = InstallCertificate.ProvisionConnection(preferred);
      Assert.Equal(preferred, result.Connection.Port);
      Assert.Equal("https://127.0.0.1:" + preferred, result.Connection.BaseUrl);
      Assert.False(string.IsNullOrWhiteSpace(result.Connection.Thumbprint));
      Assert.False(string.IsNullOrWhiteSpace(result.ApiKey));
      Assert.True(result.CreatedApiKey);
      Assert.True(File.Exists(SharedMailPaths.ConnectionFile()));
      Assert.True(File.Exists(SharedMailPaths.PairingFile()));
      Assert.True(File.Exists(SharedMailPaths.TlsCertificateFile()));

      var again = InstallCertificate.ProvisionConnection(preferred);
      Assert.Equal(result.ApiKey, again.ApiKey);
      Assert.False(again.CreatedApiKey);
      Assert.Equal(preferred, again.Connection.Port);

      Assert.True(ApiClientPairing.TryDetectLocal(out var detected, out var key));
      Assert.Equal(preferred, detected.Port);
      Assert.Equal(result.ApiKey, key);
    }
    finally {
      Environment.SetEnvironmentVariable(SharedMailPaths.Env, previousShared);
      SharedMailPaths.ResetWindowsRootCache();
      if (Directory.Exists(root))
        Directory.Delete(root, recursive: true);
    }
  }

  [Fact]
  public void TryParsePairingText_RoundTripsPairingFile() {
    var text = """
      BaseUrl=https://127.0.0.1:7901
      Port=7901
      Thumbprint=ABC123
      ApiKey=deadbeef
      """;
    Assert.True(ApiClientPairing.TryParsePairingText(text, out var connection, out var key));
    Assert.Equal(7901, connection.Port);
    Assert.Equal("https://127.0.0.1:7901", connection.BaseUrl);
    Assert.Equal("ABC123", connection.Thumbprint);
    Assert.Equal("deadbeef", key);
  }

  [Fact]
  public void Apply_WritesUserConnectionAndKey() {
    var previousConfig = Environment.GetEnvironmentVariable(AppPaths.ConfigEnv);
    var previousShared = Environment.GetEnvironmentVariable(SharedMailPaths.Env);
    var config = Path.Combine(Path.GetTempPath(), "postclient-user-" + Guid.NewGuid().ToString("N"));
    var shared = Path.Combine(Path.GetTempPath(), "postclient-shared-" + Guid.NewGuid().ToString("N"));
    Environment.SetEnvironmentVariable(AppPaths.ConfigEnv, config);
    Environment.SetEnvironmentVariable(SharedMailPaths.Env, shared);
    SharedMailPaths.ResetWindowsRootCache();
    try {
      Directory.CreateDirectory(config);
      ApiClientPairing.Apply(
        new ApiConnectionInfo {
          BaseUrl = "https://127.0.0.1:7902",
          Port = 7902,
          Thumbprint = "thumb"
        },
        "key-1");
      Assert.True(ApiClientPairing.IsPaired());
      var stored = ApiClientPairing.TryReadUserConnection();
      Assert.NotNull(stored);
      Assert.Equal(7902, stored!.Port);
      Assert.Equal("key-1", ApiClientPairing.TryGetUserApiKey());
    }
    finally {
      Environment.SetEnvironmentVariable(AppPaths.ConfigEnv, previousConfig);
      Environment.SetEnvironmentVariable(SharedMailPaths.Env, previousShared);
      SharedMailPaths.ResetWindowsRootCache();
      if (Directory.Exists(config))
        Directory.Delete(config, recursive: true);
      if (Directory.Exists(shared))
        Directory.Delete(shared, recursive: true);
    }
  }

  private static int FreeLoopbackPort() {
    var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    var port = ((IPEndPoint)listener.LocalEndpoint).Port;
    listener.Stop();
    return port;
  }
}
