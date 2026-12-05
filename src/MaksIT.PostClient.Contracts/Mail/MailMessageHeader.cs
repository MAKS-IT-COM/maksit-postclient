using MaksIT.PostClient.Shared.Envelope;
using MaksIT.PostClient.Shared.Mail;


namespace MaksIT.PostClient.Contracts.Mail;


public sealed class MailMessageHeader {
  public required uint Id { get; init; }

  public required string Folder { get; init; }

  public string Subject { get; init; } = "";

  public string From { get; init; } = "";

  public DateTimeOffset Date { get; init; }

  public bool IsSeen { get; set; }

  public bool IsFlagged { get; set; }

  public bool HasAttachments { get; set; }

  public string Priority { get; set; } = MailPriority.Normal;

  public string EnvelopeKind { get; init; } = Shared.Envelope.EnvelopeKind.Ordinary;

  public string EnvelopeBadge { get; init; } = "";

  public string EnvelopeTipo { get; init; } = "";

  public string MessageId { get; init; } = "";

  public string InReplyTo { get; init; } = "";

  public string DeliveryStatus { get; set; } = "";

  public string Labels { get; set; } = "";

  public long Size { get; init; }
}
