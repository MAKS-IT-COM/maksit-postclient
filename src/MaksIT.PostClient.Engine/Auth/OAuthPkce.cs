using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using MaksIT.PostClient.Shared.Auth;
using MaksIT.PostClient.Shared.Mail;


namespace MaksIT.PostClient.Engine.Auth;


public static class OAuthPkce {
  public static string CreateVerifier() {
    Span<byte> bytes = stackalloc byte[32];
    RandomNumberGenerator.Fill(bytes);
    return Base64Url(bytes);
  }

  public static string ChallengeS256(string verifier) {
    ArgumentException.ThrowIfNullOrWhiteSpace(verifier);
    var hash = SHA256.HashData(Encoding.ASCII.GetBytes(verifier));
    return Base64Url(hash);
  }

  public static string? EmailFromIdToken(string? idToken) {
    if (string.IsNullOrWhiteSpace(idToken))
      return null;
    try {
      using var document = ParseJwtPayload(idToken);
      if (document is null)
        return null;
      return FirstClaim(document.RootElement, "email", "preferred_username", "upn");
    }
    catch {
      return null;
    }
  }

  /// <summary>
  /// Outlook XOAUTH2 must authenticate as the account UPN from the access token.
  /// Mailbox Address / Username may be a send-as alias and must not be used as the SASL user.
  /// Opaque (non-JWT) tokens return null; caller falls back to LoginName.
  /// </summary>
  public static string? MicrosoftUpnFromAccessToken(string? accessToken) {
    if (string.IsNullOrWhiteSpace(accessToken))
      return null;
    try {
      using var document = ParseJwtPayload(accessToken);
      if (document is null)
        return null;
      // Prefer upn / preferred_username / unique_name - never email (often a proxy or alias).
      return FirstClaim(document.RootElement, "upn", "preferred_username", "unique_name");
    }
    catch {
      return null;
    }
  }

  /// <summary>
  /// SASL user for OAuth2: Microsoft uses token UPN when present; otherwise LoginName.
  /// </summary>
  public static string ResolveOAuthLoginName(
    string loginName,
    string? authKind,
    string? provider,
    string? accessToken) {
    var microsoft = MailAuthKind.Normalize(authKind) == MailAuthKind.Microsoft
      || MailProvider.Normalize(provider) == MailProvider.Outlook;
    if (!microsoft)
      return loginName;

    var upn = MicrosoftUpnFromAccessToken(accessToken);
    return string.IsNullOrWhiteSpace(upn) ? loginName : upn;
  }

  public static string Base64Url(ReadOnlySpan<byte> bytes) =>
    Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

  public static byte[] Base64UrlDecode(string value) {
    var padded = value.Replace('-', '+').Replace('_', '/');
    switch (padded.Length % 4) {
      case 2:
        padded += "==";
        break;
      case 3:
        padded += "=";
        break;
    }

    return Convert.FromBase64String(padded);
  }

  private static JsonDocument? ParseJwtPayload(string jwt) {
    var parts = jwt.Split('.');
    if (parts.Length < 2)
      return null;
    var json = Encoding.UTF8.GetString(Base64UrlDecode(parts[1]));
    return JsonDocument.Parse(json);
  }

  private static string? FirstClaim(JsonElement root, params string[] names) {
    foreach (var name in names) {
      if (root.TryGetProperty(name, out var claim)
          && claim.GetString() is { Length: > 0 } value) {
        var trimmed = value.Trim();
        if (trimmed.Length > 0)
          return trimmed;
      }
    }

    return null;
  }
}
