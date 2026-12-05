namespace MaksIT.PostClient.Tests.Mail;


/// <summary>
/// Documents the Api TryRunPass contract: busy callers request a wake and do not queue a second PassCore.
/// </summary>
public class SyncPassGateTests {
  [Fact]
  public async Task TryEnter_WhenBusy_ReturnsFalseAndRequestsWake() {
    var gate = new SemaphoreSlim(1, 1);
    await gate.WaitAsync();
    var wake = 0;
    try {
      var entered = await TryEnterAsync(
        gate,
        waitIfBusy: false,
        requestWake: () => Interlocked.Exchange(ref wake, 1),
        run: _ => Task.CompletedTask,
        CancellationToken.None);
      Assert.False(entered);
      Assert.Equal(1, wake);
    }
    finally {
      gate.Release();
      gate.Dispose();
    }
  }

  [Fact]
  public async Task TryEnter_WhenIdle_RunsPass() {
    var gate = new SemaphoreSlim(1, 1);
    var ran = 0;
    var wake = 0;
    try {
      var entered = await TryEnterAsync(
        gate,
        waitIfBusy: false,
        requestWake: () => Interlocked.Exchange(ref wake, 1),
        run: _ => {
          Interlocked.Increment(ref ran);
          return Task.CompletedTask;
        },
        CancellationToken.None);
      Assert.True(entered);
      Assert.Equal(1, ran);
      Assert.Equal(0, wake);
      Assert.Equal(1, gate.CurrentCount);
    }
    finally {
      gate.Dispose();
    }
  }

  [Fact]
  public async Task WaitEnter_WhenBusy_QueuesBehindHolder() {
    var gate = new SemaphoreSlim(1, 1);
    await gate.WaitAsync();
    var ran = 0;
    var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var waiter = TryEnterAsync(
      gate,
      waitIfBusy: true,
      requestWake: () => { },
      run: async _ => {
        waiting.TrySetResult();
        Interlocked.Increment(ref ran);
        await Task.CompletedTask;
      },
      CancellationToken.None);
    await Task.Delay(50);
    Assert.Equal(0, ran);
    gate.Release();
    await waiting.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Assert.True(await waiter);
    Assert.Equal(1, ran);
    gate.Dispose();
  }

  private static async Task<bool> TryEnterAsync(
    SemaphoreSlim gate,
    bool waitIfBusy,
    Action requestWake,
    Func<CancellationToken, Task> run,
    CancellationToken cancellationToken) {
    if (waitIfBusy)
      await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
    else if (!await gate.WaitAsync(TimeSpan.Zero, cancellationToken).ConfigureAwait(false)) {
      requestWake();
      return false;
    }

    try {
      await run(cancellationToken).ConfigureAwait(false);
      return true;
    }
    finally {
      gate.Release();
    }
  }
}
