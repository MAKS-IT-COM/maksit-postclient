using MimeKit;
using MaksIT.PostClient.Engine.Mime;
using MaksIT.Results;


namespace MaksIT.PostClient.Engine.Mail;


/// <summary>
/// Short-lived IMAP/POP/SMTP work for the Api host. The desktop UI must not open these protocols for remote mailboxes.
/// </summary>
public sealed class MailHostOperations {
  private readonly ConfigurationFileService _files;
  private readonly ISecretStore _secrets;
  private readonly IMailAuthService _auth;
  private readonly IMailSessionFactory _sessions;
  private readonly MailArchiveCatalog _archive;

  public MailHostOperations(
    ConfigurationFileService files,
    ISecretStore secrets,
    IMailAuthService auth,
    IMailSessionFactory sessions,
    MailArchiveCatalog archive) {
    _files = files;
    _secrets = secrets;
    _auth = auth;
    _sessions = sessions;
    _archive = archive;
  }

  public async Task<Result> MoveImapAsync(
    string mailboxId,
    string fromFolder,
    IReadOnlyList<uint> ids,
    string toFolder,
    CancellationToken cancellationToken = default) {
    var opened = await OpenAsync(mailboxId, cancellationToken).ConfigureAwait(false);
    if (!opened.IsSuccess || opened.Value is null)
      return Result.UnprocessableEntity(string.Join("; ", opened.Messages));
    await using var session = opened.Value;
    return await session.MoveMessagesAsync(fromFolder, ids, toFolder, cancellationToken)
      .ConfigureAwait(false);
  }

  public Result RelocateArchivedMessages(
    string mailboxId,
    string fromFolder,
    string toFolder,
    IReadOnlyCollection<uint> uids) {
    try {
      RelocateArchivedUids(mailboxId, fromFolder, toFolder, uids);
      return Result.Ok();
    }
    catch (Exception ex) {
      return Result.UnprocessableEntity(ex.Message);
    }
  }

  public async Task<Result> MoveAsync(
    string mailboxId,
    string fromFolder,
    IReadOnlyList<uint> ids,
    string toFolder,
    CancellationToken cancellationToken = default) {
    var moved = await MoveImapAsync(mailboxId, fromFolder, ids, toFolder, cancellationToken)
      .ConfigureAwait(false);
    if (!moved.IsSuccess)
      return moved;
    return RelocateArchivedMessages(mailboxId, fromFolder, toFolder, ids);
  }

  public async Task<Result> SetFlagsAsync(
    string mailboxId,
    string folder,
    IReadOnlyList<uint> ids,
    MailFlagUpdate update,
    CancellationToken cancellationToken = default) {
    var opened = await OpenAsync(mailboxId, cancellationToken).ConfigureAwait(false);
    if (!opened.IsSuccess || opened.Value is null)
      return Result.UnprocessableEntity(string.Join("; ", opened.Messages));
    await using var session = opened.Value;
    var flagged = await session.SetMessageFlagsAsync(folder, ids, update, cancellationToken)
      .ConfigureAwait(false);
    if (!flagged.IsSuccess)
      return flagged;
    if (update.Deleted) {
      DeleteArchivedUids(mailboxId, folder, ids);
      return flagged;
    }

    if (update.Seen is null && update.Flagged is null)
      return flagged;
    var known = _archive.ListFolder(mailboxId, folder)
      .Where(header => ids.Contains(header.Uid))
      .Select(header => (
        header.Uid,
        update.Seen ?? header.IsSeen,
        update.Flagged ?? header.IsFlagged))
      .ToList();
    if (known.Count > 0)
      _archive.UpdateFlags(mailboxId, folder, known, respectPending: false);
    return flagged;
  }

  public async Task<Result<string>> SendAsync(
    string mailboxId,
    MailSendRequest body,
    CancellationToken cancellationToken = default) {
    var opened = await OpenAsync(mailboxId, cancellationToken).ConfigureAwait(false);
    if (!opened.IsSuccess || opened.Value is null)
      return Result<string>.UnprocessableEntity(null, string.Join("; ", opened.Messages));
    await using var session = opened.Value;
    var sent = await session.SendAsync(body, cancellationToken).ConfigureAwait(false);
    if (!sent.IsSuccess)
      return sent;
    var box = _files.Current.FindMailbox(mailboxId);
    if (box is not null && session.SupportsFolders)
      await FileSentCopyAsync(box, session, body, sent.Value ?? "", cancellationToken).ConfigureAwait(false);
    return sent;
  }

