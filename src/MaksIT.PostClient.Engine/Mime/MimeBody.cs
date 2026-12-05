using MimeKit;


namespace MaksIT.PostClient.Engine.Mime;


public static class MimeBody {
  public static async Task<MailMessageBody?> TryFromEmlAsync(
    string folder,
    uint id,
    string path,
    CancellationToken cancellationToken) {
    if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
      return null;
    await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    var mime = await MimeMessage.LoadAsync(stream, cancellationToken).ConfigureAwait(false);
    return await FromMimeAsync(folder, id, mime, cancellationToken, size: new FileInfo(path).Length)
      .ConfigureAwait(false);
  }

  public static async Task<MailMessageBody?> TryFromEmlBytesAsync(
    string folder,
    uint id,
    byte[]? eml,
    CancellationToken cancellationToken,
    MailMessageHeader? header = null) {
    if (eml is null || eml.Length == 0)
      return null;
    using var stream = new MemoryStream(eml, writable: false);
    var mime = await MimeMessage.LoadAsync(stream, cancellationToken).ConfigureAwait(false);
    var body = await FromMimeAsync(folder, id, mime, cancellationToken, size: eml.Length)
      .ConfigureAwait(false);
    if (header is null)
      return body;
    return new MailMessageBody {
      Header = header,
      Text = body.Text,
      Html = body.Html,
      Attachments = body.Attachments,
      RawEml = eml,
      Envelope = body.Envelope,
      InnerSubject = body.InnerSubject,
      InnerFrom = body.InnerFrom,
      To = body.To,
      Cc = body.Cc,
      InnerTo = body.InnerTo,
      InnerCc = body.InnerCc,
      InnerText = body.InnerText,
      InnerHtml = body.InnerHtml,
      InnerAttachments = body.InnerAttachments,
      AttachmentFiles = body.AttachmentFiles,
      InnerAttachmentFiles = body.InnerAttachmentFiles
    };
  }

  public static async Task<MailMessageBody> FromMimeAsync(
    string folder,
    uint id,
    MimeMessage mime,
    CancellationToken cancellationToken,
    bool seen = false,
    bool flagged = false,
    long size = 0) {
    using var buffer = new MemoryStream();
    await mime.WriteToAsync(buffer, cancellationToken).ConfigureAwait(false);
    var parsed = EnvelopeUnwrapper.Inspect(mime);
    var inner = parsed.Inner;
    var outerFiles = MimeAttachments.Collect(mime, skipEnvelope: false);
    var innerFiles = inner is null ? [] : MimeAttachments.Collect(inner, skipEnvelope: true);
    var header = ToHeader(
      folder,
      id,
      mime,
      parsed.Info,
      MimeAttachments.HasVisible(outerFiles, mime.HtmlBody)
        || MimeAttachments.HasVisible(innerFiles, inner?.HtmlBody),
      seen,
      flagged,
      size > 0 ? size : buffer.Length);
    return new MailMessageBody {
      Header = header,
      Text = mime.TextBody ?? "",
      Html = mime.HtmlBody ?? "",
      Attachments = MimeAttachments.Names(outerFiles),
      RawEml = buffer.ToArray(),
      Envelope = parsed.Info,
      InnerSubject = inner?.Subject ?? "",
      InnerFrom = inner?.From.ToString() ?? "",
      To = mime.To.ToString(),
      Cc = mime.Cc.ToString(),
      InnerTo = inner?.To.ToString() ?? "",
      InnerCc = inner?.Cc.ToString() ?? "",
      InnerText = inner?.TextBody ?? "",
      InnerHtml = inner?.HtmlBody ?? "",
      InnerAttachments = MimeAttachments.Names(innerFiles),
      AttachmentFiles = outerFiles,
      InnerAttachmentFiles = innerFiles
    };
  }

  public static MailMessageHeader ToHeader(
    string folder,
    uint id,
    MimeMessage mime,
    EnvelopeInfo info,
    bool hasAttachments,
    bool seen = false,
    bool flagged = false,
    long size = 0) =>
    new() {
      Id = id,
      Folder = folder,
      Subject = mime.Subject ?? "",
      From = mime.From.ToString(),
      Date = mime.Date,
      IsSeen = seen,
      IsFlagged = flagged,
      HasAttachments = hasAttachments,
      Priority = mime.Priority == MessagePriority.Urgent
        ? MailPriority.High
        : mime.Priority == MessagePriority.NonUrgent
          ? MailPriority.Low
          : MailPriority.Normal,
      EnvelopeKind = info.Kind,
      EnvelopeBadge = info.Badge,
      EnvelopeTipo = info.Tipo,
      MessageId = mime.MessageId ?? "",
      InReplyTo = MailId.Parent(mime.InReplyTo, string.Join(" ", mime.References)),
      DeliveryStatus = info.EventStatus,
      Size = size
    };

  public static MailMessageHeader ToListHeader(
    string folder,
    uint id,
    string subject,
    string from,
    DateTimeOffset date,
    bool seen,
    bool flagged,
    bool hasAttachments,
    EnvelopeInfo info,
    string priority = MailPriority.Normal,
    string? messageId = null,
    string? inReplyTo = null,
    long size = 0) =>
    new() {
      Id = id,
      Folder = folder,
      Subject = subject,
      From = from,
      Date = date,
      IsSeen = seen,
      IsFlagged = flagged,
      HasAttachments = hasAttachments,
      Priority = string.IsNullOrWhiteSpace(priority) ? MailPriority.Normal : priority,
      EnvelopeKind = info.Kind,
      EnvelopeBadge = info.Badge,
      EnvelopeTipo = info.Tipo,
      MessageId = messageId ?? "",
      InReplyTo = inReplyTo ?? "",
      DeliveryStatus = info.EventStatus,
      Size = size
    };
}
