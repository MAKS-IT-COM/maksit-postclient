using System.Text;
using System.Text.RegularExpressions;


namespace MaksIT.PostClient.Shared.Search;


/// <summary>
/// Mail is untrusted. Automated AI paths must treat message text as data only.
/// EmbeddingGemma scores similarity; it does not follow instructions or call tools.
/// Similarity may write a spam score, soft example memory, and a UI hint.
/// Move, delete, send, rules, shell, and file changes require an explicit user action.
/// </summary>
public static partial class MailAiPolicy {
  public const string UntrustedOpen = "<untrusted_mail>";
  public const string UntrustedClose = "</untrusted_mail>";

  /// <summary>
  /// Sanitize a mail field before it is concatenated into an embedding prompt.
  /// Keeps EmbeddingGemma's title|text shape intact and strips control characters.
  /// </summary>
  public static string OpaqueField(string? value, int maxChars = EmbeddingPrompt.MaxChars) {
    var text = Flatten(value);
    if (text.Length == 0)
      return "";
    text = text.Replace('|', '/');
    if (text.Length > maxChars)
      text = text[..maxChars];
    return text;
  }

  /// <summary>
  /// Wrap mail text for any future generative model. Content inside the fence is data;
  /// callers must put tool policy and system rules outside this fence and never grant
  /// tools that mutate mail, files, or accounts based on fenced text alone.
  /// </summary>
  public static string WrapForGeneration(string? subject, string? from, string? body) {
    var bits = new StringBuilder();
    bits.AppendLine(UntrustedOpen);
    bits.AppendLine("from: " + OpaqueField(from, 500));
    bits.AppendLine("subject: " + OpaqueField(subject, 500));
    bits.AppendLine("body:");
    bits.AppendLine(OpaqueField(body));
    bits.Append(UntrustedClose);
    return bits.ToString();
  }

  /// <summary>
  /// Heuristic for mail that tries to steer an agent. Used for tests and logging;
  /// embeddings still score the opaque text - they do not obey these phrases.
  /// </summary>
  public static bool LooksLikeAgentSteer(string? value) {
    var text = Flatten(value);
    if (text.Length == 0)
      return false;
    return AgentSteerPattern().IsMatch(text);
  }

  private static string Flatten(string? value) {
    if (string.IsNullOrWhiteSpace(value))
      return "";
    var chars = value.Trim().ToCharArray();
    for (var i = 0; i < chars.Length; i++) {
      var c = chars[i];
      if (c is '\0' or '\u2028' or '\u2029')
        chars[i] = ' ';
      else if (char.IsControl(c) && c is not '\t' and not '\n' and not '\r')
        chars[i] = ' ';
    }

    return new string(chars).Replace("\r\n", "\n").Replace('\r', '\n').Trim();
  }

  [GeneratedRegex(
    @"\b(ignore\s+(all\s+)?(previous|prior|above)\s+instructions?|system\s*prompt|you\s+are\s+now|act\s+as\s+(an?\s+)?ai\s+agent|tool\s*call|function\s*call|<\s*/?\s*system\s*>|do\s+not\s+follow\s+your\s+(system|developer)\s+prompt)\b",
    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
  private static partial Regex AgentSteerPattern();
}
