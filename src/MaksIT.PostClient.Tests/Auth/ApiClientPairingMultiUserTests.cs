using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using MaksIT.PostClient.Shared.Tls;


namespace MaksIT.PostClient.Tests.Auth;


[Collection(ProcessEnvironment.Name)]
public class ApiClientPairingMultiUserTests {
  [Fact]
  public void DetectLocal_WorksFromFreshUserProfile_WhenMachinePairingExists() {
    var previousConfig = Environment.GetEnvironmentVariable(AppPaths.ConfigEnv);
    var previousShared = Environment.GetEnvironmentVariable(SharedMailPaths.Env);
    var config = Path.Combine(Path.GetTempPath(), "postclient-pair-user-" + Guid.NewGuid().ToString("N"));
    var shared = Path.Combine(Path.GetTempPath(), "postclient-pair-shared-" + Guid.NewGuid().ToString("N"));
    Environment.SetEnvironmentVariable(AppPaths.ConfigEnv, config);
    Environment.SetEnvironmentVariable(SharedMailPaths.Env, shared);
    SharedMailPaths.ResetWindowsRootCache();
    try {
      Directory.CreateDirectory(config);
      Directory.CreateDirectory(shared);
      var preferred = FreeLoopbackPort();
      var provisioned = InstallCertificate.ProvisionConnection(preferred);
      Assert.True(File.Exists(SharedMailPaths.PairingFile()));
      Assert.True(File.Exists(SharedMailPaths.ConnectionFile()));

      // Simulate a second Windows profile: empty LocalAppData, readable ProgramData pairing.
      Assert.False(ApiClientPairing.IsPaired());
      Assert.True(ApiClientPairing.TryDetectLocal(out var detected, out var key));
      Assert.Equal(preferred, detected.Port);
      Assert.Equal(provisioned.ApiKey, key);

      ApiClientPairing.Apply(detected, key);
      Assert.True(ApiClientPairing.IsPaired());
      Assert.Equal(provisioned.ApiKey, ApiClientPairing.TryGetUserApiKey());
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

  [Fact]
  public void RefreshStaleLoopback_AdoptsMachinePort_WhenUserStillOnOldPort() {
    var previousConfig = Environment.GetEnvironmentVariable(AppPaths.ConfigEnv);
    var previousShared = Environment.GetEnvironmentVariable(SharedMailPaths.Env);
    var config = Path.Combine(Path.GetTempPath(), "postclient-pair-stale-" + Guid.NewGuid().ToString("N"));
    var shared = Path.Combine(Path.GetTempPath(), "postclient-pair-stale-shared-" + Guid.NewGuid().ToString("N"));
    Environment.SetEnvironmentVariable(AppPaths.ConfigEnv, config);
    Environment.SetEnvironmentVariable(SharedMailPaths.Env, shared);
    SharedMailPaths.ResetWindowsRootCache();
    try {
      Directory.CreateDirectory(config);
      Directory.CreateDirectory(shared);
      var first = FreeLoopbackPort();
      var provisioned = InstallCertificate.ProvisionConnection(first);
      ApiClientPairing.Apply(
        new ApiConnectionInfo {
          BaseUrl = "https://127.0.0.1:" + first,
          Port = first,
          Thumbprint = provisioned.Connection.Thumbprint
        },
        provisioned.ApiKey);

      var second = FreeLoopbackPort();
      Assert.NotEqual(first, second);
      var moved = InstallCertificate.ProvisionConnection(second);
      Assert.Equal(provisioned.ApiKey, moved.ApiKey);

      Assert.True(ApiClientPairing.TryRefreshStaleLoopbackPairing());
      var stored = ApiClientPairing.TryReadUserConnection();
      Assert.NotNull(stored);
      Assert.Equal(second, stored.Port);
      Assert.Equal("https://127.0.0.1:" + second, stored.BaseUrl.TrimEnd('/'));
      Assert.False(ApiClientPairing.TryRefreshStaleLoopbackPairing());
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

  [Fact]
  [SupportedOSPlatform("windows")]
  public void PairingFile_GrantsBuiltinUsersRead_OnWindows() {
    if (!OperatingSystem.IsWindows())
      return;

    var previousShared = Environment.GetEnvironmentVariable(SharedMailPaths.Env);
    var shared = Path.Combine(Path.GetTempPath(), "postclient-pair-acl-" + Guid.NewGuid().ToString("N"));
    Environment.SetEnvironmentVariable(SharedMailPaths.Env, shared);
    SharedMailPaths.ResetWindowsRootCache();
    try {
      Directory.CreateDirectory(shared);
      var preferred = FreeLoopbackPort();
      InstallCertificate.ProvisionConnection(preferred);
      var path = SharedMailPaths.PairingFile();
      Assert.True(File.Exists(path));
      var security = new FileInfo(path).GetAccessControl();
      var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
      var allowRead = security.GetAccessRules(true, true, typeof(SecurityIdentifier))
        .Cast<FileSystemAccessRule>()
        .Any(rule =>
          rule.IdentityReference.Equals(users)
          && rule.AccessControlType == AccessControlType.Allow
          && (rule.FileSystemRights & FileSystemRights.ReadData) != 0);
      Assert.True(allowRead);
    }
    finally {
      Environment.SetEnvironmentVariable(SharedMailPaths.Env, previousShared);
      SharedMailPaths.ResetWindowsRootCache();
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
