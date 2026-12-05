namespace MaksIT.PostClient.Contracts.Mail;


public sealed class MailFlagUpdate {
  public bool? Seen { get; init; }

  public bool? Flagged { get; init; }

  public bool Deleted { get; init; }

  public string? Priority { get; init; }
}


public sealed class MailFlagState {
  public uint Id { get; init; }

  public bool IsSeen { get; init; }

  public bool IsFlagged { get; init; }
}


public sealed class MailFolderSync {
  public IReadOnlyList<MailMessageHeader> Headers { get; init; } = [];

  public IReadOnlyList<MailFlagState> Flags { get; init; } = [];

  public IReadOnlyList<uint>? Present { get; init; }

  public bool Incomplete { get; init; }
}
