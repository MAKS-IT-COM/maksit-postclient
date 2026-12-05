namespace MaksIT.PostClient.UI.Mail.Commands;


public enum MailCommandLane {
  Navigation,
  Mutation
}


public interface IMailCommand {
  MailCommandLane Lane { get; }

  string Name { get; }

  Task ExecuteAsync(CancellationToken token);
}
