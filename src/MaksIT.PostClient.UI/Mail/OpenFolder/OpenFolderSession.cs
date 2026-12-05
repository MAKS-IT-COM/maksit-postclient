using MaksIT.PostClient.Contracts.Sync;


namespace MaksIT.PostClient.UI.Mail.OpenFolder;


/// <summary>
/// Single owner of the open message list paint path (State + Template Method).
/// Stale generation never paints.
/// </summary>
public sealed class OpenFolderSession {
  private static readonly TimeSpan ObserverDebounce = TimeSpan.FromMilliseconds(200);

  private readonly IOpenFolderHost _host;
  private readonly object _gate = new();
  private CancellationTokenSource? _cts;
  private CancellationTokenSource? _observerDebounce;
  private int _generation;
  private string _mailboxId = "";
  private string _folder = "";
  private IOpenFolderState _state = IdleOpenFolderState.Instance;

  public OpenFolderSession(IOpenFolderHost host) {
    _host = host ?? throw new ArgumentNullException(nameof(host));
  }

  public IOpenFolderState State {
    get {
      lock (_gate)
        return _state;
    }
  }

  public string MailboxId {
    get {
      lock (_gate)
        return _mailboxId;
    }
  }

  public string Folder {
    get {
      lock (_gate)
        return _folder;
    }
  }

  public int Generation {
    get {
      lock (_gate)
        return _generation;
    }
  }

  public bool IsOpen(string mailboxId, string folder) {
    lock (_gate)
      return _mailboxId.Equals(mailboxId, StringComparison.OrdinalIgnoreCase)
        && _folder.Equals(folder, StringComparison.OrdinalIgnoreCase)
        && _state is not IdleOpenFolderState;
  }

  public Task OpenAsync(string mailboxId, string folder) {
    ArgumentException.ThrowIfNullOrWhiteSpace(mailboxId);
    ArgumentException.ThrowIfNullOrWhiteSpace(folder);
    var gen = Begin(mailboxId, folder, OpeningOpenFolderState.Instance, openingStatus: true);
    return RunCoreAsync(mailboxId, folder, gen);
  }

  public Task ReloadAsync() {
    string mailboxId;
    string folder;
    int gen;
    lock (_gate) {
      if (_state is IdleOpenFolderState || string.IsNullOrWhiteSpace(_mailboxId) || string.IsNullOrWhiteSpace(_folder))
        return Task.CompletedTask;
      mailboxId = _mailboxId;
      folder = _folder;
    }

    gen = Begin(mailboxId, folder, ReloadingOpenFolderState.Instance, openingStatus: false);
    return RunCoreAsync(mailboxId, folder, gen);
  }

  public void OnArchiveChanged(ArchiveFolderChangedEvent change) {
    ArgumentNullException.ThrowIfNull(change);
    if (!IsOpen(change.MailboxId, change.Folder))
      return;
    ScheduleObserverReload();
  }

  public void OnPassCompleted(SyncPassCompletedEvent pass) {
    ArgumentNullException.ThrowIfNull(pass);
    if (State is IdleOpenFolderState)
      return;
    ScheduleObserverReload();
  }

  private void ScheduleObserverReload() {
    CancellationTokenSource debounce;
    lock (_gate) {
      try {
        _observerDebounce?.Cancel();
      }
      catch (ObjectDisposedException) {
      }

      _observerDebounce?.Dispose();
      debounce = new CancellationTokenSource();
      _observerDebounce = debounce;
    }

    _ = DebouncedReloadAsync(debounce);
  }

  private async Task DebouncedReloadAsync(CancellationTokenSource debounce) {
    try {
      await Task.Delay(ObserverDebounce, debounce.Token).ConfigureAwait(false);
      await ReloadAsync().ConfigureAwait(false);
    }
    catch (OperationCanceledException) {
    }
  }

  public void Clear() {
    lock (_gate) {
      try {
        _observerDebounce?.Cancel();
      }
      catch (ObjectDisposedException) {
      }

      _observerDebounce?.Dispose();
      _observerDebounce = null;
      try {
        _cts?.Cancel();
      }
      catch (ObjectDisposedException) {
      }

      _cts?.Dispose();
      _cts = null;
      _mailboxId = "";
      _folder = "";
      _state = IdleOpenFolderState.Instance;
    }
  }

  /// <summary>Template method: cancel prior -> paint archive -> sync strategy -> paint.</summary>
  private async Task RunCoreAsync(string mailboxId, string folder, int generation) {
    CancellationToken token;
    lock (_gate)
      token = _cts?.Token ?? CancellationToken.None;

    try {
      var rows = await _host.ListArchiveAsync(mailboxId, folder, token).ConfigureAwait(false);
      token.ThrowIfCancellationRequested();
      if (!StillCurrent(mailboxId, folder, generation))
        return;
      await _host.PaintArchiveAsync(mailboxId, folder, rows, generation, token).ConfigureAwait(false);
      if (!StillCurrent(mailboxId, folder, generation))
        return;

      var sync = _host.ResolveSync(mailboxId);
      await sync.SyncAsync(mailboxId, folder, token).ConfigureAwait(false);
      token.ThrowIfCancellationRequested();
      if (!StillCurrent(mailboxId, folder, generation))
        return;

      rows = await _host.ListArchiveAsync(mailboxId, folder, token).ConfigureAwait(false);
      if (!StillCurrent(mailboxId, folder, generation))
        return;
      await _host.PaintArchiveAsync(mailboxId, folder, rows, generation, token).ConfigureAwait(false);

      lock (_gate) {
        if (_generation == generation)
          _state = ReadyOpenFolderState.Instance;
      }

      _host.OnOpenFolderIdle();
    }
    catch (OperationCanceledException) when (token.IsCancellationRequested) {
    }
    catch {
      lock (_gate) {
        if (_generation == generation)
          _state = ReadyOpenFolderState.Instance;
      }

      throw;
    }
  }

  private int Begin(string mailboxId, string folder, IOpenFolderState state, bool openingStatus) {
    lock (_gate) {
      try {
        _cts?.Cancel();
      }
      catch (ObjectDisposedException) {
      }

      _cts?.Dispose();
      _cts = new CancellationTokenSource();
      _generation++;
      _mailboxId = mailboxId;
      _folder = folder;
      _state = state;
      var gen = _generation;
      if (openingStatus)
        _host.OnOpenFolderStatus("Opening folder...");
      return gen;
    }
  }

  private bool StillCurrent(string mailboxId, string folder, int generation) {
    lock (_gate)
      return _generation == generation
        && _mailboxId.Equals(mailboxId, StringComparison.OrdinalIgnoreCase)
        && _folder.Equals(folder, StringComparison.OrdinalIgnoreCase);
  }

  public void Dispose() {
    lock (_gate) {
      try {
        _observerDebounce?.Cancel();
      }
      catch (ObjectDisposedException) {
      }

      _observerDebounce?.Dispose();
      _observerDebounce = null;
      try {
        _cts?.Cancel();
      }
      catch (ObjectDisposedException) {
      }

      _cts?.Dispose();
      _cts = null;
      _state = IdleOpenFolderState.Instance;
    }
  }
}
