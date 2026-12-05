using MaksIT.PostClient.Engine.Mail;


namespace MaksIT.PostClient.Client.Mail;


/// <summary>
/// Desktop sessions for local store and PST only.
/// Server IMAP/SMTP/POP3 opens through <see cref="ServerMailSession"/> on the Api host.
/// </summary>
public sealed class LocalMailSessionFactory : IMailSessionFactory {
  private readonly IMailAuthService _auth;

  public LocalMailSessionFactory(IMailAuthService auth) {
    _auth = auth;
  }

  public IMailSession Create(MailboxAccount account) {
    ArgumentNullException.ThrowIfNull(account);
    _ = _auth;
    if (MailProtocol.IsStore(account.IncomingProtocol) || MailProvider.IsStore(account.Provider))
      return new LocalStoreSession();
    if (MailProtocol.IsPst(account.IncomingProtocol) || MailProvider.IsPst(account.Provider))
      return new PstMailSession();

    throw new InvalidOperationException(
      "Server mailboxes open through the Postclient Api (ServerMailSession). Keep the Api running.");
  }
}
