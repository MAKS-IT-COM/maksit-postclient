

namespace MaksIT.PostClient.Engine.Search;


public sealed class SemanticSearchService : ISemanticSearchService {
  private readonly ConfigurationFileService _files;
  private readonly MailArchiveCatalog _archive;
  private readonly EmbeddingModelDownloader _downloader;
  private readonly Func<IReadOnlyList<MailboxAccount>> _mailboxes;
  private readonly SemanticIndexKind _kind;
  private readonly Lock _gate = new();
  private readonly SemaphoreSlim _wake = new(0, 1);
  private CancellationTokenSource? _run;
  private CancellationTokenSource? _step;
  private ITextEmbedder? _embedder;
  private EmbeddingGpuLease? _gpuLease;
  private bool _gpu;
  private bool _gpuFailed;
  private string _status = "";
  private bool _ready;
  private long _statusTick;
  private int _hold;
  private bool _loggedGpuYield;

  public SemanticSearchService(
    ConfigurationFileService files,
    MailArchiveCatalog archive,
    SemanticIndexKind kind = SemanticIndexKind.All,
    Func<IReadOnlyList<MailboxAccount>>? mailboxes = null) {
    _files = files;
    _archive = archive;
    _kind = kind;
    _mailboxes = mailboxes ?? (() => files.Current.Mailboxes ?? []);
    _downloader = new EmbeddingModelDownloader();
  }

  public SemanticIndexKind Kind =>
    _kind;

  public bool IsReady {
    get {
      lock (_gate)
        return _ready;
    }
  }

  public bool UsesGpu {
    get {
      lock (_gate)
        return _gpu;
    }
  }

  public string StatusLine {
    get {
      lock (_gate)
        return _status;
    }
  }

  public event Action? Changed;

  public event Action<Exception>? Faulted;

  public void NotifySettingsChanged() {
    _step?.Cancel();
    Wake();
  }

  public void Wake() {
    try {
      _wake.Release();
    }
    catch (SemaphoreFullException) {
    }
  }

  public float[]? EmbedQuery(string query) {
    ITextEmbedder? embedder;
    lock (_gate)
      embedder = _ready ? _embedder : null;
    if (embedder is null)
      return null;
    try {
      return embedder.Embed(EmbeddingPrompt.Query(query));
    }
    catch {
      return null;
    }
  }

  public ArchiveIndexStats IndexStats() =>
    _archive.IndexStats(EmbeddingModelSpec.Id, ScopedMailboxIds(readyOnly: false));

  public int RebuildKeywordIndex() {
    var scope = ScopedMailboxIds(readyOnly: false);
    var count = _archive.RebuildKeywordIndex(scope);
    SetStatus($"Keyword index rebuilt ({count})", ready: _embedder is not null);
    return count;
  }

  public ArchiveIndexStats SanitizeIndices() {
    _step?.Cancel();
    var scope = ScopedMailboxIds(readyOnly: false);
    var stats = _archive.SanitizeIndices(EmbeddingModelSpec.Id, scope);
    SetStatus(
      stats.Orphans == 0
        ? $"Indices repaired ({stats.KeywordRows} keyword, {stats.MeaningRows} meaning)"
        : $"Indices repaired ({stats.Orphans} orphans remain)",
      ready: _embedder is not null);
    NotifySettingsChanged();
    return stats;
  }

  public int RebuildMeaningIndex() {
    _step?.Cancel();
    var scope = ScopedMailboxIds(readyOnly: false);
    var dropped = _archive.ClearEmbeddings(scope);
    SetStatus("Meaning index cleared", ready: false);
    NotifySettingsChanged();
    return dropped;
  }

  public void ReleaseModel() {
    Volatile.Write(ref _hold, 1);
    _step?.Cancel();
    CloseEmbedder();
  }

  public void ResumeModel() {
    Volatile.Write(ref _hold, 0);
    Wake();
  }

  public void Start() {
    if (_run is not null)
      return;
    _run = new CancellationTokenSource();
    _ = Task.Run(() => LoopAsync(_run.Token), CancellationToken.None);
  }

  public void Dispose() {
    _run?.Cancel();
    _run?.Dispose();
    _wake.Dispose();
    _downloader.Dispose();
    CloseEmbedder();
  }

  private async Task LoopAsync(CancellationToken token) {
    while (!token.IsCancellationRequested) {
      using var step = CancellationTokenSource.CreateLinkedTokenSource(token);
      _step = step;
      try {
        await RunOnceAsync(step.Token).ConfigureAwait(false);
      }
      catch (OperationCanceledException) {
        if (token.IsCancellationRequested)
          break;
      }
      catch (Exception ex) {
        AppLog.Write(ex);
        SetStatus("", ready: false);
      }
    }
  }

