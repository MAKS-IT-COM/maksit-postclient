namespace MaksIT.PostClient.Engine.Query;


public readonly record struct MailArchiveUid(string MailboxId, string Folder, uint Uid, long Size = 0);


public readonly record struct EmbeddingWorkItem(
  string MailboxId,
  long MessageId,
  string Subject,
  string From,
  string Body,
  string Attachments);


public readonly record struct ArchiveIndexStats(
  int Messages,
  int KeywordRows,
  int MeaningRows,
  int MeaningPending,
  int Orphans);


public sealed class MailArchiveHeader {
  public string MailboxId { get; set; } = "";

  public uint Uid { get; init; }

  public string Folder { get; init; } = "";

  public string Subject { get; init; } = "";

  public string From { get; init; } = "";

  public DateTimeOffset Date { get; init; }

  public bool IsSeen { get; init; }

  public bool IsFlagged { get; init; }

  public bool HasAttachments { get; init; }

  public string Priority { get; init; } = "";

  public string EnvelopeKind { get; init; } = "";

  public string EnvelopeBadge { get; init; } = "";

  public string EnvelopeTipo { get; init; } = "";

  public string MessageId { get; init; } = "";

  public string InReplyTo { get; init; } = "";

  public string EmlPath { get; init; } = "";

  public string Labels { get; init; } = "";

  public long Size { get; init; }
}
