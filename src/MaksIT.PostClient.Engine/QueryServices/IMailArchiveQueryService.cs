using MaksIT.PostClient.Engine.Query;


namespace MaksIT.PostClient.Engine.QueryServices;


public interface IMailArchiveQueryService {
  int MessageCount(string mailboxId);

  int TotalMessageCount();

  IReadOnlyList<(string Folder, uint Uid, bool IsSeen, bool IsFlagged)> ListAllPendingFlags(string mailboxId);

  IReadOnlyList<EmbeddingWorkItem> PendingEmbeddings(
    string modelId,
    int limit,
    IReadOnlyCollection<string>? mailboxIds = null);

  int EmbeddingCount(string modelId, IReadOnlyCollection<string>? mailboxIds = null);

  int EmbeddingPendingCount(string modelId, IReadOnlyCollection<string>? mailboxIds = null);

  SpamExampleInfo? LocateSpam(string mailboxId, string fingerprint);

  IReadOnlyList<(string MailboxId, SpamExampleInfo Example)> ListSpam(string modelId);

  IReadOnlyDictionary<uint, SpamFlag> SpamFlags(string mailboxId, string folder, string modelId);

  int SpamExampleCount(string modelId);

  ArchiveIndexStats IndexStats(string modelId, IReadOnlyCollection<string>? mailboxIds = null);

  IReadOnlyList<string> ListFolders(string mailboxId);

  IReadOnlyList<MailArchiveHeader> ListFolder(string mailboxId, string folder);

  (int Total, int Unread) FolderCounts(string mailboxId, string folder);

  IReadOnlySet<uint> Uids(string mailboxId, string folder);

  IReadOnlyList<uint> MissingBodies(string mailboxId, string folder);

  IReadOnlyList<MailArchiveUid> MissingBodies(string mailboxId);

  IReadOnlyList<MailArchiveUid> MissingBodies(IReadOnlyCollection<string>? mailboxIds = null, int limit = 0);

  int MissingBodyCount(IReadOnlyCollection<string>? mailboxIds = null);

  string? EmlPath(string mailboxId, string folder, uint uid);

  IReadOnlyList<MailArchiveHeader> Search(string mailboxId, string folder, string query);

  IReadOnlyList<MailArchiveHeader> Search(
    string mailboxId,
    string folder,
    string query,
    float[]? queryVector);

  IReadOnlyList<MailArchiveHeader> SearchAll(string query, float[]? queryVector);

  uint NextUid(string mailboxId, string folder);

  IReadOnlyList<string> LabelNames(string mailboxId);

  string MessageBody(string mailboxId, string folder, uint uid);

  bool HasMessageId(string mailboxId, string messageId);

  IReadOnlyList<uint> UidsOlderThan(
    string mailboxId,
    string folder,
    DateTimeOffset cutoff,
    bool useReceivedDate = false);
}
