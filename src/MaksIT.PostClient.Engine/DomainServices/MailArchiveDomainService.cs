using MaksIT.PostClient.Engine.Persistence.Services;
using MaksIT.PostClient.Engine.Query;
using MaksIT.Results;


namespace MaksIT.PostClient.Engine.DomainServices;


public sealed class MailArchiveDomainService(IMailArchivePersistenceService persistence) : IMailArchiveDomainService {
  public Result OpenMailbox(string mailboxId, string databasePath) {
    try {
      persistence.Open(mailboxId, databasePath);
      return Result.Ok();
    }
    catch (Exception ex) {
      return Result.InternalServerError(ex.Message);
    }
  }

  public Result OpenAll(IReadOnlyList<MailboxAccount> mailboxes) {
    try {
      persistence.OpenAll(mailboxes);
      return Result.Ok();
    }
    catch (Exception ex) {
      return Result.InternalServerError(ex.Message);
    }
  }

  public Result CloseMailbox(string mailboxId) {
    try {
      persistence.Close(mailboxId);
      return Result.Ok();
    }
    catch (Exception ex) {
      return Result.InternalServerError(ex.Message);
    }
  }

  public Result ApplyHeaders(
    string mailboxId,
    IEnumerable<MailArchiveHeader> headers,
    bool updateFlags = false) {
    try {
      persistence.UpsertHeaders(mailboxId, headers, updateFlags);
      return Result.Ok();
    }
    catch (Exception ex) {
      return Result.InternalServerError(ex.Message);
    }
  }

  public Result ApplyBody(
    string mailboxId,
    MailArchiveHeader header,
    string emlPath,
    string bodyText,
    string attachmentText) {
    try {
      persistence.UpsertBody(mailboxId, header, emlPath, bodyText, attachmentText);
      return Result.Ok();
    }
    catch (Exception ex) {
      return Result.InternalServerError(ex.Message);
    }
  }

  public Result ApplyFlags(
    string mailboxId,
    string folder,
    IEnumerable<(uint Uid, bool IsSeen, bool IsFlagged)> flags,
    bool respectPending = true) {
    try {
      persistence.UpdateFlags(mailboxId, folder, flags, respectPending);
      return Result.Ok();
    }
    catch (Exception ex) {
      return Result.InternalServerError(ex.Message);
    }
  }

  public Result SetLocalFlags(
    string mailboxId,
    string folder,
    IEnumerable<(uint Uid, bool IsSeen, bool IsFlagged)> flags,
    bool pending = true) {
    try {
      persistence.SetLocalFlags(mailboxId, folder, flags, pending);
      return Result.Ok();
    }
    catch (Exception ex) {
      return Result.InternalServerError(ex.Message);
    }
  }

  public Result RemoveUids(
    string mailboxId,
    string folder,
    IReadOnlyCollection<uint>? uids,
    out IReadOnlyList<string> emlPaths) {
    try {
      emlPaths = persistence.RemoveUids(mailboxId, folder, uids);
      return Result.Ok();
    }
    catch (Exception ex) {
      emlPaths = [];
      return Result.InternalServerError(ex.Message);
    }
  }

  public Result RemoveFolder(string mailboxId, string folder, out IReadOnlyList<string> emlPaths) {
    try {
      emlPaths = persistence.RemoveFolder(mailboxId, folder);
      return Result.Ok();
    }
    catch (Exception ex) {
      emlPaths = [];
      return Result.InternalServerError(ex.Message);
    }
  }

  public Result MarkSpam(string mailboxId, string folder, uint uid, string modelId) {
    try {
      persistence.MarkSpam(mailboxId, folder, uid, modelId);
      return Result.Ok();
    }
    catch (Exception ex) {
      return Result.InternalServerError(ex.Message);
    }
  }

  public Result DismissSpamMessage(string mailboxId, string folder, uint uid) {
    try {
      persistence.DismissMessage(mailboxId, folder, uid);
      return Result.Ok();
    }
    catch (Exception ex) {
      return Result.InternalServerError(ex.Message);
    }
  }

  public Result Release() {
    try {
      persistence.Release();
      return Result.Ok();
    }
    catch (Exception ex) {
      return Result.InternalServerError(ex.Message);
    }
  }
}
