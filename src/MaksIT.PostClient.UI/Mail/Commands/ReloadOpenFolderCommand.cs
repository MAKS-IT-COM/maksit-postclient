using MaksIT.PostClient.UI.Mail.OpenFolder;


namespace MaksIT.PostClient.UI.Mail.Commands;


public sealed class ReloadOpenFolderCommand(OpenFolderSession session) : IMailCommand {
  public MailCommandLane Lane => MailCommandLane.Navigation;

  public string Name => "ReloadOpenFolder";

  public Task ExecuteAsync(CancellationToken token) =>
    session.ReloadAsync();
}
