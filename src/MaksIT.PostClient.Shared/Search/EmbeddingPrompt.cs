namespace MaksIT.PostClient.Shared.Search;


public static class EmbeddingPrompt {
  public const int MaxChars = 6000;

  public static string Query(string text) =>
    "task: search result | query: " + MailAiPolicy.OpaqueField(text);

  public static string Document(string? title, string? from, string? body, string? attachments) {
    var subject = string.IsNullOrWhiteSpace(title) ? "none" : MailAiPolicy.OpaqueField(title, 300);
    var bits = new List<string>();
    var fromText = MailAiPolicy.OpaqueField(from, 500);
    if (fromText.Length > 0)
      bits.Add(fromText);
    var bodyText = MailAiPolicy.OpaqueField(body);
    if (bodyText.Length > 0)
      bits.Add(bodyText);
    var attachText = MailAiPolicy.OpaqueField(attachments, 1000);
    if (attachText.Length > 0)
      bits.Add(attachText);
    var text = bits.Count == 0 ? "" : string.Join("\n", bits);
    return "title: " + subject + " | text: " + MailAiPolicy.OpaqueField(text);
  }

  public static string Clip(string? value, int max = MaxChars) =>
    MailAiPolicy.OpaqueField(value, max);
}
