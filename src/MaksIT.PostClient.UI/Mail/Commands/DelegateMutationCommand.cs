namespace MaksIT.PostClient.UI.Mail.Commands;


public sealed class DelegateMutationCommand(string name, Func<CancellationToken, Task> work) : IMailCommand {
  public MailCommandLane Lane => MailCommandLane.Mutation;

  public string Name => name;

  public Task ExecuteAsync(CancellationToken token) =>
    work(token);
}
