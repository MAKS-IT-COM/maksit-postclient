using MaksIT.Core.Abstractions.Webapi;
using MaksIT.PostClient.Shared.Envelope;


namespace MaksIT.PostClient.Contracts.Mail;


public class MailMessageBody : ResponseModelBase {
  public required MailMessageHeader Header { get; init; }

  public string Text { get; init; } = "";

  public string Html { get; init; } = "";

  public IReadOnlyList<string> Attachments { get; init; } = [];

  public byte[] RawEml { get; init; } = [];

  public EnvelopeInfo Envelope { get; init; } = new();

  public string InnerSubject { get; init; } = "";

  public string InnerFrom { get; init; } = "";

  public string To { get; init; } = "";

  public string Cc { get; init; } = "";

  public string InnerTo { get; init; } = "";

  public string InnerCc { get; init; } = "";

  public string InnerText { get; init; } = "";

  public string InnerHtml { get; init; } = "";

  public IReadOnlyList<string> InnerAttachments { get; init; } = [];

  public IReadOnlyList<MailFileAttachment> AttachmentFiles { get; init; } = [];

  public IReadOnlyList<MailFileAttachment> InnerAttachmentFiles { get; init; } = [];
}
