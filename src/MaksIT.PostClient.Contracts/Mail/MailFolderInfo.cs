using MaksIT.Core.Abstractions.Webapi;


namespace MaksIT.PostClient.Contracts.Mail;


public class MailFolderInfo : ResponseModelBase {
  public required string FullName { get; init; }

  public required string Name { get; init; }

  public int Unread { get; init; }

  public int Total { get; init; }

  public string Kind { get; init; } = "";

  public char Delimiter { get; init; }

  /// <summary>
  /// False when IMAP reports \NoInferiors or a NIL hierarchy delimiter (one-level only under this name).
  /// </summary>
  public bool CanCreateChildren { get; init; } = true;
}
