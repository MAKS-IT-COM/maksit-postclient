using MaksIT.PostClient.Engine.Mail;


namespace MaksIT.PostClient.Tests.Mail;


public class SyncFeedBufferTests {
  [Fact]
  public void Drain_ReturnsPassAndDedupesArchiveChanges() {
    var feed = new SyncFeedBuffer();
    feed.NoteArchiveChanged("box-a", "INBOX");
    feed.NoteArchiveChanged("box-a", "INBOX");
    feed.NoteArchiveChanged("box-a", "Sent");
    feed.NotePassCompleted(DateTimeOffset.Parse("2026-11-10T12:00:00Z"), null);

    var first = feed.Drain();
    Assert.NotNull(first.PassCompleted);
    Assert.Equal(DateTimeOffset.Parse("2026-11-10T12:00:00Z"), first.PassCompleted!.PassUtc);
    Assert.Equal(2, first.ArchiveChanges.Count);
    Assert.Contains(first.ArchiveChanges, row => row.Folder == "INBOX");
    Assert.Contains(first.ArchiveChanges, row => row.Folder == "Sent");

    var second = feed.Drain();
    Assert.Null(second.PassCompleted);
    Assert.Empty(second.ArchiveChanges);
  }

  [Fact]
  public void PassSequence_AdvancesOnEachPass() {
    var feed = new SyncFeedBuffer();
    Assert.Equal(0, feed.PassSequence);
    feed.NotePassCompleted(DateTimeOffset.UtcNow, "boom");
    Assert.Equal(1, feed.PassSequence);
    feed.NotePassCompleted(DateTimeOffset.UtcNow, null);
    Assert.Equal(2, feed.PassSequence);
  }
}
