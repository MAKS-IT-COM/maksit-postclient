using LinqToDB;
using LinqToDB.Data;


namespace MaksIT.PostClient.Engine.Infrastructure;


public static class MailArchiveSchema {
  public static void Ensure(DataConnection db) {
    ArgumentNullException.ThrowIfNull(db);
    db.Execute("""
      CREATE TABLE IF NOT EXISTS messages (
        id INTEGER PRIMARY KEY AUTOINCREMENT,
        mailbox_id TEXT NOT NULL,
        folder TEXT NOT NULL,
        uid INTEGER NOT NULL,
        message_id TEXT NOT NULL DEFAULT '',
        subject TEXT NOT NULL DEFAULT '',
        from_addr TEXT NOT NULL DEFAULT '',
        date_utc TEXT NOT NULL DEFAULT '',
        envelope_kind TEXT NOT NULL DEFAULT '',
        envelope_badge TEXT NOT NULL DEFAULT '',
        envelope_tipo TEXT NOT NULL DEFAULT '',
        in_reply_to TEXT NOT NULL DEFAULT '',
        is_seen INTEGER NOT NULL DEFAULT 0,
        is_flagged INTEGER NOT NULL DEFAULT 0,
        has_attachments INTEGER NOT NULL DEFAULT 0,
        priority TEXT NOT NULL DEFAULT '',
        eml_path TEXT NOT NULL DEFAULT '',
        body_text TEXT NOT NULL DEFAULT '',
        attachment_text TEXT NOT NULL DEFAULT '',
        trashed_utc TEXT NOT NULL DEFAULT '',
        size INTEGER NOT NULL DEFAULT 0,
        UNIQUE(mailbox_id, folder, uid)
      );
      CREATE VIRTUAL TABLE IF NOT EXISTS messages_fts USING fts5(
        subject, from_addr, body_text, attachment_text, envelope_badge
      );
      CREATE TABLE IF NOT EXISTS message_labels (
        mailbox_id TEXT NOT NULL,
        folder TEXT NOT NULL,
        uid INTEGER NOT NULL,
        name TEXT NOT NULL,
        PRIMARY KEY (mailbox_id, folder, uid, name)
      );
      CREATE TABLE IF NOT EXISTS message_embeddings (
        message_id INTEGER PRIMARY KEY,
        model_id TEXT NOT NULL,
        dims INTEGER NOT NULL,
        vector BLOB NOT NULL
      );
      CREATE TABLE IF NOT EXISTS spam_examples (
        fingerprint TEXT NOT NULL,
        model_id TEXT NOT NULL,
        from_addr TEXT NOT NULL DEFAULT '',
        subject TEXT NOT NULL DEFAULT '',
        date_utc TEXT NOT NULL DEFAULT '',
        marked_utc TEXT NOT NULL DEFAULT '',
        vector BLOB,
        dims INTEGER NOT NULL DEFAULT 0,
        explicit INTEGER NOT NULL DEFAULT 0,
        PRIMARY KEY (fingerprint, model_id)
      );
      CREATE TABLE IF NOT EXISTS spam_dismissals (
        fingerprint TEXT PRIMARY KEY,
        dismissed_utc TEXT NOT NULL DEFAULT ''
      );
      CREATE TABLE IF NOT EXISTS pending_flags (
        mailbox_id TEXT NOT NULL,
        folder TEXT NOT NULL,
        uid INTEGER NOT NULL,
        is_seen INTEGER NOT NULL,
        is_flagged INTEGER NOT NULL,
        PRIMARY KEY (mailbox_id, folder, uid)
      );
      """);
    EnsureColumn(db, "messages", "trashed_utc", "TEXT NOT NULL DEFAULT ''");
    EnsureColumn(db, "messages", "size", "INTEGER NOT NULL DEFAULT 0");
    EnsureColumn(db, "messages", "spam_score", "REAL");
  }

  public static void EnsureSpamOnly(DataConnection db) {
    ArgumentNullException.ThrowIfNull(db);
    db.Execute("""
      CREATE TABLE IF NOT EXISTS spam_examples (
        fingerprint TEXT NOT NULL,
        model_id TEXT NOT NULL,
        from_addr TEXT NOT NULL DEFAULT '',
        subject TEXT NOT NULL DEFAULT '',
        date_utc TEXT NOT NULL DEFAULT '',
        marked_utc TEXT NOT NULL DEFAULT '',
        vector BLOB,
        dims INTEGER NOT NULL DEFAULT 0,
        explicit INTEGER NOT NULL DEFAULT 0,
        PRIMARY KEY (fingerprint, model_id)
      );
      CREATE TABLE IF NOT EXISTS spam_dismissals (
        fingerprint TEXT PRIMARY KEY,
        dismissed_utc TEXT NOT NULL DEFAULT ''
      );
      """);
  }

  private static void EnsureColumn(DataConnection db, string table, string column, string definition) {
    using var cmd = SqliteCommands.Create(db);
    cmd.CommandText = "PRAGMA table_info(" + table + ");";
    using var reader = cmd.ExecuteReader();
    while (reader.Read()) {
      if (reader.GetString(1).Equals(column, StringComparison.OrdinalIgnoreCase))
        return;
    }

    db.Execute("ALTER TABLE " + table + " ADD COLUMN " + column + " " + definition + ";");
  }
}
