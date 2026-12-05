using System.Security.AccessControl;
using System.Security.Principal;


namespace MaksIT.PostClient.Shared.App;


/// <summary>
/// Machine folder shared by every account and the sync service.
/// ProgramData on Windows, /var/lib on Linux, and /Users/Shared on macOS.
/// UI and Api must resolve the same root so Hub tokens and mail stay visible after restart.
/// </summary>
public static class SharedMailPaths {
  public const string Env = "POSTCLIENT_SHARED_DIR";

  private static string? _windowsRoot;

  public static string Root() {
    var fromEnv = Environment.GetEnvironmentVariable(Env);
    if (!string.IsNullOrWhiteSpace(fromEnv))
      return Path.GetFullPath(fromEnv.Trim());
    if (OperatingSystem.IsWindows())
      return WindowsRoot();
    if (OperatingSystem.IsMacOS())
      return Path.Combine("/Users/Shared", AppPaths.BrandFolder, AppPaths.ProductName);
    return Path.Combine("/var/lib", "maksit", AppPaths.ProductId);
  }

  public static string AccountsDirectory() =>
    Path.Combine(Root(), "accounts");

  public static string AccountDirectory(string mailboxId) =>
    Path.Combine(AccountsDirectory(), mailboxId);

  public static string AccountFile(string mailboxId) =>
    Path.Combine(AccountDirectory(mailboxId), "account.json");

  public static string ConfigurationFile() =>
    Path.Combine(Root(), "configuration.json");

  public static string TlsDirectory() =>
    Path.Combine(Root(), "tls");

  public static string TlsCertificateFile() =>
    Path.Combine(TlsDirectory(), "server.pfx");

  public static string ConnectionFile() =>
    Path.Combine(Root(), "connection.json");

  /// <summary>Operator-visible port / BaseUrl / Api key after host provision (Windows + Linux).</summary>
  public static string PairingFile() =>
    Path.Combine(Root(), "pairing.txt");

  public static string SyncLockFile() =>
    Path.Combine(Root(), "sync.lock");

  /// <summary>Clears the cached Windows root (tests only).</summary>
  public static void ResetWindowsRootCache() =>
    _windowsRoot = null;

  private static string WindowsRoot() {
    if (_windowsRoot is not null)
      return _windowsRoot;

    var programData = Path.Combine(
      Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
      AppPaths.BrandFolder,
      AppPaths.ProductName);
    var fallback = Path.GetFullPath(Path.Combine(
      Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments),
      "..",
      AppPaths.BrandFolder,
      AppPaths.ProductName));

    // Prefer whichever machine store already exists so UI and Api never diverge after restart.
    if (HasStore(programData)) {
      TryEnsureUsersAccess(programData);
      _windowsRoot = programData;
      return programData;
    }

    if (HasStore(fallback)) {
      _windowsRoot = fallback;
      return fallback;
    }

    if (TryCreate(programData)) {
      TryEnsureUsersAccess(programData);
      _windowsRoot = programData;
      return programData;
    }

    TryCreate(fallback);
    _windowsRoot = fallback;
    return fallback;
  }

  private static bool HasStore(string path) {
    if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
      return false;
    return File.Exists(Path.Combine(path, "configuration.json"))
      || File.Exists(Path.Combine(path, "service-secrets.bin"))
      || File.Exists(Path.Combine(path, "connection.json"))
      || Directory.Exists(Path.Combine(path, "accounts"));
  }

  private static bool TryCreate(string path) {
    try {
      Directory.CreateDirectory(path);
      var probe = Path.Combine(path, ".write-probe");
      File.WriteAllText(probe, "");
      File.Delete(probe);
      return true;
    }
    catch {
      return false;
    }
  }

  private static void TryEnsureUsersAccess(string path) {
    try {
      if (!OperatingSystem.IsWindows() || !Directory.Exists(path))
        return;
      var info = new DirectoryInfo(path);
      var security = info.GetAccessControl();
      security.AddAccessRule(new FileSystemAccessRule(
        new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
        FileSystemRights.Modify,
        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
        PropagationFlags.None,
        AccessControlType.Allow));
      security.AddAccessRule(new FileSystemAccessRule(
        new SecurityIdentifier(WellKnownSidType.LocalServiceSid, null),
        FileSystemRights.Modify,
        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
        PropagationFlags.None,
        AccessControlType.Allow));
      info.SetAccessControl(security);
    }
    catch {
    }
  }
}
