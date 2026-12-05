using MaksIT.PostClient.Contracts.Common;
using MaksIT.PostClient.Contracts.Mail;
using MaksIT.PostClient.Engine.Mail;
using MaksIT.PostClient.Shared.Mail;
using MaksIT.Results;


namespace MaksIT.PostClient.Services;


public interface IMailFolderAppService {
  Task<Result<IReadOnlyList<MailFolderInfo>>> ListAsync(
    string mailboxId,
    CancellationToken cancellationToken = default);

  Task<Result<OkResponse>> CreateAsync(
    string mailboxId,
    FolderCreateRequest body,
    CancellationToken cancellationToken = default);

  Task<Result<OkResponse>> RenameAsync(
    string mailboxId,
    FolderRenameRequest body,
    CancellationToken cancellationToken = default);

  Task<Result> DeleteAsync(
    string mailboxId,
    string? folder,
    CancellationToken cancellationToken = default);

  Task<Result<OkResponse>> EmptyAsync(
    string mailboxId,
    FolderEmptyRequest body,
    CancellationToken cancellationToken = default);
}


public sealed class MailFolderAppService(
  MailHostOperations host,
  MailSyncEngine engine,
  MailboxSnapshotCache snapshots
) : IMailFolderAppService {
  public Task<Result<IReadOnlyList<MailFolderInfo>>> ListAsync(
    string mailboxId,
    CancellationToken cancellationToken = default) =>
    host.ListFoldersAsync(mailboxId, cancellationToken);

  public async Task<Result<OkResponse>> CreateAsync(
    string mailboxId,
    FolderCreateRequest body,
    CancellationToken cancellationToken = default) {
    if (body is null || string.IsNullOrWhiteSpace(body.Name))
      return Result<OkResponse>.BadRequest(null, "Name is required.");
    var created = await host.CreateFolderAsync(mailboxId, body.Name, body.ParentFolder, cancellationToken)
      .ConfigureAwait(false);
    if (!created.IsSuccess)
      return created.ToResultOfType<OkResponse>(null);
    await RefreshSnapshotAsync(mailboxId, cancellationToken).ConfigureAwait(false);
    engine.RequestPass();
    return Result<OkResponse>.Ok(new OkResponse());
  }

  public async Task<Result<OkResponse>> RenameAsync(
    string mailboxId,
    FolderRenameRequest body,
    CancellationToken cancellationToken = default) {
    if (body is null || string.IsNullOrWhiteSpace(body.Folder) || string.IsNullOrWhiteSpace(body.Name))
      return Result<OkResponse>.BadRequest(null, "Folder and Name are required.");
    var renamed = await host.RenameFolderAsync(
      mailboxId, body.Folder, body.ParentFolder, body.Name, cancellationToken).ConfigureAwait(false);
    if (!renamed.IsSuccess)
      return renamed.ToResultOfType<OkResponse>(null);
    await RefreshSnapshotAsync(mailboxId, cancellationToken).ConfigureAwait(false);
    engine.RequestPass();
    return Result<OkResponse>.Ok(new OkResponse());
  }

  public async Task<Result> DeleteAsync(
    string mailboxId,
    string? folder,
    CancellationToken cancellationToken = default) {
    if (string.IsNullOrWhiteSpace(folder))
      return Result.BadRequest("Folder is required.");
    var deleted = await host.DeleteFolderAsync(mailboxId, folder, cancellationToken).ConfigureAwait(false);
    if (!deleted.IsSuccess)
      return deleted;
    await RefreshSnapshotAsync(mailboxId, cancellationToken).ConfigureAwait(false);
    engine.RequestPass();
    return Result.NoContent();
  }

  private async Task RefreshSnapshotAsync(string mailboxId, CancellationToken cancellationToken) {
    var listed = await host.ListFoldersAsync(mailboxId, cancellationToken).ConfigureAwait(false);
    if (!listed.IsSuccess || listed.Value is null)
      return;
    MailboxQuota? quota = null;
    if (snapshots.Snapshot().TryGetValue(mailboxId, out var previous))
      quota = previous.Quota;
    snapshots.Set(mailboxId, listed.Value, quota);
  }

  public async Task<Result<OkResponse>> EmptyAsync(
    string mailboxId,
    FolderEmptyRequest body,
    CancellationToken cancellationToken = default) {
    if (body is null || string.IsNullOrWhiteSpace(body.Folder))
      return Result<OkResponse>.BadRequest(null, "Folder is required.");
    var emptied = await host.EmptyFolderAsync(mailboxId, body.Folder, body.TrashFolder, cancellationToken)
      .ConfigureAwait(false);
    return emptied.IsSuccess
      ? Result<OkResponse>.Ok(new OkResponse())
      : emptied.ToResultOfType<OkResponse>(null);
  }
}
