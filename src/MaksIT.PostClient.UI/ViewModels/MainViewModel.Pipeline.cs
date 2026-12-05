using Avalonia.Threading;
using MaksIT.PostClient.Contracts.Mail;
using MaksIT.PostClient.Contracts.Sync;


namespace MaksIT.PostClient.UI.ViewModels;


public partial class MainViewModel {
  private static readonly TimeSpan ApiStatusPoll = TimeSpan.FromSeconds(8);

  private MailPipeline? _pipeline;
  private DispatcherTimer? _apiStatusTimer;
  private int _apiStatusBusy;
  private int _mailEpoch;
  private int _pipelineSlot;
  private string? _pipelineSticky;
  private readonly Dictionary<string, DateTimeOffset> _folderPollUtc = new(StringComparer.OrdinalIgnoreCase);
  private readonly Dictionary<string, DateTimeOffset> _folderFailUtc = new(StringComparer.OrdinalIgnoreCase);
  // Last sync-status folder snapshot applied per mailbox. Status poll is not a live LIST:
  // apply structure only when SnapshotUtc advances; never re-apply the same snap every 8s.
  private readonly Dictionary<string, DateTimeOffset> _appliedFolderSnapshotUtc = new(StringComparer.OrdinalIgnoreCase);
  private readonly Queue<FreshRuleBatch> _freshRules = new();
  private readonly object _freshGate = new();
  private TaskCompletionSource _indexHolding = new(TaskCreationOptions.RunContinuationsAsynchronously);

  private void StartPipeline() {
    if (_pipeline is not null)
      return;
    _pipeline = new MailPipeline(new MailPipelineHost(this));
    _pipeline.Start();
    StartApiStatusPoll();
  }

  private void StopPipeline() {
    StopApiStatusPoll();
    _pipeline?.Stop();
    _pipeline = null;
    ClearPipelineState();
  }

  private void StartApiStatusPoll() {
    if (_apiStatusTimer is not null)
      return;
    _apiStatusTimer = new DispatcherTimer { Interval = ApiStatusPoll };
    _apiStatusTimer.Tick += OnApiStatusTick;
    _apiStatusTimer.Start();
  }

  private void StopApiStatusPoll() {
    if (_apiStatusTimer is null)
      return;
    _apiStatusTimer.Stop();
    _apiStatusTimer.Tick -= OnApiStatusTick;
    _apiStatusTimer = null;
  }

  private void OnApiStatusTick(object? sender, EventArgs e) =>
    _ = PollApiStatusAsync();

  private async Task PollApiStatusAsync() {
    if (Interlocked.Exchange(ref _apiStatusBusy, 1) == 1)
      return;
    try {
      if (!Mailboxes.Any(box => !box.IsLocalStore))
        return;
      var api = ApiClient();
      if (api is null)
        return;
      var status = await api.SyncStatusAsync().ConfigureAwait(true);
      if (!status.IsSuccess || status.Value is null)
        return;
      ApplySyncStatus(status.Value);
      DispatchSyncFeed(status.Value);
      if (status.Value.PassCompleted is null)
        return;
      await ReconcileFoldersAfterPassAsync().ConfigureAwait(true);
    }
    finally {
      Interlocked.Exchange(ref _apiStatusBusy, 0);
    }
  }

  private void DispatchSyncFeed(SyncStatusResponse status) {
    EnsureMailWorkspace();
    foreach (var change in status.ArchiveChanges)
      _workspace!.NotifyArchiveChanged(change);
    if (status.PassCompleted is { } pass)
      _workspace!.NotifyPassCompleted(pass);
  }

