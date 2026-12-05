using MaksIT.PostClient.Engine.Query;
using MaksIT.Results;


namespace MaksIT.PostClient.Engine.DomainServices;


public interface IMailArchiveDomainService {
  Result OpenMailbox(string mailboxId, string databasePath);

  Result OpenAll(IReadOnlyList<MailboxAccount> mailboxes);

  Result CloseMailbox(string mailboxId);

  Result ApplyHeaders(string mailboxId, IEnumerable<MailArchiveHeader> headers, bool updateFlags = false);

  Result ApplyBody(
    string mailboxId,
    MailArchiveHeader header,
    string emlPath,
    string bodyText,
    string attachmentText);

  Result ApplyFlags(
    string mailboxId,
    string folder,
    IEnumerable<(uint Uid, bool IsSeen, bool IsFlagged)> flags,
    bool respectPending = true);

  Result SetLocalFlags(
    string mailboxId,
    string folder,
    IEnumerable<(uint Uid, bool IsSeen, bool IsFlagged)> flags,
    bool pending = true);

  Result RemoveUids(string mailboxId, string folder, IReadOnlyCollection<uint>? uids, out IReadOnlyList<string> emlPaths);

  Result RemoveFolder(string mailboxId, string folder, out IReadOnlyList<string> emlPaths);

  Result MarkSpam(string mailboxId, string folder, uint uid, string modelId);

  Result DismissSpamMessage(string mailboxId, string folder, uint uid);

  Result Release();
}