  private async Task RunOnceAsync(CancellationToken token) {
    if (Volatile.Read(ref _hold) != 0) {
      await WaitAsync(token).ConfigureAwait(false);
      return;
    }

    var settings = _files.Reload().Semantic ?? new SemanticSearchSettings();
    settings.Normalize();
    if (!settings.Enabled) {
      CloseEmbedder();
      SetStatus("", ready: false);
      await WaitAsync(token).ConfigureAwait(false);
      return;
    }

    if (!EmbeddingModelSpec.FilesLookReady()) {
      SetStatus("Downloading meaning model…", ready: false);
      var lastPct = -1;
      var progress = new DirectProgress(p => {
        if (p.Total is not > 0)
          return;
        var pct = (int)(p.Received * 100 / p.Total.Value);
        if (pct == lastPct)
          return;
        lastPct = pct;
        SetStatus($"Downloading meaning model… {pct}% ({p.Label})", ready: false);
      });
      var downloaded = await _downloader.EnsureAsync(progress, token).ConfigureAwait(false);
      if (!downloaded.IsSuccess) {
        SetStatus(string.Join(" ", downloaded.Messages), ready: false);
        await DelayAsync(TimeSpan.FromMinutes(2), token).ConfigureAwait(false);
        return;
      }
    }

    var wantGpu = ResolveWantGpu(settings.Device);
    if (!EnsureEmbedder(wantGpu, out var error)) {
      if (Volatile.Read(ref _hold) != 0) {
        await WaitAsync(token).ConfigureAwait(false);
        return;
      }

      AppLog.Write(error);
      SetStatus("", ready: false);
      await DelayAsync(TimeSpan.FromSeconds(30), token).ConfigureAwait(false);
      return;
    }

    var scope = ScopedMailboxIds(readyOnly: false);
    _archive.DropForeignEmbeddings(EmbeddingModelSpec.Id, scope);
    while (!token.IsCancellationRequested) {
      settings = _files.Reload().Semantic ?? settings;
      settings.Normalize();
      if (!settings.Enabled)
        return;
      var ready = ScopedMailboxIds(readyOnly: true);
      if (ready.Count == 0) {
        SetStatus("", ready: true);
        await WaitAsync(token).ConfigureAwait(false);
        return;
      }

      var pending = _archive.PendingEmbeddings(EmbeddingModelSpec.Id, MailPipeline.MeaningBatch, ready);
      if (pending.Count == 0) {
        await DelayAsync(TimeSpan.FromMilliseconds(800), token).ConfigureAwait(false);
        if (_archive.PendingEmbeddings(EmbeddingModelSpec.Id, 1, ready).Count > 0)
          continue;
        var leftAll = _archive.EmbeddingPendingCount(EmbeddingModelSpec.Id, ready);
        var doneAll = _archive.EmbeddingCount(EmbeddingModelSpec.Id, ready);
        if (leftAll > 0) {
          SetStatus(MailIndexProgress.MeaningLine(doneAll, doneAll + leftAll), ready: true);
          await WaitAsync(token).ConfigureAwait(false);
          return;
        }

        SetStatus("", ready: true);
        await WaitAsync(token).ConfigureAwait(false);
        return;
      }

      var left = _archive.EmbeddingPendingCount(EmbeddingModelSpec.Id, ready);
      var done = _archive.EmbeddingCount(EmbeddingModelSpec.Id, ready);
      SetStatus(MailIndexProgress.MeaningLine(done, done + left), ready: true);
      foreach (var item in pending) {
        token.ThrowIfCancellationRequested();
        ITextEmbedder embedder;
        lock (_gate)
          embedder = _embedder ?? throw new InvalidOperationException("Embedder missing.");
        var text = EmbeddingPrompt.Document(item.Subject, item.From, item.Body, item.Attachments);
        float[] vector;
        try {
          vector = embedder.Embed(text);
        }
        catch (Exception ex) {
          AppLog.Write(ex);
          Faulted?.Invoke(ex);
          SetStatus("", ready: false);
          await DelayAsync(TimeSpan.FromSeconds(15), token).ConfigureAwait(false);
          return;
        }

        _archive.UpsertEmbedding(item.MailboxId, item.MessageId, EmbeddingModelSpec.Id, vector);
        var spam = _files.Current.Semantic?.SpamFilter == true;
        _archive.ApplySpamEmbedding(item.MailboxId, item.MessageId, EmbeddingModelSpec.Id, vector, spam);
      }

      await DelayAsync(MailPipeline.MeaningYield, token).ConfigureAwait(false);
      return;
    }
  }

  private bool ResolveWantGpu(string device) {
    if (!GpuProbe.UseGpu(device))
      return false;
    // Same-machine UI+Api: client indices never take the GPU (Api preferred), even if GPU was saved.
    if (_kind == SemanticIndexKind.ClientOnly && LocalApiHost.IsCoLocated()) {
      if (!_loggedGpuYield) {
        _loggedGpuYield = true;
        AppLog.Write(
          "Meaning index: local Api is installed on this PC; client indices stay on CPU so Api can keep the GPU.");
      }

      return false;
    }

    return true;
  }

