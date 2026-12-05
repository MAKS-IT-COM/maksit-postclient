using System.Diagnostics;
using System.Security.Principal;
using MaksIT.Results;


namespace MaksIT.PostClient.Engine.Mail;


/// <summary>
/// Registers the PostClient Api host as the mail sync server (HTTPS + background sync).
/// Windows: auto-start LocalService. Linux: systemd unit as user postclient.
/// Called by installers and <c>MaksIT.PostClient --install-service</c>, not by the desktop UI.
/// </summary>
public sealed class MailSyncRegistrar {
  public const string InstallServiceSwitch = "--install-service";
  public const string UpgradeServiceSwitch = "--upgrade-service";
  public const string UninstallServiceSwitch = "--uninstall-service";
  public const string UnitName = "maksit-postclient-sync.service";
  public const string WindowsServiceName = "MaksITPostclientSync";
  public const string LinuxServiceUser = "postclient";
  public const string ApiFileNameWindows = "MaksIT.PostClient.exe";
  public const string ApiFileNameUnix = "MaksIT.PostClient";
  public const string LinuxInstallRoot = "/opt/maksit/postclient";
  public const string LinuxDataRoot = "/var/lib/maksit/postclient";

  public static string LinuxUnitPath() =>
    Path.Combine("/etc/systemd/system", UnitName);

  public static string? ResolveApiExecutable(string? hint = null) {
    if (!string.IsNullOrWhiteSpace(hint) && File.Exists(hint))
      return hint;
    var dir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
    foreach (var name in new[] { ApiFileNameWindows, ApiFileNameUnix }) {
      var candidate = Path.Combine(dir, name);
      if (File.Exists(candidate))
        return candidate;
    }

    var sibling = Path.GetFullPath(Path.Combine(dir, "..", "MaksIT.PostClient"));
    foreach (var name in new[] { ApiFileNameWindows, ApiFileNameUnix }) {
      var candidate = Path.Combine(sibling, name);
      if (File.Exists(candidate))
        return candidate;
      var debug = Path.Combine(sibling, "bin", "Debug", "net10.0", name);
      if (File.Exists(debug))
        return debug;
      var release = Path.Combine(sibling, "bin", "Release", "net10.0", name);
      if (File.Exists(release))
        return release;
    }

    return null;
  }

  public static string LinuxUnit(string executable) {
    var start = executable.Contains(' ') || executable.Contains('\t')
      ? "\"" + executable + "\""
      : executable;
    return "[Unit]\n"
      + "Description=MaksIT Postclient Api\n"
      + "After=network-online.target\n"
      + "\n"
      + "[Service]\n"
      + "Type=notify\n"
      + "User=" + LinuxServiceUser + "\n"
      + "Group=" + LinuxServiceUser + "\n"
      + "ExecStart=" + start + "\n"
      + "Restart=on-failure\n"
      + "RestartSec=15\n"
      + "NoNewPrivileges=true\n"
      + "ProtectHome=read-only\n"
      + "ReadWritePaths=" + LinuxDataRoot + "\n"
      + "\n"
      + "[Install]\n"
      + "WantedBy=multi-user.target\n";
  }

  public static string WindowsCreateArguments(string executable) =>
    "create " + WindowsServiceName
    + " binPath= \"\\\"" + executable + "\\\"\""
    + " start= auto obj= \"NT AUTHORITY\\LocalService\""
    + " DisplayName= \"MaksIT Postclient Api\"";

  public static string WindowsConfigArguments(string executable) =>
    "config " + WindowsServiceName
    + " binPath= \"\\\"" + executable + "\\\"\""
    + " start= auto obj= \"NT AUTHORITY\\LocalService\""
    + " DisplayName= \"MaksIT Postclient Api\"";

  public static string WindowsDeleteArguments() =>
    "delete " + WindowsServiceName;

  public static string WindowsQueryArguments() =>
    "query " + WindowsServiceName;

  public bool IsInstalled() {
    if (OperatingSystem.IsWindows())
      return Run("sc.exe", WindowsQueryArguments(), elevate: false).IsSuccess;
    if (OperatingSystem.IsLinux())
      return File.Exists(LinuxUnitPath());
    return false;
  }

  public Result Install(string? executable = null) {
    var exe = ResolveApiExecutable(executable);
    if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
      return Result.BadRequest("The Postclient Api program file was not found.");
    if (OperatingSystem.IsWindows())
      return InstallWindows(exe);
    if (OperatingSystem.IsLinux())
      return InstallLinux(exe);
    return Result.BadRequest("The Api service can be registered on Windows and Linux.");
  }

  /// <summary>
  /// Refreshes binPath / unit after an upgrade, or installs when missing.
  /// Shared mail data under ProgramData / /var/lib is never touched.
  /// </summary>
  public Result Upgrade(string? executable = null) {
    var exe = ResolveApiExecutable(executable);
    if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
      return Result.BadRequest("The Postclient Api program file was not found.");
    if (OperatingSystem.IsWindows())
      return UpgradeWindows(exe);
    if (OperatingSystem.IsLinux())
      return InstallLinux(exe);
    return Result.BadRequest("The Api service can be registered on Windows and Linux.");
  }

