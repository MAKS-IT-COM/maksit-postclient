using MaksIT.PostClient.Engine.Query;


namespace MaksIT.PostClient.Engine.Persistence.Services;


public interface IMailArchivePersistenceService : IDisposable {
  event Action<string, int>? Progress;

  void Open(string mailboxId, string databasePath);

  void Close(string mailboxId);

  void OpenAll(IReadOnlyList<MailboxAccount> mailboxes);

  bool IsOpen(string mailboxId);

  void UpsertHeaders(string mailboxId, IEnumerable<MailArchiveHeader> headers, bool updateFlags = false);

  void SetKeywordIndexEnabled(string mailboxId, bool enabled);

  void UpdateFlags(
    string mailboxId,
    string folder,
    IEnumerable<(uint Uid, bool IsSeen, bool IsFlagged)> flags,
    bool respectPending = true);

  void SetLocalFlags(
    string mailboxId,
    string folder,
    IEnumerable<(uint Uid, bool IsSeen, bool IsFlagged)> flags,
    bool pending = true);

  void ClearPendingFlags(string mailboxId, string folder, IEnumerable<uint> uids);

  void UpsertBody(
    string mailboxId,
    MailArchiveHeader header,
    string emlPath,
    string bodyText,
    string attachmentText);

  void UpsertEmbedding(string mailboxId, long messageId, string modelId, float[] vector);

  void MarkSpam(string mailboxId, string folder, uint uid, string modelId);

  void DismissMessage(string mailboxId, string folder, uint uid);

  void DismissSpam(string mailboxId, string fingerprint);

  void ApplySpamEmbedding(
    string mailboxId,
    long messageId,
    string modelId,
    float[] vector,
    bool filterEnabled);

  void DropForeignEmbeddings(string modelId, IReadOnlyCollection<string>? mailboxIds = null);

  int ClearEmbeddings(IReadOnlyCollection<string>? mailboxIds = null);

  int RebuildKeywordIndex(string mailboxId);

  int RebuildKeywordIndex(IReadOnlyCollection<string>? mailboxIds = null);

  ArchiveIndexStats SanitizeIndices(string modelId, IReadOnlyCollection<string>? mailboxIds = null);

  void SetSeen(string mailboxId, string folder, bool seen);

  IReadOnlyList<string> RemoveFolder(string mailboxId, string folder);

  int RewriteFolderPrefix(string mailboxId, string from, string to);

  IReadOnlyList<string> RemoveUids(string mailboxId, string folder, IReadOnlyCollection<uint>? uids);

  int RelocateUids(
    string mailboxId,
    string fromFolder,
    string toFolder,
    IReadOnlyDictionary<uint, uint> uidMap);

  void AddLabel(string mailboxId, string folder, uint uid, string name);

  void Checkpoint();

  uint CopyIndexed(
    string sourceMailboxId,
    string sourceFolder,
    uint uid,
    string destMailboxId,
    string destFolder,
    string destEmlPath,
    uint destUid = 0);

  int CopyDirectory(string source, string dest);

  void Release();
}
