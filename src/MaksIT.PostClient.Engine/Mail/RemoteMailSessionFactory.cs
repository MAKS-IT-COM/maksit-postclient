namespace MaksIT.PostClient.Engine.Mail;


/// <summary>
/// Creates IMAP/POP3 sessions for the Api host. Local store/PST sessions stay on the Client.
/// </summary>
public sealed class RemoteMailSessionFactory : IMailSessionFactory {
  private readonly IMailAuthService _auth;

  public RemoteMailSessionFactory(IMailAuthService auth) {
    _auth = auth;
  }

  public IMailSession Create(MailboxAccount account) {
    ArgumentNullException.ThrowIfNull(account);
    if (MailProtocol.IsPop3(account.IncomingProtocol))
      return new Pop3MailSession(_auth);
    return new ImapMailSession(_auth);
  }
}
