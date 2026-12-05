using MaksIT.PostClient.UI.Mail.OpenFolder;


namespace MaksIT.PostClient.UI.Mail.Commands;


public sealed class OpenFolderCommand(OpenFolderSession session, string mailboxId, string folder)
  : IMailCommand {
  public MailCommandLane Lane => MailCommandLane.Navigation;

  public string Name => "OpenFolder";

  public Task ExecuteAsync(CancellationToken token) =>
    session.OpenAsync(mailboxId, folder);
}
