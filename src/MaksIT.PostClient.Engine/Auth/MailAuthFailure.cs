namespace MaksIT.PostClient.Engine.Auth;


/// <summary>
/// Classifies Hub/IdP auth failures that require the user to sign in again.
/// </summary>
public static class MailAuthFailure {
  public static bool IsPermanent(string? text) {
    if (string.IsNullOrWhiteSpace(text))
      return false;
    return text.Contains("revok", StringComparison.OrdinalIgnoreCase)
      || text.Contains("Mailbox is not linked", StringComparison.OrdinalIgnoreCase)
      || text.Contains("Invalid or expired refresh token", StringComparison.OrdinalIgnoreCase)
      || text.Contains("Sign in again", StringComparison.OrdinalIgnoreCase)
      || text.Contains("Hub session expired", StringComparison.OrdinalIgnoreCase);
  }
}