  /// <summary>
  /// Ensures the outgoing message appears in Sent locally: APPEND when the provider does not
  /// auto-save (PEC/generic IMAP), then pull new Sent headers into the archive (Gmail/Outlook SMTP).
  /// </summary>
  private async Task FileSentCopyAsync(
    MailboxAccount box,
    IMailSession session,
    MailSendRequest request,
    string messageId,
    CancellationToken cancellationToken) {
    var listed = await session.ListFoldersAsync(cancellationToken).ConfigureAwait(false);
    if (!listed.IsSuccess || listed.Value is null || listed.Value.Count == 0)
      return;
    var sentFolder = PickSentFolder(listed.Value);
    if (string.IsNullOrWhiteSpace(sentFolder))
      return;

    var mime = SmtpSender.BuildMime(box, request, messageId);
    var eml = await SmtpSender.ToEmlAsync(mime, cancellationToken).ConfigureAwait(false);
    var autoSaved = MailProvider.UsesOAuth(box.Provider);
    if (!autoSaved) {
      try {
        var appended = await session.AppendAsync(sentFolder, eml, cancellationToken).ConfigureAwait(false);
        if (appended.IsSuccess && appended.Value is uint uid) {
          StoreOutgoing(box, sentFolder, uid, mime, eml);
          return;
        }
      }
      catch (Exception ex) {
        AppLog.Write("Sent append skipped for " + box.Label + ": " + ex.Message);
      }
    }

    // Gmail/Outlook: SMTP already filed Sent. Pull unknown UIDs (full scan, no paged cursor).
    var pulled = await PullSentIntoArchiveAsync(
      box, session, sentFolder, messageId, request.Subject ?? "", cancellationToken)
      .ConfigureAwait(false);
    if (pulled)
      return;
    // Local fallback so Sent shows the exact MIME we sent until sync reconciles the real UID.
    var known = _archive.Uids(box.Id, sentFolder);
    var provisional = known.Count == 0 ? 1u : known.Max() + 1;
    StoreOutgoing(box, sentFolder, provisional, mime, eml);
  }

  private async Task<bool> PullSentIntoArchiveAsync(
    MailboxAccount box,
    IMailSession session,
    string sentFolder,
    string messageId,
    string subject,
    CancellationToken cancellationToken) {
    var wanted = MailId.Normalize(messageId);
    var wantedSubject = (subject ?? "").Trim();
    for (var attempt = 0; attempt < 4; attempt++) {
      if (attempt > 0)
        await Task.Delay(TimeSpan.FromMilliseconds(400 * attempt), cancellationToken).ConfigureAwait(false);
      var known = _archive.Uids(box.Id, sentFolder);
      // itemBudget 0 clears the IMAP list cursor and returns unknown UIDs vs known.
      var page = await session
        .ListMessagesAsync(sentFolder, known, cancellationToken, itemBudget: 0)
        .ConfigureAwait(false);
      if (!page.IsSuccess || page.Value is null)
        continue;
      var headers = page.Value.Headers;
      if (headers.Count > 0)
        _archive.UpsertHeaders(box.Id, headers.Select(MailArchiveMap.FromHeader), updateFlags: false);
      if (wanted.Length == 0 && wantedSubject.Length == 0)
        return headers.Count > 0;
      var hit = headers.FirstOrDefault(header =>
        wanted.Length > 0
        && MailId.Normalize(header.MessageId).Equals(wanted, StringComparison.OrdinalIgnoreCase));
      if (hit is null && wantedSubject.Length > 0) {
        hit = headers
          .Where(header => !known.Contains(header.Id)
            && (header.Subject ?? "").Trim().Equals(wantedSubject, StringComparison.OrdinalIgnoreCase))
          .OrderByDescending(header => header.Id)
          .FirstOrDefault();
      }

      if (hit is null)
        continue;
      var body = await session.GetMessageAsync(sentFolder, hit.Id, cancellationToken, interactive: false)
        .ConfigureAwait(false);
      if (body.IsSuccess && body.Value is { RawEml.Length: > 0 } message)
        StoreFetchedBody(box, message);
      return true;
    }

    return false;
  }

  private void StoreOutgoing(
    MailboxAccount box,
    string folder,
    uint uid,
    MimeMessage mime,
    byte[] eml) {
    var configuration = _files.Current;
    var info = new EnvelopeInfo();
    var header = MimeBody.ToHeader(
      folder,
      uid,
      mime,
      info,
      hasAttachments: mime.Attachments.Any(),
      seen: true,
      flagged: false,
      size: eml.Length);
    var path = MailArchiveLayout.EmlPath(box, configuration.Mailboxes, folder, uid);
    var dir = Path.GetDirectoryName(path);
    if (!string.IsNullOrWhiteSpace(dir))
      Directory.CreateDirectory(dir);
    File.WriteAllBytes(path, eml);
    var archiveHeader = MailArchiveMap.FromHeader(header);
    _archive.UpsertHeaders(box.Id, [archiveHeader], updateFlags: false);
    _archive.UpsertBody(box.Id, archiveHeader, path, mime.TextBody ?? "", "");
  }

