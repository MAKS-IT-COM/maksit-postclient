namespace MaksIT.PostClient.Contracts.Mail;


public sealed class MailFileAttachment {
  public required string Name { get; init; }

  public required byte[] Bytes { get; init; }

  public string ContentType { get; init; } = "application/octet-stream";

  public string ContentId { get; init; } = "";

  public string Line {
    get {
      var size = Bytes.Length < 1024
        ? $"{Bytes.Length} B"
        : Bytes.Length < 1024 * 1024
          ? $"{Bytes.Length / 1024.0:0.#} KB"
          : $"{Bytes.Length / (1024.0 * 1024):0.#} MB";
      return $"{Name} ({size})";
    }
  }

  public string Glyph {
    get {
      var type = ContentType ?? "";
      if (type.StartsWith("image/", StringComparison.OrdinalIgnoreCase) || HasExtension(".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".tif", ".tiff"))
        return "🖼";
      if (type.Contains("pdf", StringComparison.OrdinalIgnoreCase) || HasExtension(".pdf"))
        return "📄";
      if (type.Contains("xml", StringComparison.OrdinalIgnoreCase) || HasExtension(".xml"))
        return "📋";
      if (type.Contains("zip", StringComparison.OrdinalIgnoreCase) || HasExtension(".zip", ".7z", ".rar"))
        return "📦";
      if (type.Contains("rfc822", StringComparison.OrdinalIgnoreCase) || HasExtension(".eml", ".msg"))
        return "✉";
      if (type.Contains("pkcs7", StringComparison.OrdinalIgnoreCase) || HasExtension(".p7m", ".p7s"))
        return "🔏";
      if (IsPst)
        return "📫";
      if (IsFatturaPa)
        return "📋";
      return "📎";
    }
  }

  public bool IsFatturaPa =>
    HasExtension(".xml")
    && (Name ?? "").StartsWith("IT", StringComparison.OrdinalIgnoreCase);

  public bool IsPst =>
    HasExtension(".pst", ".ost")
    || (ContentType ?? "").Contains("ms-outlook", StringComparison.OrdinalIgnoreCase);

  private bool HasExtension(params string[] extensions) {
    var name = Name ?? "";
    foreach (var extension in extensions) {
      if (name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
        return true;
    }

    return false;
  }
}
