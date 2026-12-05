using MaksIT.PostClient.Client.Api;
using MaksIT.PostClient.Engine.Mime;
using MaksIT.PostClient.Shared.Archive;
using MaksIT.PostClient.Shared.Mail;
using MaksIT.Results;


namespace MaksIT.PostClient.Client.Mail;


/// <summary>
/// Desktop session for remote mailboxes: reads the shared archive and sends mutations to the Api.
/// Never opens IMAP/SMTP/POP3 on the client.
/// </summary>
public sealed class ServerMailSession : IMailSession {
  private readonly MailboxAccount _account;
  private readonly MailArchiveCatalog _archive;
  private readonly PostClientApiClient _api;
  private bool _connected;

  public ServerMailSession(MailboxAccount account, MailArchiveCatalog archive, PostClientApiClient api) {
    _account = account ?? throw new ArgumentNullException(nameof(account));
    _archive = archive ?? throw new ArgumentNullException(nameof(archive));
    _api = api ?? throw new ArgumentNullException(nameof(api));
  }

  public bool IsConnected => _connected;

  public bool SupportsFolders => true;

  public async Task<Result> ConnectAsync(
    MailboxAccount account,
    string password,
    CancellationToken cancellationToken = default) {
    _ = password;
    ArgumentNullException.ThrowIfNull(account);
    if (!string.Equals(account.Id, _account.Id, StringComparison.OrdinalIgnoreCase))
      return Result.BadRequest("Mailbox mismatch.");
    if (account.IsLocalStore)
      return Result.BadRequest("Local stores use a local session.");
    var ping = await _api.PingAsync(cancellationToken).ConfigureAwait(false);
    if (!ping.IsSuccess)
      return Result.UnprocessableEntity(
        "Postclient Api is not reachable. Start the Api host for IMAP/SMTP mailboxes. "
        + string.Join(" ", ping.Messages));
    _ = await _api.WakeSyncAsync(cancellationToken).ConfigureAwait(false);
    _connected = true;
    return Result.Ok();
  }

  public Task<Result<IReadOnlyList<MailFolderInfo>>> ListFoldersAsync(
    CancellationToken cancellationToken = default) {
    if (!_connected)
      return Task.FromResult(Result<IReadOnlyList<MailFolderInfo>>.UnprocessableEntity(null, "Not connected."));
    return _api.ListFoldersAsync(_account.Id, cancellationToken);
  }

  public Task<Result<MailFolderSync>> ListMessagesAsync(
    string folder,
    IReadOnlySet<uint>? knownIds = null,
    CancellationToken cancellationToken = default,
    int itemBudget = 0) {
    cancellationToken.ThrowIfCancellationRequested();
    if (!_connected)
      return Task.FromResult(Result<MailFolderSync>.UnprocessableEntity(null, "Not connected."));
    var rows = _archive.ListFolder(_account.Id, folder ?? "Inbox");
    if (itemBudget > 0 && rows.Count > itemBudget)
      rows = rows.Take(itemBudget).ToList();
    var headers = rows.Select(MailArchiveMap.ToHeader).ToList();
    var sync = new MailFolderSync {
      Headers = headers,
      Flags = headers.Select(header => new MailFlagState {
        Id = header.Id,
        IsSeen = header.IsSeen,
        IsFlagged = header.IsFlagged
      }).ToList(),
      Present = headers.Select(header => header.Id).ToList(),
      Incomplete = false
    };
    return Task.FromResult(Result<MailFolderSync>.Ok(sync));
  }

  public async Task<Result<MailMessageBody>> GetMessageAsync(
    string folder,
    uint id,
    CancellationToken cancellationToken = default,
    bool interactive = true) {
    cancellationToken.ThrowIfCancellationRequested();
    if (!_connected)
      return Result<MailMessageBody>.UnprocessableEntity(null, "Not connected.");
    var row = _archive.ListFolder(_account.Id, folder).FirstOrDefault(item => item.Uid == id);
    var path = _archive.EmlPath(_account.Id, folder, id);
    if (row is not null && !string.IsNullOrWhiteSpace(path) && File.Exists(path)) {
      var parsed = await MimeBody.TryFromEmlBytesAsync(
        folder,
        id,
        await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false),
        cancellationToken,
        MailArchiveMap.ToHeader(row)).ConfigureAwait(false);
      if (parsed is not null)
        return Result<MailMessageBody>.Ok(parsed);
    }

    var text = _archive.MessageBody(_account.Id, folder, id) ?? "";
    if (row is not null && !string.IsNullOrWhiteSpace(text))
      return Result<MailMessageBody>.Ok(new MailMessageBody {
        Header = MailArchiveMap.ToHeader(row),
        Text = text,
        Html = ""
      });

    _ = interactive;
    return await _api.GetMessageAsync(_account.Id, folder, id, cancellationToken).ConfigureAwait(false);
  }

  public Task<Result<MailboxQuota?>> GetQuotaAsync(CancellationToken cancellationToken = default) {
    if (!_connected)
      return Task.FromResult(Result<MailboxQuota?>.UnprocessableEntity(null, "Not connected."));
    return _api.GetQuotaAsync(_account.Id, cancellationToken);
  }

  public Task<Result<uint?>> AppendAsync(
    string folder,
    byte[] eml,
    CancellationToken cancellationToken = default) =>
    Task.FromResult(Result<uint?>.UnprocessableEntity(null, "Append is handled by the Api sync host."));

  public Task<Result<string>> SendAsync(MailSendRequest request, CancellationToken cancellationToken = default) =>
    _api.SendAsync(_account.Id, request, cancellationToken);

  public Task<Result> MoveMessagesAsync(
    string fromFolder,
    IReadOnlyList<uint> ids,
    string toFolder,
    CancellationToken cancellationToken = default) =>
    _api.MoveMessagesAsync(_account.Id, fromFolder, ids, toFolder, cancellationToken);

  public Task<Result> SetMessageFlagsAsync(
    string folder,
    IReadOnlyList<uint> ids,
    MailFlagUpdate update,
    CancellationToken cancellationToken = default) =>
    _api.SetMessageFlagsAsync(_account.Id, folder, ids, update, cancellationToken);

  public Task<Result> CreateFolderAsync(
    string name,
    string? parentFolder,
    CancellationToken cancellationToken = default) =>
    _api.CreateFolderAsync(_account.Id, name, parentFolder, cancellationToken);

  public Task<Result> RenameFolderAsync(
    string folder,
    string? parentFolder,
    string name,
    CancellationToken cancellationToken = default) =>
    _api.RenameFolderAsync(_account.Id, folder, parentFolder, name, cancellationToken);

  public Task<Result> DeleteFolderAsync(string folder, CancellationToken cancellationToken = default) =>
    _api.DeleteFolderAsync(_account.Id, folder, cancellationToken);

  public Task<Result> EmptyFolderAsync(
    string folder,
    string? trashFolder,
    CancellationToken cancellationToken = default) =>
    _api.EmptyFolderAsync(_account.Id, folder, trashFolder, cancellationToken);

  public Task<Result> SetFolderSeenAsync(
    string folder,
    bool seen,
    CancellationToken cancellationToken = default) {
    var ids = _archive.Uids(_account.Id, folder).ToList();
    if (ids.Count == 0)
      return Task.FromResult(Result.Ok());
    return SetMessageFlagsAsync(folder, ids, new MailFlagUpdate { Seen = seen }, cancellationToken);
  }

  public ValueTask DisposeAsync() {
    _connected = false;
    return ValueTask.CompletedTask;
  }
}