  private void ApplySyncStatus(SyncStatusResponse status) {
    if (status.PassRunning
        && !IsBusy
        && (string.IsNullOrWhiteSpace(Status)
            || Status == Copy.GettingMessages
            || Status == Copy.SyncAlreadyRunning))
      Status = Copy.GettingMessages;

    var reauthChanged = false;
    foreach (var item in status.Mailboxes) {
      if (string.IsNullOrWhiteSpace(item.Id))
        continue;
      foreach (var box in Mailboxes.Where(row =>
                 row.Id.Equals(item.Id, StringComparison.OrdinalIgnoreCase))) {
        if (box.NeedsReauth != item.NeedsReauth) {
          box.NeedsReauth = item.NeedsReauth;
          reauthChanged = true;
        }

        if (item.Quota is { } quota)
          ApplyMailboxQuota(box, quota);
        ApplyFolderSnapshotFromStatus(box, item);
      }

      foreach (var node in FolderTree.Where(node =>
                 node.IsAccount
                 && node.Mailbox is { } bound
                 && bound.Id.Equals(item.Id, StringComparison.OrdinalIgnoreCase))) {
        if (node.Mailbox!.NeedsReauth == item.NeedsReauth)
          continue;
        node.Mailbox.NeedsReauth = item.NeedsReauth;
        reauthChanged = true;
      }
    }

    if (!reauthChanged)
      return;
    foreach (var node in FolderTree.Where(node => node.IsAccount))
      node.NotifyCounts();
    NotifyFolderCommands();
  }

  private async Task ReconcileFoldersAfterPassAsync() {
    var openBox = SelectedMailbox;
    if (openBox is not { IsLocalStore: false })
      return;
    if (SessionFor(openBox) is not { IsConnected: true } session)
      return;
    // Live LIST only for deletes; open message list reloads via Observer feed.
    await LoadFoldersAsync(openBox, session, CancellationToken.None, openSelectedFolder: false)
      .ConfigureAwait(true);
  }

  private void NoteUiMailChange() =>
    Interlocked.Increment(ref _mailEpoch);

  /// <summary>
  /// Sync status is a cached LIST from the last pass, not live IMAP.
  /// Contract: status may add folders and refresh counts; it never deletes.
  /// Removals happen only from live LoadFoldersAsync (connect / after pass / mutations).
  /// </summary>
  private void ApplyFolderSnapshotFromStatus(MailboxAccount box, SyncMailboxStatus item) {
    if (item.Folders.Count == 0)
      return;
    if (item.SnapshotUtc is { } snap
        && _appliedFolderSnapshotUtc.TryGetValue(box.Id, out var applied)
        && snap <= applied)
      return;
    ApplyFolderList(box, Mail.FolderTree.SyncStatusFolderAdapter.ToFolderInfos(item), preserveMissing: true);
    if (item.SnapshotUtc is { } stamped)
      _appliedFolderSnapshotUtc[box.Id] = stamped;
  }

  private void ClearPipelineState() {
    lock (_freshGate)
      _freshRules.Clear();
    _folderPollUtc.Clear();
    _folderFailUtc.Clear();
    _appliedFolderSnapshotUtc.Clear();
    _pipelineSticky = null;
    _pipelineSlot = 0;
  }