  private void StoreFetchedBody(MailboxAccount box, MailMessageBody body) {
    if (body.RawEml.Length == 0)
      return;
    var configuration = _files.Current;
    var path = MailArchiveLayout.EmlPath(box, configuration.Mailboxes, body.Header.Folder, body.Header.Id);
    var dir = Path.GetDirectoryName(path);
    if (!string.IsNullOrWhiteSpace(dir))
      Directory.CreateDirectory(dir);
    File.WriteAllBytes(path, body.RawEml);
    _archive.UpsertBody(
      box.Id,
      MailArchiveMap.FromHeader(body.Header),
      path,
      MailArchiveMap.BodyText(body, configuration.UnwrapEnvelope),
      MailArchiveMap.AttachmentIndex(body, configuration.UnwrapEnvelope));
  }

  private static string? PickSentFolder(IReadOnlyList<MailFolderInfo> folders) {
    string? best = null;
    foreach (var folder in folders) {
      if (MailFolderRole.Kind(folder.Name, folder.FullName) != "sent")
        continue;
      if (best is null || MailFolderRole.PreferOver(folder.FullName, best))
        best = folder.FullName;
    }

    return best;
  }

  private void DeleteArchivedUids(string mailboxId, string folder, IReadOnlyCollection<uint> uids) {
    foreach (var path in _archive.RemoveUids(mailboxId, folder, uids)) {
      try {
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
          File.Delete(path);
      }
      catch {
      }
    }
  }

  private void RelocateArchivedUids(
    string mailboxId,
    string fromFolder,
    string toFolder,
    IReadOnlyCollection<uint> uids) {
    if (uids.Count == 0)
      return;
    _archive.RelocateUids(mailboxId, fromFolder, toFolder, uids.ToList());
  }

  public async Task<Result<IReadOnlyList<MailFolderInfo>>> ListFoldersAsync(
    string mailboxId,
    CancellationToken cancellationToken = default) {
    var opened = await OpenAsync(mailboxId, cancellationToken).ConfigureAwait(false);
    if (!opened.IsSuccess || opened.Value is null)
      return Result<IReadOnlyList<MailFolderInfo>>.UnprocessableEntity(
        null, string.Join("; ", opened.Messages));
    await using var session = opened.Value;
    return await session.ListFoldersAsync(cancellationToken).ConfigureAwait(false);
  }

  public async Task<Result<MailMessageBody>> GetMessageAsync(
    string mailboxId,
    string folder,
    uint uid,
    CancellationToken cancellationToken = default) {
    var opened = await OpenAsync(mailboxId, cancellationToken).ConfigureAwait(false);
    if (!opened.IsSuccess || opened.Value is null)
      return Result<MailMessageBody>.UnprocessableEntity(null, string.Join("; ", opened.Messages));
    await using var session = opened.Value;
    var body = await session.GetMessageAsync(folder, uid, cancellationToken, interactive: true)
      .ConfigureAwait(false);
    if (body.IsSuccess && body.Value is not null)
      _archive.UpsertHeaders(mailboxId, [MailArchiveMap.FromHeader(body.Value.Header)], updateFlags: false);
    return body;
  }

  public async Task<Result> CreateFolderAsync(
    string mailboxId,
    string name,
    string? parentFolder,
    CancellationToken cancellationToken = default) {
    var opened = await OpenAsync(mailboxId, cancellationToken).ConfigureAwait(false);
    if (!opened.IsSuccess || opened.Value is null)
      return Result.UnprocessableEntity(string.Join("; ", opened.Messages));
    await using var session = opened.Value;
    return await session.CreateFolderAsync(name, parentFolder, cancellationToken).ConfigureAwait(false);
  }

  public async Task<Result> RenameFolderAsync(
    string mailboxId,
    string folder,
    string? parentFolder,
    string name,
    CancellationToken cancellationToken = default) {
    var opened = await OpenAsync(mailboxId, cancellationToken).ConfigureAwait(false);
    if (!opened.IsSuccess || opened.Value is null)
      return Result.UnprocessableEntity(string.Join("; ", opened.Messages));
    await using var session = opened.Value;
    return await session.RenameFolderAsync(folder, parentFolder, name, cancellationToken)
      .ConfigureAwait(false);
  }

