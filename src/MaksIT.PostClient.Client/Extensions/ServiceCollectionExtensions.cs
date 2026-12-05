using Microsoft.Extensions.DependencyInjection;
using MaksIT.IdentityHub.Client;
using MaksIT.PostClient.Engine.Auth;
using MaksIT.PostClient.Engine.DomainServices;
using MaksIT.PostClient.Engine.Mail;
using MaksIT.PostClient.Engine.Persistence;
using MaksIT.PostClient.Engine.Persistence.Services;
using MaksIT.PostClient.Engine.QueryServices;
using MaksIT.PostClient.Engine.Search;


namespace MaksIT.PostClient.Client.Extensions;


public static class ServiceCollectionExtensions {
  /// <summary>
  /// Registers desktop local mail (store/PST), archive, worker, updates, and Hub auth.
  /// Does not register Api <see cref="MailHostOperations"/> / host-only sync.
  /// </summary>
  public static IServiceCollection AddPostClient(this IServiceCollection services) {
    ArgumentNullException.ThrowIfNull(services);
    services.AddIdentityHubIdpClient(IdentityHubAddress.Origin());
    if (!services.Any(d => d.ServiceType == typeof(ISecretStore)))
      services.AddSingleton<ISecretStore>(_ => new LayeredSecretStore(
        new FileSecretStore(),
        new SharedSecretStore()));
    services.AddSingleton<ISentReceiptStore, FileSentReceiptStore>();
    // Desktop: Identity Hub login/enrolment only. Hub refresh runs on the Api host.
    services.AddSingleton<IMailAuthService>(sp => new MailAuthService(
      sp.GetRequiredService<ISecretStore>(),
      sp.GetRequiredService<IIdentityHubIdpClient>(),
      renewHubSessions: false));
    services.AddSingleton<IMailSessionFactory, LocalMailSessionFactory>();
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
    services.AddSingleton(sp => MailWorkerClient.Create(
      sp.GetRequiredService<MailArchiveCatalog>(),
      sp.GetRequiredService<ConfigurationFileService>(),
      Environment.ProcessPath));
    return services;
  }
}
