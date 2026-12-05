using MaksIT.PostClient.Contracts.Mail;
using MaksIT.PostClient.UI.Mail.FolderTree;
using MaksIT.PostClient.UI.ViewModels;


namespace MaksIT.PostClient.Tests.Mail;


public class FolderTreeMergeTests {
  [Fact]
  public void SnapshotMerge_AddsAndKeepsMissing() {
    var current = new List<FolderRowViewModel> {
      new() { FullName = "INBOX", Name = "INBOX", Unread = 1, Total = 2 }
    };
    var incoming = new List<MailFolderInfo> {
      new() { FullName = "INBOX", Name = "INBOX", Unread = 3, Total = 4 },
      new() { FullName = "Facile", Name = "Facile", Unread = 0, Total = 1 }
    };

    var result = new SnapshotFolderMerge().Apply("box", current, incoming);

    Assert.Equal(FolderMergeResult.StructureChanged, result);
    Assert.Equal(2, current.Count);
    Assert.Contains(current, row => row.FullName == "Facile");
    Assert.Equal(3, current.First(row => row.FullName == "INBOX").Unread);
  }

  [Fact]
  public void LiveListMerge_RemovesMissing() {
    var current = new List<FolderRowViewModel> {
      new() { FullName = "INBOX", Name = "INBOX" },
      new() { FullName = "Gone", Name = "Gone" }
    };
    var incoming = new List<MailFolderInfo> {
      new() { FullName = "INBOX", Name = "INBOX" }
    };

    var result = new LiveListFolderMerge().Apply("box", current, incoming);

    Assert.Equal(FolderMergeResult.StructureChanged, result);
    Assert.Single(current);
    Assert.Equal("INBOX", current[0].FullName);
  }
}
