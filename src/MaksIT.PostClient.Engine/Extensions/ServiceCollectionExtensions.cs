using Microsoft.Extensions.DependencyInjection;
using MaksIT.IdentityHub.Client;
using MaksIT.PostClient.Engine.DomainServices;
using MaksIT.PostClient.Engine.Persistence;
using MaksIT.PostClient.Engine.Persistence.Services;
using MaksIT.PostClient.Engine.QueryServices;


namespace MaksIT.PostClient.Engine.Extensions;


public static class ServiceCollectionExtensions {
  /// <summary>
  /// Registers Identity Hub IdP, remote mail sessions, host operations, and semantic search.
  /// Host sets <see cref="SemanticIndexKind"/> before calling (ServerOnly). UI uses Client <c>AddPostClient</c>.
  /// </summary>
  public static IServiceCollection AddPostClientEngine(this IServiceCollection services) {
    ArgumentNullException.ThrowIfNull(services);
    services.AddIdentityHubIdpClient(IdentityHubAddress.Origin());
    if (!services.Any(d => d.ServiceType == typeof(ISecretStore)))
      services.AddSingleton<ISecretStore>(_ => new LayeredSecretStore(
        new FileSecretStore(),
        new SharedSecretStore()));
    services.AddSingleton<ISentReceiptStore, FileSentReceiptStore>();
    // Api host owns Hub refresh / mailbox-token renewal.
    services.AddSingleton<IMailAuthService>(sp => new MailAuthService(
      sp.GetRequiredService<ISecretStore>(),
      sp.GetRequiredService<IIdentityHubIdpClient>(),
      renewHubSessions: true));
    services.AddSingleton<IMailSessionFactory, RemoteMailSessionFactory>();
    services.AddSingleton<MailHostOperations>();
    services.AddSingleton<MailboxSnapshotCache>();
    if (!services.Any(d => d.ServiceType == typeof(MailArchiveCatalog))) {
      services.AddSingleton<MailArchiveCatalog>();
      services.AddSingleton<IMailArchivePersistenceService>(sp => sp.GetRequiredService<MailArchiveCatalog>());
      services.AddSingleton<IMailArchiveQueryService>(sp => sp.GetRequiredService<MailArchiveCatalog>());
      services.AddSingleton<IMailArchiveDomainService, MailArchiveDomainService>();
    }

    if (!services.Any(d => d.ServiceType == typeof(SemanticIndexKind)))
      services.AddSingleton(typeof(SemanticIndexKind), SemanticIndexKind.All);
    services.AddSingleton(sp => {
      var mailboxes = sp.GetService<Func<IReadOnlyList<MailboxAccount>>>();
      var kind = (SemanticIndexKind)sp.GetRequiredService(typeof(SemanticIndexKind));
      return new SemanticSearchService(
        sp.GetRequiredService<ConfigurationFileService>(),
        sp.GetRequiredService<MailArchiveCatalog>(),
        kind,
        mailboxes);
    });
    services.AddSingleton<ISemanticSearchService>(sp => sp.GetRequiredService<SemanticSearchService>());
    services.AddSingleton<MailSyncEngine>();
    return services;
  }
}
