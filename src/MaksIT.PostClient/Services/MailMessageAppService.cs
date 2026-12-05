using Microsoft.Extensions.Logging;
using MaksIT.Core.Sagas;
using MaksIT.PostClient.Contracts.Common;
using MaksIT.PostClient.Contracts.Mail;
using MaksIT.PostClient.Engine.Mail;
using MaksIT.PostClient.Engine.Mime;
using MaksIT.PostClient.Engine.Persistence;
using MaksIT.PostClient.Engine.Query;
using MaksIT.Results;


namespace MaksIT.PostClient.Services;


public interface IMailMessageAppService {
  Result<IReadOnlyList<MailArchiveHeader>> List(string mailboxId, string? folder);

  Task<Result<MailMessageBody>> GetBodyAsync(
    string mailboxId,
    long uid,
    string? folder,
    CancellationToken cancellationToken = default);

  Task<Result<OkResponse>> MoveAsync(
    string mailboxId,
    MoveMessagesRequest body,
    CancellationToken cancellationToken = default);

  Task<Result<OkResponse>> SetFlagsAsync(
    string mailboxId,
    FlagMessagesRequest body,
    CancellationToken cancellationToken = default);

  Task<Result<SendMailResponse>> SendAsync(
    string mailboxId,
    MailSendRequest body,
    CancellationToken cancellationToken = default);
}