  public async Task<Result> DeleteFolderAsync(
    string mailboxId,
    string folder,
    CancellationToken cancellationToken = default) {
    var opened = await OpenAsync(mailboxId, cancellationToken).ConfigureAwait(false);
    if (!opened.IsSuccess || opened.Value is null)
      return Result.UnprocessableEntity(string.Join("; ", opened.Messages));
    await using var session = opened.Value;
    var deleted = await session.DeleteFolderAsync(folder, cancellationToken).ConfigureAwait(false);
    if (deleted.IsSuccess)
      _archive.RemoveFolder(mailboxId, folder);
    return deleted;
  }

  public async Task<Result> EmptyFolderAsync(
    string mailboxId,
    string folder,
    string? trashFolder,
    CancellationToken cancellationToken = default) {
    var opened = await OpenAsync(mailboxId, cancellationToken).ConfigureAwait(false);
    if (!opened.IsSuccess || opened.Value is null)
      return Result.UnprocessableEntity(string.Join("; ", opened.Messages));
    await using var session = opened.Value;
    var emptied = await session.EmptyFolderAsync(folder, trashFolder, cancellationToken)
      .ConfigureAwait(false);
    if (emptied.IsSuccess)
      _archive.RemoveFolder(mailboxId, folder);
    return emptied;
  }

  public async Task<Result<MailboxQuota?>> GetQuotaAsync(
    string mailboxId,
    CancellationToken cancellationToken = default) {
    var opened = await OpenAsync(mailboxId, cancellationToken).ConfigureAwait(false);
    if (!opened.IsSuccess || opened.Value is null)
      return Result<MailboxQuota?>.UnprocessableEntity(null, string.Join("; ", opened.Messages));
    await using var session = opened.Value;
    var quota = await session.GetQuotaAsync(cancellationToken).ConfigureAwait(false);
    if (!quota.IsSuccess || quota.Value is null)
      return quota;
    var box = _files.Current.FindMailbox(mailboxId);
    if (box is null)
      return quota;
    if (!string.IsNullOrWhiteSpace(quota.Value.Label) && !string.IsNullOrWhiteSpace(quota.Value.Host))
      return quota;
    return Result<MailboxQuota?>.Ok(new MailboxQuota {
      Label = string.IsNullOrWhiteSpace(quota.Value.Label) ? box.Label : quota.Value.Label,
      Host = string.IsNullOrWhiteSpace(quota.Value.Host) ? box.ImapHost : quota.Value.Host,
      UsedKb = quota.Value.UsedKb,
      LimitKb = quota.Value.LimitKb
    });
  }

  private async Task<Result<IMailSession>> OpenAsync(string mailboxId, CancellationToken cancellationToken) {
    var configuration = _files.Reload();
    var box = configuration.FindMailbox(mailboxId);
    if (box is null)
      return Result<IMailSession>.NotFound(null, "Mailbox not found.");
    if (box.IsLocalStore)
      return Result<IMailSession>.BadRequest(null, "Local stores are handled by the desktop client.");
    if (MailAuthKind.IsOAuth(box.AuthKind)) {
      var material = await _auth.ResolveAsync(box, null, cancellationToken).ConfigureAwait(false);
      if (!material.IsSuccess) {
        MarkReauthIfPermanent(configuration, box, material.Messages);
        return Result<IMailSession>.UnprocessableEntity(null, string.Join("; ", material.Messages));
      }
    }

    var password = _secrets.Get(FileSecretStore.MailboxKey(mailboxId));
    var session = _sessions.Create(box);
    var connected = await session.ConnectAsync(
      box,
      password.IsSuccess ? password.Value ?? "" : "",
      cancellationToken).ConfigureAwait(false);
    if (!connected.IsSuccess) {
      await session.DisposeAsync().ConfigureAwait(false);
      if (MailAuthKind.IsOAuth(box.AuthKind))
        MarkReauthIfPermanent(configuration, box, connected.Messages);
      return Result<IMailSession>.UnprocessableEntity(null, string.Join("; ", connected.Messages));
    }

    return Result<IMailSession>.Ok(session);
  }

  private void MarkReauthIfPermanent(
    Configuration configuration,
    MailboxAccount box,
    IEnumerable<string> messages) {
    var text = string.Join("; ", messages);
    if (!MailAuthFailure.IsPermanent(text))
      return;
    if (box.NeedsReauth)
      return;
    box.NeedsReauth = true;
    var saved = _files.UpdateMailbox(box.Id, row => row.NeedsReauth = true);
    if (saved is not null)
      box.NeedsReauth = saved.NeedsReauth;
  }
}
