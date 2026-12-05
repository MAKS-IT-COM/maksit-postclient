using Microsoft.Extensions.Hosting;
using MaksIT.PostClient.Engine.Mail;
using MaksIT.PostClient.Engine.Persistence;
using MaksIT.PostClient.Engine.Upgrades;
using MaksIT.PostClient.Shared.App;
using MaksIT.PostClient.Shared.Archive;
using MaksIT.PostClient.Shared.Config;


namespace MaksIT.PostClient.HostedServices;


public sealed class MailSyncBackgroundService : BackgroundService {
  private readonly ConfigurationFileService _files;
  private readonly MailArchiveCatalog _archive;
  private readonly MailSyncEngine _engine;

  public MailSyncBackgroundService(
    ConfigurationFileService files,
    MailArchiveCatalog archive,
    MailSyncEngine engine) {
    _files = files;
    _archive = archive;
    _engine = engine;
  }

  protected override async Task ExecuteAsync(CancellationToken stoppingToken) {
    AppPaths.EnsureDirectories();
    Directory.CreateDirectory(SharedMailPaths.Root());
    _files.Current.EnsureDefaults();
    PstStoreUpgrade.Apply(_files, _archive);
    LegacyArchiveUpgrade.Apply(_files.Current.Mailboxes);
    _archive.OpenAll(_files.Current.Mailboxes);
    await _engine.RunAsync(stoppingToken).ConfigureAwait(false);
  }
}