  private bool EnsureEmbedder(bool wantGpu, out string error) {
    error = "";
    if (Volatile.Read(ref _hold) != 0)
      return false;
    if (wantGpu && _gpuFailed)
      wantGpu = false;
    lock (_gate) {
      if (_embedder is not null && _gpu == wantGpu) {
        _ready = true;
        return true;
      }

      _embedder?.Dispose();
      _embedder = null;
      _ready = false;
      _gpu = false;
      ReleaseGpuLease();
    }

    EmbeddingGpuLease? lease = null;
    if (wantGpu) {
      lease = EmbeddingGpuLease.TryAcquire(_kind == SemanticIndexKind.ServerOnly ? "api" : "ui");
      if (lease is null) {
        wantGpu = false;
        AppLog.Write(
          "Meaning index: GPU lease held by another Postclient process; using CPU on this process.");
      }
    }

    try {
      var created = CreateEmbedder(wantGpu);
      if (wantGpu && !created.UsesGpu) {
        created.Dispose();
        lease?.Dispose();
        lease = null;
        created = CreateEmbedder(false);
      }

      lock (_gate) {
        if (Volatile.Read(ref _hold) != 0) {
          created.Dispose();
          lease?.Dispose();
          return false;
        }

        _embedder = created;
        _gpuLease = lease;
        lease = null;
        _gpu = created.UsesGpu;
        _ready = true;
      }

      return true;
    }
    catch (Exception ex) when (wantGpu) {
      _gpuFailed = true;
      lease?.Dispose();
      lease = null;
      AppLog.Write(ex);
      Faulted?.Invoke(ex);
      try {
        var created = CreateEmbedder(false);
        lock (_gate) {
          if (Volatile.Read(ref _hold) != 0) {
            created.Dispose();
            return false;
          }

          _embedder = created;
          _gpu = created.UsesGpu;
          _ready = true;
        }

        return true;
      }
      catch (Exception cpu) {
        error = cpu.Message;
        AppLog.Write(cpu);
        Faulted?.Invoke(cpu);
        return false;
      }
    }
    catch (Exception ex) {
      lease?.Dispose();
      error = ex.Message;
      AppLog.Write(ex);
      Faulted?.Invoke(ex);
      return false;
    }
  }

  private static OnnxGemmaEmbedder CreateEmbedder(bool useGpu) =>
    new(
      EmbeddingModelSpec.OnnxPath(),
      EmbeddingModelSpec.TokenizerPath(),
      useGpu);

  private HashSet<string> ScopedMailboxIds(bool readyOnly) {
    var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    foreach (var box in _mailboxes()) {
      if (_kind == SemanticIndexKind.ClientOnly && !box.IsLocalStore)
        continue;
      if (_kind == SemanticIndexKind.ServerOnly && box.IsLocalStore)
        continue;
      if (readyOnly && !box.InitialSyncCompleted)
        continue;
      if (!string.IsNullOrWhiteSpace(box.Id))
        ids.Add(box.Id);
    }

    return ids;
  }

  private void CloseEmbedder() {
    lock (_gate) {
      _embedder?.Dispose();
      _embedder = null;
      _ready = false;
      _gpu = false;
      ReleaseGpuLease();
    }
  }

  private void ReleaseGpuLease() {
    _gpuLease?.Dispose();
    _gpuLease = null;
  }

  private void SetStatus(string line, bool ready) {
    var nextReady = ready && _embedder is not null;
    var now = Environment.TickCount64;
    lock (_gate) {
      if (_status == line && _ready == nextReady)
        return;
      var hide = string.IsNullOrWhiteSpace(line);
      if (!hide && !string.IsNullOrWhiteSpace(_status) && now - _statusTick < 250) {
        _status = line;
        _ready = nextReady;
        return;
      }

      _status = line;
      _ready = nextReady;
      _statusTick = now;
    }

    Changed?.Invoke();
  }

  private async Task WaitAsync(CancellationToken token) {
    try {
      await _wake.WaitAsync(token).ConfigureAwait(false);
    }
    catch (OperationCanceledException) {
    }
  }

  private static async Task DelayAsync(TimeSpan delay, CancellationToken token) {
    try {
      await Task.Delay(delay, token).ConfigureAwait(false);
    }
    catch (OperationCanceledException) {
    }
  }

  private sealed class DirectProgress(Action<EmbeddingDownloadProgress> handler)
    : IProgress<EmbeddingDownloadProgress> {
    public void Report(EmbeddingDownloadProgress value) =>
      handler(value);
  }
}
