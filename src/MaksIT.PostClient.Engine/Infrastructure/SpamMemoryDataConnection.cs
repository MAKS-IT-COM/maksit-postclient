using LinqToDB;
using LinqToDB.Data;
using LinqToDB.DataProvider.SQLite;
using LinqToDB.Mapping;
using MaksIT.PostClient.Engine.Persistence.Dto;


namespace MaksIT.PostClient.Engine.Infrastructure;


public sealed class SpamMemoryDataConnection : DataConnection {
  private static readonly MappingSchema Schema = CreateSchema();

  public SpamMemoryDataConnection(string path)
    : base(CreateOptions(path)) {
    ArgumentException.ThrowIfNullOrWhiteSpace(path);
    this.Execute("PRAGMA journal_mode=WAL;");
    this.Execute("PRAGMA busy_timeout=5000;");
    MailArchiveSchema.EnsureSpamOnly(this);
  }

  public ITable<SpamExampleDto> SpamExamples => this.GetTable<SpamExampleDto>();

  public ITable<SpamDismissalDto> SpamDismissals => this.GetTable<SpamDismissalDto>();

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
    builder.Build();
    return builder.MappingSchema;
  }
}
