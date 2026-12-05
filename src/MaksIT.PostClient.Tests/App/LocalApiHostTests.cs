using System.Text.Json;
using MaksIT.PostClient.Shared.Tls;


namespace MaksIT.PostClient.Tests.App;


public class LocalApiHostTests {
  [Theory]
  [InlineData("https://127.0.0.1:7843", true)]
  [InlineData("https://localhost:7843/", true)]
  [InlineData("https://mail.example.com:7843", false)]
  [InlineData("", false)]
  public void IsLoopback_DetectsLocalHosts(string url, bool expected) =>
    Assert.Equal(expected, LocalApiHost.IsLoopback(url));

  [Fact]
  public void IsCoLocated_TrueWhenLoopbackConnectionAndSharedRootExist() {
    var previous = Environment.GetEnvironmentVariable(SharedMailPaths.Env);
    var root = Path.Combine(Path.GetTempPath(), "postclient-local-api-" + Guid.NewGuid().ToString("N"));
    Environment.SetEnvironmentVariable(SharedMailPaths.Env, root);
    SharedMailPaths.ResetWindowsRootCache();
    try {
      Directory.CreateDirectory(root);
      File.WriteAllText(
        SharedMailPaths.ConnectionFile(),
        JsonSerializer.Serialize(new ApiConnectionInfo {
          BaseUrl = "https://127.0.0.1:7843",
          Port = 7843,
          Thumbprint = "abc"
        }));
      File.WriteAllText(SharedMailPaths.ConfigurationFile(), "{}");
      Assert.Equal(ApiPlacement.Local, LocalApiHost.Placement());
      Assert.True(LocalApiHost.IsCoLocated());
      Assert.Equal("https://127.0.0.1:7843", LocalApiHost.DisplayBaseUrl());
      Assert.Equal(7843, LocalApiHost.DisplayPort());
    }
    finally {
      Environment.SetEnvironmentVariable(SharedMailPaths.Env, previous);
      SharedMailPaths.ResetWindowsRootCache();
      if (Directory.Exists(root))
        Directory.Delete(root, recursive: true);
    }
  }

  [Fact]
  public void Placement_RemoteWhenNonLoopbackBaseUrl() {
    var previous = Environment.GetEnvironmentVariable(SharedMailPaths.Env);
    var root = Path.Combine(Path.GetTempPath(), "postclient-remote-api-" + Guid.NewGuid().ToString("N"));
    Environment.SetEnvironmentVariable(SharedMailPaths.Env, root);
    SharedMailPaths.ResetWindowsRootCache();
    try {
      Directory.CreateDirectory(root);
      File.WriteAllText(
        SharedMailPaths.ConnectionFile(),
        JsonSerializer.Serialize(new ApiConnectionInfo {
          BaseUrl = "https://mail.example.com:7843",
          Port = 7843,
          Thumbprint = "abc"
        }));
      Assert.Equal(ApiPlacement.Remote, LocalApiHost.Placement());
      Assert.False(LocalApiHost.IsCoLocated());
      Assert.Equal("https://mail.example.com:7843", LocalApiHost.DisplayBaseUrl());
    }
    finally {
      Environment.SetEnvironmentVariable(SharedMailPaths.Env, previous);
      SharedMailPaths.ResetWindowsRootCache();
      if (Directory.Exists(root))
        Directory.Delete(root, recursive: true);
    }
  }
}
