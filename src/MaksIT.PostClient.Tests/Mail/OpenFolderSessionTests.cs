using MaksIT.PostClient.Engine.Query;
using MaksIT.PostClient.UI.Mail.Commands;
using MaksIT.PostClient.UI.Mail.OpenFolder;


namespace MaksIT.PostClient.Tests.Mail;


public class OpenFolderSessionTests {
  [Fact]
  public async Task StaleGeneration_DoesNotPaint() {
    var host = new FakeHost();
    var session = new OpenFolderSession(host);

    var first = session.OpenAsync("box", "INBOX");
    await Task.Delay(20, TestContext.Current.CancellationToken);
    var second = session.OpenAsync("box", "Sent");
    await Task.WhenAll(first, second);

    Assert.NotEmpty(host.PaintCalls);
    var maxGen = host.PaintCalls.Max(call => call.Generation);
    Assert.All(
      host.PaintCalls.Where(call => call.Generation == maxGen),
      call => Assert.Equal("Sent", call.Folder));
  }

  [Fact]
  public async Task NestedMutation_RunsInlineWithoutDeadlock() {
    var invoker = new MailCommandInvoker();
    var nestedRan = false;

    await invoker.RunAsync(new DelegateMutationCommand("Outer", async _ => {
      await invoker.RunAsync(new DelegateMutationCommand("Inner", _ => {
        nestedRan = true;
        return Task.CompletedTask;
      }));
    }));

    Assert.True(nestedRan);
  }

  [Fact]
  public async Task Navigation_DoesNotCancelMutationLane() {
    var invoker = new MailCommandInvoker();
    var mutationStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var mutationContinue = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var mutationDone = false;

    var mutation = invoker.RunAsync(new DelegateMutationCommand("Move", async _ => {
      mutationStarted.SetResult();
      await mutationContinue.Task;
      mutationDone = true;
    }));

    await mutationStarted.Task;
    await invoker.RunAsync(new OpenFolderCommand(new OpenFolderSession(new FakeHost()), "box", "INBOX"));
    Assert.False(mutationDone);
    mutationContinue.SetResult();
    await mutation;
    Assert.True(mutationDone);
  }

  private sealed class FakeHost : IOpenFolderHost {
    public List<(string MailboxId, string Folder, int Generation)> PaintCalls { get; } = [];

    public async Task<IReadOnlyList<MailArchiveHeader>> ListArchiveAsync(
      string mailboxId,
      string folder,
      CancellationToken token) {
      await Task.Delay(40, token);
      return [];
    }

    public Task PaintArchiveAsync(
      string mailboxId,
      string folder,
      IReadOnlyList<MailArchiveHeader> rows,
      int generation,
      CancellationToken token) {
      PaintCalls.Add((mailboxId, folder, generation));
      return Task.CompletedTask;
    }

    public IFolderContentSync ResolveSync(string mailboxId) =>
      new ArchiveOnlyFolderSync();

    public void OnOpenFolderStatus(string status) {
    }

    public void OnOpenFolderIdle() {
    }
  }
}