  public Result Remove() {
    if (OperatingSystem.IsWindows()) {
      Run("sc.exe", "stop " + WindowsServiceName, elevate: true);
      return Run("sc.exe", WindowsDeleteArguments(), elevate: true);
    }

    if (OperatingSystem.IsLinux())
      return RemoveLinux();
    return Result.BadRequest("The Api service can be registered on Windows and Linux.");
  }

  private static Result InstallWindows(string executable) {
    if (Run("sc.exe", WindowsQueryArguments(), elevate: false).IsSuccess)
      return UpgradeWindows(executable);
    var created = Run("sc.exe", WindowsCreateArguments(executable), elevate: true);
    if (!created.IsSuccess)
      return created;
    Run("sc.exe", "description " + WindowsServiceName + " \"Hosts Postclient Api HTTPS and syncs shared mailboxes.\"", elevate: true);
    return Run("sc.exe", "start " + WindowsServiceName, elevate: true);
  }

  private static Result UpgradeWindows(string executable) {
    Run("sc.exe", "stop " + WindowsServiceName, elevate: true);
    if (!Run("sc.exe", WindowsQueryArguments(), elevate: false).IsSuccess)
      return InstallWindows(executable);
    var configured = Run("sc.exe", WindowsConfigArguments(executable), elevate: true);
    if (!configured.IsSuccess)
      return configured;
    Run("sc.exe", "description " + WindowsServiceName + " \"Hosts Postclient Api HTTPS and syncs shared mailboxes.\"", elevate: true);
    return Run("sc.exe", "start " + WindowsServiceName, elevate: true);
  }

  private static Result InstallLinux(string executable) {
    var unit = Path.Combine(Path.GetTempPath(), UnitName);
    File.WriteAllText(unit, LinuxUnit(executable));
    var script = "id " + LinuxServiceUser + " >/dev/null 2>&1 || useradd --system --home-dir " + LinuxDataRoot + " --shell /usr/sbin/nologin " + LinuxServiceUser
      + " && install -d -o " + LinuxServiceUser + " -g " + LinuxServiceUser + " " + LinuxDataRoot
      + " && cp " + Quote(unit) + " " + LinuxUnitPath()
      + " && systemctl daemon-reload && systemctl enable --now " + UnitName;
    return Run("pkexec", "sh -c " + Quote(script), elevate: false);
  }

  private static Result RemoveLinux() =>
    Run("pkexec", "sh -c " + Quote(
      "systemctl disable --now " + UnitName
      + "; rm -f " + LinuxUnitPath()
      + "; systemctl daemon-reload"), elevate: false);

  private static string Quote(string value) =>
    "'" + value.Replace("'", "'\\''") + "'";

  private static Result Run(string file, string arguments, bool elevate) {
    try {
      if (elevate && OperatingSystem.IsWindows() && !IsWindowsAdmin()) {
        using var elevated = Process.Start(new ProcessStartInfo(file, arguments) {
          UseShellExecute = true,
          Verb = "runas",
          WindowStyle = ProcessWindowStyle.Hidden
        });
        if (elevated is null)
          return Result.BadRequest("Could not start " + file + ".");
        if (!elevated.WaitForExit(120000))
          return Result.BadRequest(file + " did not finish.");
        return elevated.ExitCode == 0
          ? Result.Ok()
          : Result.BadRequest("The service command failed. Approve the administrator prompt and try again.");
      }

      var start = new ProcessStartInfo(file, arguments) {
        UseShellExecute = false,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        CreateNoWindow = true
      };
      using var process = Process.Start(start);
      if (process is null)
        return Result.BadRequest("Could not start " + file + ".");
      var stdout = process.StandardOutput.ReadToEndAsync();
      var stderr = process.StandardError.ReadToEndAsync();
      if (!process.WaitForExit(20000)) {
        try {
          process.Kill(entireProcessTree: true);
        }
        catch {
        }

        return Result.BadRequest(file + " did not finish.");
      }

      Task.WaitAll(stdout, stderr);
      if (process.ExitCode == 0)
        return Result.Ok();
      var detail = string.IsNullOrWhiteSpace(stderr.Result) ? stdout.Result : stderr.Result;
      detail = detail.Trim();
      return Result.BadRequest(string.IsNullOrWhiteSpace(detail) ? file + " failed." : detail);
    }
    catch (Exception ex) {
      return Result.BadRequest(ex.Message);
    }
  }

  private static bool IsWindowsAdmin() {
    using var current = WindowsIdentity.GetCurrent();
    return new WindowsPrincipal(current).IsInRole(WindowsBuiltInRole.Administrator);
  }
}
