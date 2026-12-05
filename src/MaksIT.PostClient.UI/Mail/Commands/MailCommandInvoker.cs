namespace MaksIT.PostClient.UI.Mail.Commands;


/// <summary>
/// Command invoker with separate navigation vs mutation lanes.
/// Navigation cancel never aborts an in-flight mutation.
/// </summary>
public sealed class MailCommandInvoker {
  private readonly object _gate = new();
  private CancellationTokenSource? _navigation;
  private CancellationTokenSource? _mutation;
  private Task _mutationTail = Task.CompletedTask;
  private int _mutationDepth;

  public bool MutationBusy {
    get {
      lock (_gate)
        return _mutationDepth > 0
          || (_mutation is { IsCancellationRequested: false } && !_mutationTail.IsCompleted);
    }
  }

  public Task RunAsync(IMailCommand command) {
    ArgumentNullException.ThrowIfNull(command);
    if (command.Lane == MailCommandLane.Navigation)
      return RunNavigationAsync(command);
    return RunMutationAsync(command);
  }

  private async Task RunNavigationAsync(IMailCommand command) {
    CancellationTokenSource cts;
    lock (_gate) {
      try {
        _navigation?.Cancel();
      }
      catch (ObjectDisposedException) {
      }

      _navigation?.Dispose();
      cts = new CancellationTokenSource();
      _navigation = cts;
    }

    try {
      await command.ExecuteAsync(cts.Token).ConfigureAwait(false);
    }
    catch (OperationCanceledException) when (cts.IsCancellationRequested) {
    }
  }

  private Task RunMutationAsync(IMailCommand command) {
    lock (_gate) {
      // Nested mutation (e.g. Drop -> MoveIds) runs inline to avoid deadlock on the lane tail.
      if (_mutationDepth > 0) {
        var token = _mutation?.Token ?? CancellationToken.None;
        return command.ExecuteAsync(token);
      }

      _mutationTail = ContinueMutationAsync(_mutationTail, command);
      return _mutationTail;
    }
  }

  private async Task ContinueMutationAsync(Task previous, IMailCommand command) {
    try {
      await previous.ConfigureAwait(false);
    }
    catch {
    }

    CancellationTokenSource cts;
    lock (_gate) {
      _mutation?.Dispose();
      cts = new CancellationTokenSource();
      _mutation = cts;
      _mutationDepth++;
    }

    try {
      await command.ExecuteAsync(cts.Token).ConfigureAwait(false);
    }
    catch (OperationCanceledException) when (cts.IsCancellationRequested) {
    }
    finally {
      lock (_gate)
        _mutationDepth = Math.Max(0, _mutationDepth - 1);
    }
  }

  public void Dispose() {
    lock (_gate) {
      try {
        _navigation?.Cancel();
      }
      catch (ObjectDisposedException) {
      }

      try {
        _mutation?.Cancel();
      }
      catch (ObjectDisposedException) {
      }

      _navigation?.Dispose();
      _mutation?.Dispose();
      _navigation = null;
      _mutation = null;
    }
  }
}