public sealed class MailMessageAppService(
  ILogger<MailMessageAppService> logger,
  MailHostOperations host,
  MailArchiveCatalog archive,
  MailSyncEngine engine
) : IMailMessageAppService {
  public Result<IReadOnlyList<MailArchiveHeader>> List(string mailboxId, string? folder) =>
    Result<IReadOnlyList<MailArchiveHeader>>.Ok(archive.ListFolder(mailboxId, folder ?? "Inbox"));

  public async Task<Result<MailMessageBody>> GetBodyAsync(
    string mailboxId,
    long uid,
    string? folder,
    CancellationToken cancellationToken = default) {
    var path = folder ?? "Inbox";
    var eml = archive.EmlPath(mailboxId, path, (uint)uid);
    if (!string.IsNullOrWhiteSpace(eml) && File.Exists(eml)) {
      var row = archive.ListFolder(mailboxId, path).FirstOrDefault(item => item.Uid == (uint)uid);
      var parsed = await MimeBody.TryFromEmlBytesAsync(
        path,
        (uint)uid,
        await File.ReadAllBytesAsync(eml, cancellationToken).ConfigureAwait(false),
        cancellationToken,
        row is null ? null : MailArchiveMap.ToHeader(row)).ConfigureAwait(false);
      if (parsed is not null)
        return Result<MailMessageBody>.Ok(parsed);
    }

    var text = archive.MessageBody(mailboxId, path, (uint)uid);
    if (!string.IsNullOrWhiteSpace(text)) {
      var row = archive.ListFolder(mailboxId, path).FirstOrDefault(item => item.Uid == (uint)uid);
      return Result<MailMessageBody>.Ok(new MailMessageBody {
        Header = row is null
          ? new MailMessageHeader { Id = (uint)uid, Folder = path }
          : MailArchiveMap.ToHeader(row),
        Text = text
      });
    }

    return await host.GetMessageAsync(mailboxId, path, (uint)uid, cancellationToken).ConfigureAwait(false);
  }

  public async Task<Result<OkResponse>> MoveAsync(
    string mailboxId,
    MoveMessagesRequest body,
    CancellationToken cancellationToken = default) {
    if (body is null || string.IsNullOrWhiteSpace(body.FromFolder) || string.IsNullOrWhiteSpace(body.ToFolder))
      return Result<OkResponse>.BadRequest(null, "FromFolder and ToFolder are required.");

    var fromFolder = body.FromFolder;
    var toFolder = body.ToFolder;
    var ids = body.Ids ?? [];
    var sagaContext = new LocalSagaContext();
    sagaContext.Set("fromFolder", fromFolder);
    sagaContext.Set("toFolder", toFolder);
    sagaContext.Set("ids", ids);

    var sagaBuilder = new LocalSagaBuilder(logger);
    sagaBuilder.AddStep(
      name: "Step1. IMAP move",
      execute: async (ctx, ct) => {
        var moved = await host.MoveImapAsync(mailboxId, fromFolder, ids, toFolder, ct).ConfigureAwait(false);
        ctx.Set("imap", moved);
        if (!moved.IsSuccess) {
          var err = moved.ToResultOfType<OkResponse>(null);
          ctx.Set("final", err);
          return err;
        }

        return Result<OkResponse>.Ok(new OkResponse());
      },
      outputKey: "imapResult",
      compensate: async (ctx, ct) => {
        if (!ctx.Get<bool>("relocated"))
          return;
        await host.MoveImapAsync(mailboxId, toFolder, ids, fromFolder, ct).ConfigureAwait(false);
        host.RelocateArchivedMessages(mailboxId, toFolder, fromFolder, ids);
      });

    sagaBuilder.AddStep(
      name: "Step2. Relocate archive UIDs",
      execute: (ctx, _) => {
        var imap = ctx.Get<Result>("imap");
        if (imap is null || !imap.IsSuccess) {
          ctx.Set("final", ctx.Get<Result<OkResponse>>("final")
            ?? Result<OkResponse>.UnprocessableEntity(null, "IMAP move failed."));
          return Task.FromResult(ctx.Get<Result<OkResponse>>("final")!);
        }

        var relocated = host.RelocateArchivedMessages(mailboxId, fromFolder, toFolder, ids);
        if (!relocated.IsSuccess) {
          var err = relocated.ToResultOfType<OkResponse>(null);
          ctx.Set("final", err);
          return Task.FromResult(err);
        }

        ctx.Set("relocated", true);
        var ok = Result<OkResponse>.Ok(new OkResponse());
        ctx.Set("final", ok);
        return Task.FromResult(ok);
      });

    await sagaBuilder.Build().ExecuteAsync(sagaContext, cancellationToken).ConfigureAwait(false);

    var final = sagaContext.Get<Result<OkResponse>>("final");
    if (final is null)
      return Result<OkResponse>.InternalServerError(null, "Move saga produced no result.");

    if (!final.IsSuccess && sagaContext.Get<Result>("imap")?.IsSuccess == true && !sagaContext.Get<bool>("relocated")) {
      logger.LogWarning(
        "Move saga failed after IMAP for mailbox {MailboxId}; reversing IMAP move",
        mailboxId);
      await host.MoveImapAsync(mailboxId, toFolder, ids, fromFolder, cancellationToken).ConfigureAwait(false);
    }

    return final;
  }

  public async Task<Result<OkResponse>> SetFlagsAsync(
    string mailboxId,
    FlagMessagesRequest body,
    CancellationToken cancellationToken = default) {
    if (body is null || string.IsNullOrWhiteSpace(body.Folder))
      return Result<OkResponse>.BadRequest(null, "Folder is required.");
    var flagged = await host.SetFlagsAsync(
      mailboxId,
      body.Folder,
      body.Ids ?? [],
      new MailFlagUpdate {
        Seen = body.Seen,
        Flagged = body.Flagged,
        Deleted = body.Deleted
      },
      cancellationToken).ConfigureAwait(false);
    return flagged.IsSuccess
      ? Result<OkResponse>.Ok(new OkResponse())
      : flagged.ToResultOfType<OkResponse>(null);
  }

  public async Task<Result<SendMailResponse>> SendAsync(
    string mailboxId,
    MailSendRequest body,
    CancellationToken cancellationToken = default) {
    var sent = await host.SendAsync(mailboxId, body, cancellationToken).ConfigureAwait(false);
    if (!sent.IsSuccess)
      return sent.ToResultOfType<SendMailResponse>(null)!;
    engine.RequestPass();
    return Result<SendMailResponse>.Ok(new SendMailResponse {
      Ok = true,
      MessageId = sent.Value
    });
  }
}
