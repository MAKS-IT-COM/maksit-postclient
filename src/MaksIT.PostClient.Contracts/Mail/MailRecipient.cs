namespace MaksIT.PostClient.Contracts.Mail;


public sealed class MailRecipient {
  public required string Address { get; init; }

  public string Name { get; init; } = "";

  public bool IsValid { get; init; } = true;

  public string Display =>
    string.IsNullOrWhiteSpace(Name) ? Address : Name.Trim();

  public string Tooltip =>
    string.IsNullOrWhiteSpace(Name) ? Address : $"{Name.Trim()} <{Address}>";
}
