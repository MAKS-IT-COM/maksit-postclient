using System.Security.Cryptography;
using System.Text;


namespace MaksIT.PostClient.Shared.Archive;


public static class ArchiveFiles {
  public static string EmlPath(string mailboxId, string folder, uint uid) {
    AppPaths.EnsureDirectories();
    var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder ?? ""))[..4]);
    var dir = Path.Combine(AppPaths.ObjectsDirectory(), mailboxId, key);
    Directory.CreateDirectory(dir);
    return Path.Combine(dir, uid + ".eml");
  }

  public static string StoreEmlPath(string mailRoot, string folder, uint uid) {
    var dir = MailArchiveLayout.FolderDirectory(mailRoot, folder);
    Directory.CreateDirectory(dir);
    return Path.Combine(dir, uid + ".eml");
  }
}
