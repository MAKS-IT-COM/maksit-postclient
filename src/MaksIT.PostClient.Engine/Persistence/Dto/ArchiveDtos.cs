namespace MaksIT.PostClient.Engine.Persistence.Dto;


public sealed class MessageDto {
  public long Id { get; set; }

  public string MailboxId { get; set; } = "";

  public string Folder { get; set; } = "";

  public long Uid { get; set; }

  public string MessageId { get; set; } = "";

  public string Subject { get; set; } = "";

  public string FromAddr { get; set; } = "";

  public string DateUtc { get; set; } = "";

  public string EnvelopeKind { get; set; } = "";

  public string EnvelopeBadge { get; set; } = "";

  public string EnvelopeTipo { get; set; } = "";

  public string InReplyTo { get; set; } = "";

  public long IsSeen { get; set; }

  public long IsFlagged { get; set; }

  public long HasAttachments { get; set; }

  public string Priority { get; set; } = "";

  public string EmlPath { get; set; } = "";

  public string BodyText { get; set; } = "";

  public string AttachmentText { get; set; } = "";

  public string TrashedUtc { get; set; } = "";

  public long Size { get; set; }

  public double? SpamScore { get; set; }
}


public sealed class MessageLabelDto {
  public string MailboxId { get; set; } = "";

  public string Folder { get; set; } = "";

  public long Uid { get; set; }

  public string Name { get; set; } = "";
}


public sealed class MessageEmbeddingDto {
  public long MessageId { get; set; }

  public string ModelId { get; set; } = "";

  public long Dims { get; set; }

  public byte[] Vector { get; set; } = [];
}


public sealed class SpamExampleDto {
  public string Fingerprint { get; set; } = "";

  public string ModelId { get; set; } = "";

  public string FromAddr { get; set; } = "";

  public string Subject { get; set; } = "";

  public string DateUtc { get; set; } = "";

  public string MarkedUtc { get; set; } = "";

  public byte[]? Vector { get; set; }

  public long Dims { get; set; }

  public long Explicit { get; set; }
}


public sealed class SpamDismissalDto {
  public string Fingerprint { get; set; } = "";

  public string DismissedUtc { get; set; } = "";
}


public sealed class PendingFlagDto {
  public string MailboxId { get; set; } = "";

  public string Folder { get; set; } = "";

  public long Uid { get; set; }

  public long IsSeen { get; set; }

  public long IsFlagged { get; set; }
}
