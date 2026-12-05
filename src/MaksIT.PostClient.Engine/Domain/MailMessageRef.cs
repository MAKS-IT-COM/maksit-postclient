namespace MaksIT.PostClient.Engine.Domain;


public readonly record struct MailMessageRef(string MailboxId, string Folder, uint Uid);


public sealed class MailMessageBody {
  public required MailMessageRef Ref { get; init; }

  public string Subject { get; init; } = "";

  public string From { get; init; } = "";

  public string BodyText { get; init; } = "";

  public string EmlPath { get; init; } = "";
}