  private void DropPipelineMailbox(string mailboxId) {
    var prefix = mailboxId + "\n";
    lock (_freshGate) {
      var keep = _freshRules.Where(batch =>
        !batch.MailboxId.Equals(mailboxId, StringComparison.OrdinalIgnoreCase)).ToList();
      _freshRules.Clear();
      foreach (var batch in keep)
        _freshRules.Enqueue(batch);
    }

    foreach (var key in _folderPollUtc.Keys.Where(key =>
               key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
      _folderPollUtc.Remove(key);
    foreach (var key in _folderFailUtc.Keys.Where(key =>
               key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
      _folderFailUtc.Remove(key);
    _appliedFolderSnapshotUtc.Remove(mailboxId);
    if (_pipelineSticky is not null && _pipelineSticky.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
      _pipelineSticky = null;
  }

  private async Task<bool> FetchNextPageAsync(CancellationToken token) {
    var snapshot = await Dispatcher.UIThread.InvokeAsync(() => {
      TrackConnectedMailboxes();
      return CaptureIndexSnapshot();
    });
    var slots = new List<PipeSlot>();
    foreach (var box in snapshot) {
      if (box.Session is not { IsConnected: true, SupportsFolders: true })
        continue;
      foreach (var folder in box.Folders)
        slots.Add(new PipeSlot(
          box.Id,
          folder.FullName,
          folder.Name,
          box.Session,
          box.CatalogedFolders.Contains(folder.FullName)));
    }

    if (slots.Count == 0)
      return false;
    var chosen = ChooseSlot(slots);
    if (chosen < 0)
      return false;
    var slot = slots[chosen];
    var key = CatalogKey(slot.MailboxId, slot.Folder);
    _folderPollUtc[key] = DateTimeOffset.UtcNow;
    var known = _archive.Uids(slot.MailboxId, slot.Folder);
    var epoch = Volatile.Read(ref _mailEpoch);
    var listed = await slot.Session
      .ListMessagesAsync(slot.Folder, known, token, MailPipeline.HeaderPage)
      .ConfigureAwait(false);
    if (!listed.IsSuccess) {
      // Keep sticky so a transient list error retries the same folder instead of restarting
      // every label from the newest page and never reaching older mail.
      _pipelineSticky = key;
      if (!token.IsCancellationRequested)
        _folderFailUtc[key] = DateTimeOffset.UtcNow;
      return true;
    }

    if (token.IsCancellationRequested)
      return true;
    var applyFlags = Volatile.Read(ref _mailEpoch) == epoch;
    _folderFailUtc.Remove(key);

    var sync = listed.Value ?? new MailFolderSync();
    ApplyFolderSync(slot.MailboxId, slot.Folder, sync, applyFlags);
    var fresh = sync.Headers.Where(header => !known.Contains(header.Id)).ToList();
    var openFolder = false;
    await UiAsync(() => {
      openFolder = SelectedMailbox?.Id.Equals(slot.MailboxId, StringComparison.OrdinalIgnoreCase) == true
        && SelectedFolder?.FullName.Equals(slot.Folder, StringComparison.OrdinalIgnoreCase) == true;
      if (fresh.Count > 0 && openFolder)
        NoticeNewMail(fresh);
    }).ConfigureAwait(false);
    if (fresh.Count > 0)
      EnqueueFreshRules(slot.MailboxId, slot.Folder, fresh);
    if (openFolder && (fresh.Count > 0 || (applyFlags && sync.Flags.Count > 0))) {
      EnsureMailWorkspace();
      _workspace!.NotifyArchiveChanged(new ArchiveFolderChangedEvent {
        MailboxId = slot.MailboxId,
        Folder = slot.Folder
      });
    }

    await SetIndexLineAsync(GlobalIndexLine(), token).ConfigureAwait(false);
    var counts = _archive.FolderCounts(slot.MailboxId, slot.Folder);
    await UiAsync(() => RefreshIndexedFolderCounts(slot.MailboxId, slot.Folder, counts))
      .ConfigureAwait(false);
    if (sync.Incomplete) {
      _pipelineSticky = key;
      return true;
    }

    _pipelineSticky = null;
    await UiAsync(() => {
      _catalogFolders.Add(key);
      TryCompleteInitialSync(MailboxById(slot.MailboxId));
    }).ConfigureAwait(false);
    return true;
  }

  private int ChooseSlot(List<PipeSlot> slots) {
    if (!string.IsNullOrEmpty(_pipelineSticky)) {
      var sticky = slots.FindIndex(slot =>
        CatalogKey(slot.MailboxId, slot.Folder).Equals(_pipelineSticky, StringComparison.OrdinalIgnoreCase));
      if (sticky >= 0)
        return sticky;
      _pipelineSticky = null;
    }

    var start = slots.Count == 0 ? 0 : _pipelineSlot % slots.Count;
    var now = DateTimeOffset.UtcNow;
    var chosen = First(slot => Ready(slot) && !slot.Cataloged && IsInbox(slot));
    if (chosen < 0)
      chosen = First(slot => Ready(slot) && !slot.Cataloged);
    if (chosen < 0)
      chosen = First(slot => Ready(slot) && Due(slot) && IsInbox(slot));
    if (chosen < 0)
      chosen = First(slot => Ready(slot) && Due(slot));
    if (chosen >= 0)
      _pipelineSlot = (chosen + 1) % slots.Count;
    return chosen;

    int First(Func<PipeSlot, bool> match) {
      for (var n = 0; n < slots.Count; n++) {
        var index = (start + n) % slots.Count;
        if (match(slots[index]))
          return index;
      }

      return -1;
    }

    bool Due(PipeSlot slot) {
      if (!slot.Cataloged)
        return true;
      return !_folderPollUtc.TryGetValue(CatalogKey(slot.MailboxId, slot.Folder), out var last)
        || now - last >= MailPipeline.FolderPoll;
    }

    bool Ready(PipeSlot slot) =>
      !_folderFailUtc.TryGetValue(CatalogKey(slot.MailboxId, slot.Folder), out var failed)
      || now - failed >= TimeSpan.FromSeconds(20);

    static bool IsInbox(PipeSlot slot) =>
      MailFolderRole.Kind(slot.Name, slot.Folder) == "inbox";
  }

  private async Task<bool> ApplyPipelineRulesAsync(CancellationToken token) {
    FreshRuleBatch? job;
    lock (_freshGate)
      job = _freshRules.Count > 0 ? _freshRules.Dequeue() : null;
    if (job is null) {
      var snapshot = await Dispatcher.UIThread.InvokeAsync(CaptureIndexSnapshot);
      return await ApplyNextArchiveRulesAsync(snapshot, token).ConfigureAwait(false);
    }

    var slice = job.Headers.Skip(job.Offset).Take(MailPipeline.RulesBatch).ToList();
    job.Offset += slice.Count;
    if (job.Offset < job.Headers.Count) {
      lock (_freshGate)
        _freshRules.Enqueue(job);
    }

    if (slice.Count == 0)
      return false;
    var account = await Dispatcher.UIThread.InvokeAsync(() => MailboxById(job.MailboxId));
    if (account is null)
      return true;
    var session = await Dispatcher.UIThread.InvokeAsync(() => SyncSessionFor(account));
    var names = await Dispatcher.UIThread.InvokeAsync(() =>
      FoldersFor(account).Select(folder => (folder.Name, folder.FullName)).ToList());
    if (session is not { IsConnected: true })
      return true;
    var touched = await ApplyRulesToFolderAsync(account, session, job.Folder, slice, names, token)
      .ConfigureAwait(false);
    if (touched > 0)
      await RefreshIfOpenAsync(account.Id, job.Folder, token).ConfigureAwait(false);
    return true;
  }

  private async Task<int> IndexPipelineBodiesAsync(int limit, CancellationToken token) {
    var ready = await Dispatcher.UIThread.InvokeAsync(() => {
      var sessions = new Dictionary<string, IMailSession>(StringComparer.OrdinalIgnoreCase);
      var ids = ReadyMailboxIds();
      foreach (var id in ids) {
        var session = SyncSessionFor(MailboxById(id));
        if (session is { IsConnected: true })
          sessions[id] = session;
      }

      return (Ids: ids, Sessions: sessions);
    });
    var pending = NextMissingBodies(ready.Ids).Take(limit).ToList();
    if (pending.Count == 0) {
      await SetIndexLineAsync("", token).ConfigureAwait(false);
      return 0;
    }

    await SetIndexLineAsync(GlobalIndexLine(), token).ConfigureAwait(false);
    var stored = new List<(string MailboxId, string Folder, MailMessageHeader Header)>();
    var fetched = 0;
    foreach (var item in pending) {
      token.ThrowIfCancellationRequested();
      await WaitIfIndexingPausedAsync(token).ConfigureAwait(false);
      if (!ready.Sessions.TryGetValue(item.MailboxId, out var session))
        continue;
      var key = MailMessageKey.Of(item.MailboxId, item.Folder, item.Uid);
      try {
        var result = await session
          .GetMessageAsync(item.Folder, item.Uid, token, interactive: false)
          .ConfigureAwait(false);
        if (result.IsSuccess && result.Value is not null) {
          StoreArchivedBody(item.MailboxId, result.Value.Header, result.Value);
          _indexSkip.Remove(key);
          stored.Add((item.MailboxId, item.Folder, result.Value.Header));
          fetched++;
          continue;
        }

        if (MailFetch.IsGone(result.Messages)) {
          DropArchived(item.MailboxId, item.Folder, [item.Uid]);
          _indexSkip.Remove(key);
          fetched++;
          continue;
        }

        _indexSkip.Add(key);
      }
      catch (OperationCanceledException) when (token.IsCancellationRequested) {
        throw;
      }
      catch (OperationCanceledException) {
        _indexSkip.Add(key);
      }
      catch {
        _indexSkip.Add(key);
      }
    }

    await ApplyContentRulesAsync(stored, ready.Sessions, token).ConfigureAwait(false);
    return fetched;
  }

  private async Task ApplyContentRulesAsync(
    List<(string MailboxId, string Folder, MailMessageHeader Header)> stored,
    IReadOnlyDictionary<string, IMailSession> sessions,
    CancellationToken token) {
    foreach (var group in stored.GroupBy(row => (row.MailboxId, row.Folder))) {
      if (!RulesWatchContent(group.Key.MailboxId))
        continue;
      if (!sessions.TryGetValue(group.Key.MailboxId, out var session))
        continue;
      var account = await Dispatcher.UIThread.InvokeAsync(() => MailboxById(group.Key.MailboxId));
      if (account is null)
        continue;
      var names = await Dispatcher.UIThread.InvokeAsync(() =>
        FoldersFor(account).Select(folder => (folder.Name, folder.FullName)).ToList());
      var touched = await ApplyRulesToFolderAsync(
        account,
        session,
        group.Key.Folder,
        group.Select(row => row.Header).ToList(),
        names,
        token).ConfigureAwait(false);
      if (touched > 0)
        await RefreshIfOpenAsync(account.Id, group.Key.Folder, token).ConfigureAwait(false);
    }
  }

  private async Task RefreshIfOpenAsync(string mailboxId, string folder, CancellationToken token) {
    var open = await Dispatcher.UIThread.InvokeAsync(() =>
      SelectedMailbox?.Id.Equals(mailboxId, StringComparison.OrdinalIgnoreCase) == true
      && SelectedFolder?.FullName.Equals(folder, StringComparison.OrdinalIgnoreCase) == true);
    if (!open)
      return;
    await Dispatcher.UIThread.InvokeAsync(() => {
      EnsureMailWorkspace();
      _workspace!.NotifyArchiveChanged(new ArchiveFolderChangedEvent {
        MailboxId = mailboxId,
        Folder = folder
      });
    });
  }

  private void EnqueueFreshRules(string mailboxId, string folder, IReadOnlyList<MailMessageHeader> headers) {
    if (headers.Count == 0)
      return;
    lock (_freshGate)
      _freshRules.Enqueue(new FreshRuleBatch {
        MailboxId = mailboxId,
        Folder = folder,
        Headers = headers.ToList()
      });
  }

  private void WakeMeaningIndex() => _semantic.Wake();

  private bool RulesWatchContent(string mailboxId) {
    foreach (var rule in MailRuleEngine.Ready(ActiveRules())) {
      if (!MailRuleEngine.TargetsMailbox(rule, mailboxId))
        continue;
      foreach (var condition in rule.Conditions) {
        var field = (condition.Field ?? "").Trim();
        if (field.Equals("body", StringComparison.OrdinalIgnoreCase)
            || field.Equals("attachment", StringComparison.OrdinalIgnoreCase)
            || field.Equals("has-attachment", StringComparison.OrdinalIgnoreCase))
          return true;
      }
    }

    return false;
  }

  private readonly record struct PipeSlot(
    string MailboxId,
    string Folder,
    string Name,
    IMailSession Session,
    bool Cataloged);

  private sealed class FreshRuleBatch {
    public required string MailboxId { get; init; }

    public required string Folder { get; init; }

    public required List<MailMessageHeader> Headers { get; init; }

    public int Offset { get; set; }
  }

  private sealed class MailPipelineHost : IMailPipelineWork {
    private readonly MainViewModel _view;

    public MailPipelineHost(MainViewModel view) => _view = view;

    public Task WaitWhilePausedAsync(CancellationToken token) =>
      _view.WaitIfIndexingPausedAsync(token);

    public Task<bool> FetchNextPageAsync(CancellationToken token) =>
      _view.FetchNextPageAsync(token);

    public Task<bool> ApplyRulesAsync(CancellationToken token) =>
      _view.ApplyPipelineRulesAsync(token);

    public Task<int> IndexBodiesAsync(int limit, CancellationToken token) =>
      _view.IndexPipelineBodiesAsync(limit, token);

    public void WakeMeaningIndex() => _view.WakeMeaningIndex();
  }
}
