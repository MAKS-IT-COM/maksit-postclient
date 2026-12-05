using MaksIT.PostClient.Contracts.Mail;
using MaksIT.PostClient.Engine.Mail;
using MaksIT.PostClient.Shared.Mail;


namespace MaksIT.PostClient.Tests.Mail;


public class MailboxSnapshotCacheTests {
  [Fact]
  public void UpdateFolderCounts_PatchesExistingSnapshot() {
    var cache = new MailboxSnapshotCache();
    cache.Set("box", [
      new MailFolderInfo { FullName = "INBOX", Name = "INBOX", Total = 9, Unread = 4 }
    ], null);

    cache.UpdateFolderCounts("box", "INBOX", 0, 0);

    var snap = cache.Snapshot()["box"];
    Assert.Single(snap.Folders);
    Assert.Equal(0, snap.Folders[0].Total);
    Assert.Equal(0, snap.Folders[0].Unread);
  }

  [Fact]
  public void Set_ReappliesOverridesOverFreshStatus() {
    var cache = new MailboxSnapshotCache();
    cache.Set("box", [
      new MailFolderInfo { FullName = "INBOX", Name = "INBOX", Total = 9, Unread = 4 }
    ], null);
    cache.UpdateFolderCounts("box", "INBOX", 0, 0);

    cache.Set("box", [
      new MailFolderInfo { FullName = "INBOX", Name = "INBOX", Total = 12, Unread = 7 },
      new MailFolderInfo { FullName = "Sent", Name = "Sent", Total = 3, Unread = 1 }
    ], new MailboxQuota { UsedKb = 1, LimitKb = 10 });

    var snap = cache.Snapshot()["box"];
    Assert.Equal(2, snap.Folders.Count);
    Assert.Equal(0, snap.Folders[0].Total);
    Assert.Equal(0, snap.Folders[0].Unread);
    Assert.Equal(3, snap.Folders[1].Total);
    Assert.Equal(1, snap.Folders[1].Unread);
  }

  [Fact]
  public void Remove_ClearsOverrides() {
    var cache = new MailboxSnapshotCache();
    cache.Set("box", [
      new MailFolderInfo { FullName = "INBOX", Name = "INBOX", Total = 9, Unread = 4 }
    ], null);
    cache.UpdateFolderCounts("box", "INBOX", 0, 0);
    cache.Remove("box");

    cache.Set("box", [
      new MailFolderInfo { FullName = "INBOX", Name = "INBOX", Total = 9, Unread = 4 }
    ], null);

    var snap = cache.Snapshot()["box"];
    Assert.Equal(9, snap.Folders[0].Total);
    Assert.Equal(4, snap.Folders[0].Unread);
  }
}
