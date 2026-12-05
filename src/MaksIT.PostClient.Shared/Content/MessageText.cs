using System.Net;
using System.Text.RegularExpressions;


namespace MaksIT.PostClient.Shared.Content;


public static class MessageText {
  // Style/script bodies are not tags; drop the whole blocks before tag strip.
  private static readonly Regex HiddenBlocks = new(
    @"<(script|style)\b[^>]*>[\s\S]*?</\1\s*>",
    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

  private static readonly Regex Tags = new(
    @"<[^>]+>",
    RegexOptions.CultureInvariant | RegexOptions.Compiled);

  private static readonly Regex RunsOfSpace = new(
    @"[ \t\f\v]+",
    RegexOptions.CultureInvariant | RegexOptions.Compiled);

  public static string StripHtml(string? html) {
    if (string.IsNullOrWhiteSpace(html))
      return "";
    var text = HiddenBlocks.Replace(html, " ");
    text = Tags.Replace(text, " ");
    text = WebUtility.HtmlDecode(text);
    text = RunsOfSpace.Replace(text, " ");
    return text.Trim();
  }
}
