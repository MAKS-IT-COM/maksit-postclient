using MaksIT.Core.Abstractions.Webapi;


namespace MaksIT.PostClient.Contracts.Mail;


public class MailSendRequest : RequestModelBase {
  public required string From { get; init; }

  public IReadOnlyList<MailRecipient> To { get; init; } = [];

  public IReadOnlyList<MailRecipient> Cc { get; init; } = [];

  public IReadOnlyList<MailRecipient> Bcc { get; init; } = [];

  public required string Subject { get; init; }

  public required string BodyText { get; init; }

  public string InReplyTo { get; init; } = "";

  public string References { get; init; } = "";

  public IReadOnlyList<MailFileAttachment> Attachments { get; init; } = [];
}
