using System.Text.Json.Serialization;


namespace MaksIT.PostClient.Shared.Mail;


public sealed class MailboxAccount {
  public string Id { get; set; } = Guid.NewGuid().ToString("N");

  /// <summary>Person or account name only (e.g. "Maksym Sadovnychyy"). Provider mark is not stored here.</summary>
  public string DisplayName { get; set; } = "";

  public string Address { get; set; } = "";

  public string Username { get; set; } = "";

  public string IncomingProtocol { get; set; } = MailProtocol.Imap;

  public string StorePath { get; set; } = "";

  public string ArchiveStoreId { get; set; } = "";

  public string IncomingSecurity { get; set; } = MailSecurity.Ssl;

  public string ImapHost { get; set; } = "";

  public int ImapPort { get; set; } = 993;

  public bool ImapSsl { get; set; } = true;

  public string SmtpHost { get; set; } = "";

  public int SmtpPort { get; set; } = 465;

  public string SmtpSecurity { get; set; } = MailSecurity.Ssl;

  public bool SmtpSsl { get; set; } = true;

  public string Provider { get; set; } = MailProvider.Imap;

  public string CertifiedKind { get; set; } = MailCertifiedKind.Ordinary;

  public string AuthKind { get; set; } = MailAuthKind.Password;

  public bool InitialSyncCompleted { get; set; }

  /// <summary>
  /// Server mailboxes always live under the machine shared folder for the Api host.
  /// </summary>
  public bool Shared { get; set; } = true;

  /// <summary>
  /// Hub refresh failed permanently; interactive sign-in is required before sync resumes.
  /// </summary>
  public bool NeedsReauth { get; set; }

  [JsonIgnore]
  public bool TracksCertifiedReceipts =>
    MailCertifiedKind.TracksReceipts(CertifiedKind);

  [JsonIgnore]
  public string LoginName =>
    string.IsNullOrWhiteSpace(Username) ? Address.Trim() : Username.Trim();

  [JsonIgnore]
  public bool IsPstStore =>
    MailProtocol.IsPst(IncomingProtocol) || MailProvider.IsPst(Provider);

  [JsonIgnore]
  public bool IsLocalStore =>
    MailProtocol.IsStore(IncomingProtocol)
    || MailProvider.IsStore(Provider)
    || IsPstStore;

  [JsonIgnore]
  public string DataFile =>
    !string.IsNullOrWhiteSpace(StorePath) ? StorePath.Trim() : ImapHost.Trim();

  /// <summary>
  /// Sidebar / UI title: display name plus mailbox domain when known
  /// (e.g. "Maksym Sadovnychyy (on gmail.com)").
  /// </summary>
  [JsonIgnore]
  public string Label {
    get {
      var name = SenderName;
      if (name.Length == 0) {
        name = !string.IsNullOrWhiteSpace(Address)
          ? Address.Trim()
          : !string.IsNullOrWhiteSpace(DataFile)
            ? Path.GetFileName(DataFile)
            : (ImapHost ?? "").Trim();
      }

      var domain = AddressDomain(Address);
      if (domain.Length == 0)
        return name;
      var suffix = " (on " + domain + ")";
      if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
        return name;
      return name + suffix;
    }
  }

  /// <summary>Host part of an email address, lowercased (e.g. gmail.com).</summary>
  public static string AddressDomain(string? address) {
    var value = (address ?? "").Trim();
    var at = value.LastIndexOf('@');
    if (at < 0 || at >= value.Length - 1)
      return "";
    return value[(at + 1)..].Trim().ToLowerInvariant();
  }

  /// <summary>
  /// Personal name for SMTP From and as the base of <see cref="Label"/>.
  /// Strips a trailing " (…)" so legacy DisplayName values that baked in the provider still work.
  /// </summary>
  [JsonIgnore]
  public string SenderName =>
    CleanDisplayName(DisplayName, Address);

  /// <summary>Strips a trailing " (Provider)" suffix and ignores names that are just the email.</summary>
  public static string CleanDisplayName(string? displayName, string? address) {
    var name = (displayName ?? "").Trim();
    if (name.Length == 0)
      return "";
    if (!string.IsNullOrWhiteSpace(address)
        && name.Equals(address.Trim(), StringComparison.OrdinalIgnoreCase))
      return "";
    var open = name.LastIndexOf(" (", StringComparison.Ordinal);
    if (open > 0 && name.EndsWith(')'))
      name = name[..open].Trim();
    if (!string.IsNullOrWhiteSpace(address)
        && name.Equals(address.Trim(), StringComparison.OrdinalIgnoreCase))
      return "";
    return name;
  }
}
