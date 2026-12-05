using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MaksIT.PostClient.Engine.Extensions;
using MaksIT.PostClient.Engine.Mail;
using MaksIT.PostClient.Engine.Search;
using MaksIT.PostClient.HostedServices;
using MaksIT.PostClient.Services;
using MaksIT.PostClient.Shared.App;
using MaksIT.PostClient.Shared.Auth;
using MaksIT.PostClient.Shared.Config;
using MaksIT.PostClient.Shared.Migration;
using MaksIT.PostClient.Shared.Tls;


if (TryHandleServiceCommand(args, out var serviceExit))
  return serviceExit;

AppPaths.EnsureDirectories();
Directory.CreateDirectory(SharedMailPaths.Root());

var cert = InstallCertificate.Ensure(out var connection);
var builder = WebApplication.CreateBuilder(args);
if (OperatingSystem.IsWindows())
  builder.Services.AddWindowsService(options => options.ServiceName = MailSyncRegistrar.WindowsServiceName);
else if (OperatingSystem.IsLinux())
  builder.Services.AddSystemd();

builder.WebHost.ConfigureKestrel(options => {
  options.ListenLocalhost(connection.Port, listen => listen.UseHttps(cert));
});

static void ConfigureJsonSerializerOptions(JsonSerializerOptions options) {
  options.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
  options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
}

builder.Services.AddControllers()
  .AddJsonOptions(options => ConfigureJsonSerializerOptions(options.JsonSerializerOptions));
builder.Services.AddOptions<JsonOptions>().Configure(o =>
  ConfigureJsonSerializerOptions(o.JsonSerializerOptions));

builder.Services.AddSingleton(_ => new ConfigurationFileService(SharedMailPaths.ConfigurationFile()));
// Api keyword/RAG indexing covers server mailboxes only.
builder.Services.AddSingleton(typeof(SemanticIndexKind), SemanticIndexKind.ServerOnly);
builder.Services.AddPostClientEngine();
builder.Services.AddSingleton<ISecretStore>(_ => new SharedSecretStore());
builder.Services.AddSingleton(connection);
builder.Services.AddHostedService<MailSyncBackgroundService>();

builder.Services.AddScoped<IHealthAppService, HealthAppService>();
builder.Services.AddScoped<IPairingAppService, PairingAppService>();
builder.Services.AddScoped<IMailboxAppService, MailboxAppService>();
builder.Services.AddScoped<IMailMessageAppService, MailMessageAppService>();
builder.Services.AddScoped<IMailFolderAppService, MailFolderAppService>();
builder.Services.AddScoped<ISyncAppService, SyncAppService>();
builder.Services.AddScoped<IAuthAppService, AuthAppService>();
builder.Services.AddScoped<IRulesAppService, RulesAppService>();

var app = builder.Build();

using (var scope = app.Services.CreateScope()) {
  var machine = scope.ServiceProvider.GetRequiredService<ConfigurationFileService>();
  var secrets = scope.ServiceProvider.GetRequiredService<ISecretStore>();
  var desktop = new AppConfigurationService(
    new ConfigurationFileService(),
    machine);
  MachineStoreMigration.Apply(desktop, new LayeredSecretStore(new FileSecretStore(), secrets));
}

MaksIT.PostClient.ApiPairingAuth.Use(app);
app.MapControllers();
app.Run();
return 0;

static bool TryHandleServiceCommand(string[] args, out int exitCode) {
  exitCode = 0;
  if (args.Length == 0)
    return false;
  var switchArg = args[0];
  if (string.Equals(switchArg, InstallCertificate.ProvisionConnectionSwitch, StringComparison.OrdinalIgnoreCase)) {
    if (!InstallCertificate.TryParsePortArgument(args, out var preferred, out var portError)) {
      Console.Error.WriteLine(portError);
      exitCode = 1;
      return true;
    }

    try {
      Directory.CreateDirectory(SharedMailPaths.Root());
      var result = InstallCertificate.ProvisionConnection(
        preferred,
        createKeyIfMissing: true,
        requirePreferredPort: preferred is not null);
      Console.WriteLine("BaseUrl=" + result.Connection.BaseUrl.TrimEnd('/'));
      Console.WriteLine("Port=" + result.Connection.Port);
      Console.WriteLine("Thumbprint=" + result.Connection.Thumbprint);
      Console.WriteLine("ApiKey=" + result.ApiKey);
      Console.WriteLine("PairingFile=" + SharedMailPaths.PairingFile());
      if (result.CreatedApiKey)
        Console.WriteLine("ApiKeyCreated=true");
      exitCode = 0;
    }
    catch (Exception ex) {
      Console.Error.WriteLine(ex.Message);
      exitCode = 1;
    }

    return true;
  }

  var registrar = new MailSyncRegistrar();
  var self = Environment.ProcessPath;
  if (string.Equals(switchArg, MailSyncRegistrar.InstallServiceSwitch, StringComparison.OrdinalIgnoreCase)) {
    var result = registrar.Install(self);
    if (!result.IsSuccess) {
      Console.Error.WriteLine(string.Join(" ", result.Messages));
      exitCode = 1;
    }

    return true;
  }

  if (string.Equals(switchArg, MailSyncRegistrar.UpgradeServiceSwitch, StringComparison.OrdinalIgnoreCase)) {
    var result = registrar.Upgrade(self);
    if (!result.IsSuccess) {
      Console.Error.WriteLine(string.Join(" ", result.Messages));
      exitCode = 1;
    }

    return true;
  }

  if (string.Equals(switchArg, MailSyncRegistrar.UninstallServiceSwitch, StringComparison.OrdinalIgnoreCase)) {
    var result = registrar.Remove();
    if (!result.IsSuccess) {
      Console.Error.WriteLine(string.Join(" ", result.Messages));
      exitCode = 1;
    }

    return true;
  }

  return false;
}
