using LinqToDB;
using LinqToDB.Data;
using LinqToDB.DataProvider.SQLite;
using LinqToDB.Mapping;
using MaksIT.PostClient.Engine.Persistence.Dto;


namespace MaksIT.PostClient.Engine.Infrastructure;


public sealed class MailArchiveDataConnection : DataConnection {
  private static readonly MappingSchema Schema = CreateSchema();

  public MailArchiveDataConnection(string path)
    : base(CreateOptions(path)) {
    ArgumentException.ThrowIfNullOrWhiteSpace(path);
    this.Execute("PRAGMA journal_mode=WAL;");
    this.Execute("PRAGMA foreign_keys=ON;");
    this.Execute("PRAGMA busy_timeout=5000;");
    MailArchiveSchema.Ensure(this);
  }

  public ITable<MessageDto> Messages => this.GetTable<MessageDto>();

  public ITable<MessageLabelDto> MessageLabels => this.GetTable<MessageLabelDto>();

  public ITable<MessageEmbeddingDto> MessageEmbeddings => this.GetTable<MessageEmbeddingDto>();

  public ITable<SpamExampleDto> SpamExamples => this.GetTable<SpamExampleDto>();

  public ITable<SpamDismissalDto> SpamDismissals => this.GetTable<SpamDismissalDto>();

  public ITable<PendingFlagDto> PendingFlags => this.GetTable<PendingFlagDto>();

  private static DataOptions CreateOptions(string path) {
    var full = Path.GetFullPath(path);
    var dir = Path.GetDirectoryName(full);
    if (!string.IsNullOrEmpty(dir))
      Directory.CreateDirectory(dir);
    return new DataOptions()
      .UseSQLite("Data Source=" + full + ";Pooling=False", SQLiteProvider.Microsoft)
      .UseMappingSchema(Schema);
  }

  private static MappingSchema CreateSchema() {
    var builder = new FluentMappingBuilder(new MappingSchema());
    builder.Entity<MessageDto>()
      .HasTableName("messages")
      .HasPrimaryKey(x => x.Id)
      .Property(x => x.Id).IsIdentity()
      .Property(x => x.MailboxId).HasColumnName("mailbox_id")
      .Property(x => x.Folder).HasColumnName("folder")
      .Property(x => x.Uid).HasColumnName("uid")
      .Property(x => x.MessageId).HasColumnName("message_id")
      .Property(x => x.Subject).HasColumnName("subject")
      .Property(x => x.FromAddr).HasColumnName("from_addr")
      .Property(x => x.DateUtc).HasColumnName("date_utc")
      .Property(x => x.EnvelopeKind).HasColumnName("envelope_kind")
      .Property(x => x.EnvelopeBadge).HasColumnName("envelope_badge")
      .Property(x => x.EnvelopeTipo).HasColumnName("envelope_tipo")
      .Property(x => x.InReplyTo).HasColumnName("in_reply_to")
      .Property(x => x.IsSeen).HasColumnName("is_seen")
      .Property(x => x.IsFlagged).HasColumnName("is_flagged")
      .Property(x => x.HasAttachments).HasColumnName("has_attachments")
      .Property(x => x.Priority).HasColumnName("priority")
      .Property(x => x.EmlPath).HasColumnName("eml_path")
      .Property(x => x.BodyText).HasColumnName("body_text")
      .Property(x => x.AttachmentText).HasColumnName("attachment_text")
      .Property(x => x.TrashedUtc).HasColumnName("trashed_utc")
      .Property(x => x.Size).HasColumnName("size")
      .Property(x => x.SpamScore).HasColumnName("spam_score");
    builder.Entity<MessageLabelDto>()
      .HasTableName("message_labels")
      .Property(x => x.MailboxId).HasColumnName("mailbox_id").IsPrimaryKey(1)
      .Property(x => x.Folder).HasColumnName("folder").IsPrimaryKey(2)
      .Property(x => x.Uid).HasColumnName("uid").IsPrimaryKey(3)
      .Property(x => x.Name).HasColumnName("name").IsPrimaryKey(4);
    builder.Entity<MessageEmbeddingDto>()
      .HasTableName("message_embeddings")
      .HasPrimaryKey(x => x.MessageId)
      .Property(x => x.MessageId).HasColumnName("message_id")
      .Property(x => x.ModelId).HasColumnName("model_id")
      .Property(x => x.Dims).HasColumnName("dims")
      .Property(x => x.Vector).HasColumnName("vector");
    builder.Entity<SpamExampleDto>()
      .HasTableName("spam_examples")
      .Property(x => x.Fingerprint).HasColumnName("fingerprint").IsPrimaryKey(1)
      .Property(x => x.ModelId).HasColumnName("model_id").IsPrimaryKey(2)
      .Property(x => x.FromAddr).HasColumnName("from_addr")
      .Property(x => x.Subject).HasColumnName("subject")
      .Property(x => x.DateUtc).HasColumnName("date_utc")
      .Property(x => x.MarkedUtc).HasColumnName("marked_utc")
      .Property(x => x.Vector).HasColumnName("vector")
      .Property(x => x.Dims).HasColumnName("dims")
      .Property(x => x.Explicit).HasColumnName("explicit");
    builder.Entity<SpamDismissalDto>()
      .HasTableName("spam_dismissals")
      .HasPrimaryKey(x => x.Fingerprint)
      .Property(x => x.Fingerprint).HasColumnName("fingerprint")
      .Property(x => x.DismissedUtc).HasColumnName("dismissed_utc");
    builder.Entity<PendingFlagDto>()
      .HasTableName("pending_flags")
      .Property(x => x.MailboxId).HasColumnName("mailbox_id").IsPrimaryKey(1)
      .Property(x => x.Folder).HasColumnName("folder").IsPrimaryKey(2)
      .Property(x => x.Uid).HasColumnName("uid").IsPrimaryKey(3)
      .Property(x => x.IsSeen).HasColumnName("is_seen")
      .Property(x => x.IsFlagged).HasColumnName("is_flagged");
    builder.Build();
    return builder.MappingSchema;
  }
}
