namespace MaksIT.PostClient.Engine.Mail;


/// <summary>
/// Headless mailbox sync for every enrolled account.
/// The machine service reads the central store and does not need anyone signed in.
/// </summary>
public sealed class MailSyncEngine {
  public static readonly TimeSpan Interval = TimeSpan.FromMinutes(3);
  private static readonly TimeSpan[] HubBackoffSchedule = [
    TimeSpan.FromMinutes(1),
    TimeSpan.FromMinutes(5),
    TimeSpan.FromMinutes(15)
  ];

  private readonly ConfigurationFileService _files;
  private readonly MailArchiveCatalog _archive;
  private readonly IMailArchiveDomainService _domain;
  private readonly ISecretStore _secrets;
  private readonly IMailAuthService _auth;
  private readonly IMailSessionFactory _sessions;
  private readonly SemanticSearchService _semantic;
  private readonly MailboxSnapshotCache _snapshots;
  private readonly SyncFeedBuffer _feed = new();
  private readonly Dictionary<string, HubBackoffState> _hubBackoff =
    new(StringComparer.OrdinalIgnoreCase);
  private readonly SemaphoreSlim _passGate = new(1, 1);
  private int _wakeRequested;
  private int _passRunning;
  private DateTimeOffset _lastPassUtc;
  private string _lastPassError = "";

  public MailSyncEngine(
    ConfigurationFileService files,
    MailArchiveCatalog archive,
    IMailArchiveDomainService domain,
    ISecretStore secrets,
    IMailAuthService auth,
    IMailSessionFactory sessions,
    SemanticSearchService semantic,
    MailboxSnapshotCache snapshots) {
    _files = files;
    _archive = archive;
    _domain = domain;
    _secrets = secrets;
    _auth = auth;
    _sessions = sessions;
    _semantic = semantic;
    _snapshots = snapshots;
  }

  public DateTimeOffset LastPassUtc => _lastPassUtc;

  public string LastPassError => _lastPassError;

  public bool PassRunning => Volatile.Read(ref _passRunning) != 0;

  public bool WakePending => Volatile.Read(ref _wakeRequested) != 0;

  public IReadOnlyDictionary<string, HubBackoffState> HubBackoff => _hubBackoff;

  /// <summary>UI Observer feed: drain PassCompleted / ArchiveChanged since last status poll.</summary>
  public SyncFeedDrain DrainFeed() =>
    _feed.Drain();

  /// <summary>Asks the background loop to run a pass soon (rules/retention/sync).</summary>
  public void RequestPass() =>
    Interlocked.Exchange(ref _wakeRequested, 1);

  /// <summary>Runs one sync pass now (moves/rules/retention). Serialized with the background loop.</summary>
  public Task RunPassAsync(CancellationToken cancellationToken = default) =>
    PassAsync(waitIfBusy: true, cancellationToken);

  /// <summary>
  /// Runs a pass if idle; if a pass is already running, requests a wake and returns false
  /// (no second PassCore queued on this call).
  /// </summary>
  public Task<bool> TryRunPassAsync(CancellationToken cancellationToken = default) =>
    PassAsync(waitIfBusy: false, cancellationToken);

  public async Task RunAsync(CancellationToken cancellationToken) {
    var server = MailSyncIdentity.IsServiceAccount();
    if (!server && !MailSyncIdentity.IsOwnAccount(out var reason)) {
      AppLog.Write(reason);
      return;
    }

    AppPaths.EnsureDirectories();
    Directory.CreateDirectory(SharedMailPaths.Root());
    FileStream? gate;
    try {
      var lockPath = SharedMailPaths.SyncLockFile();
      gate = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
      if (!OperatingSystem.IsWindows())
        File.SetUnixFileMode(lockPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
    catch (IOException) {
      AppLog.Write("Mail sync is already running for this machine.");
      return;
    }

    using (gate) {
      _semantic.Start();
      while (!cancellationToken.IsCancellationRequested) {
        try {
          await PassAsync(waitIfBusy: true, cancellationToken).ConfigureAwait(false);
          _lastPassError = "";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
          break;
        }
        catch (Exception ex) {
          _lastPassError = ex.Message;
          AppLog.Write(ex);
          _lastPassUtc = DateTimeOffset.UtcNow;
          _feed.NotePassCompleted(_lastPassUtc, _lastPassError);
        }

        try {
          var delay = Interval;
          if (Interlocked.Exchange(ref _wakeRequested, 0) == 1)
            delay = TimeSpan.FromSeconds(1);
          await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) {
          break;
        }
      }
    }
  }

  private async Task<bool> PassAsync(bool waitIfBusy, CancellationToken cancellationToken) {
    if (waitIfBusy)
      await _passGate.WaitAsync(cancellationToken).ConfigureAwait(false);
    else if (!await _passGate.WaitAsync(TimeSpan.Zero, cancellationToken).ConfigureAwait(false)) {
      RequestPass();
      return false;
    }

    Interlocked.Exchange(ref _passRunning, 1);
    try {
      await PassCoreAsync(cancellationToken).ConfigureAwait(false);
      _lastPassUtc = DateTimeOffset.UtcNow;
      _feed.NotePassCompleted(_lastPassUtc, _lastPassError);
      return true;
    }
    finally {
      Interlocked.Exchange(ref _passRunning, 0);
      _passGate.Release();
    }
  }

  private async Task PassCoreAsync(CancellationToken cancellationToken) {
    var configuration = _files.Reload();
    configuration.EnsureDefaults();
    if (SharedMailboxStore.MergeMissing(configuration))
      _files.Save(configuration);
    foreach (var box in configuration.Mailboxes.Where(b => !b.IsLocalStore)) {
      box.Shared = true;
      if (!File.Exists(SharedMailPaths.AccountFile(box.Id)))
        SharedMailboxStore.Publish(box);
    }

    _domain.OpenAll(configuration.Mailboxes);
    var sessions = new Dictionary<string, IMailSession>(StringComparer.OrdinalIgnoreCase);
    try {
      foreach (var box in configuration.Mailboxes) {
        cancellationToken.ThrowIfCancellationRequested();
        // NeedsReauth only blocks when Hub tokens are gone - enrolment is client-side.
        // With persisted Hub refresh in the machine store, keep syncing across restarts.
        if (box.IsLocalStore || !CanOpen(box) || IsHubCooling(box.Id))
          continue;
        if (box.NeedsReauth && !_auth.HasTokens(box.Id))
          continue;
        var session = await ConnectAsync(configuration, box, cancellationToken).ConfigureAwait(false);
        if (session is null)
          continue;
        if (box.NeedsReauth) {
          box.NeedsReauth = false;
          PersistMailboxFlags(box);
        }

        sessions[box.Id] = session;
        await SyncMailboxAsync(configuration, box, session, cancellationToken).ConfigureAwait(false);
        ClearHubBackoff(box.Id);
      }

      RefreshPolicyFromDisk(configuration);
      await RetentionAsync(configuration, sessions, cancellationToken).ConfigureAwait(false);
    }
    finally {
      foreach (var session in sessions.Values)
        await session.DisposeAsync().ConfigureAwait(false);
    }
  }

  /// <summary>
  /// Writes mailbox flags via a fresh disk reload so UI edits to Rules/Retention/Semantic survive.
  /// </summary>
  private void PersistMailboxFlags(MailboxAccount box) {
    var saved = _files.UpdateMailbox(box.Id, row => {
      row.NeedsReauth = box.NeedsReauth;
      row.InitialSyncCompleted = box.InitialSyncCompleted;
      row.Shared = box.Shared;
    });
    if (saved is null)
      return;
    box.NeedsReauth = saved.NeedsReauth;
    box.InitialSyncCompleted = saved.InitialSyncCompleted;
    box.Shared = saved.Shared;
  }

  /// <summary>
  /// Pulls Rules/Retention/Semantic from disk into the live pass config without dropping mailbox progress.
  /// </summary>
  private void RefreshPolicyFromDisk(Configuration configuration) {
    var latest = _files.Reload();
    configuration.Rules = latest.Rules ?? [];
    configuration.Retention = latest.Retention ?? [];
    configuration.Semantic = latest.Semantic ?? configuration.Semantic;
    configuration.Features = latest.Features ?? configuration.Features;
  }

  private bool CanOpen(MailboxAccount box) {
    if (_auth.HasTokens(box.Id) || MailAuthKind.IsOAuth(box.AuthKind))
      return true;
    var stored = _secrets.Get(FileSecretStore.MailboxKey(box.Id));
    return stored.IsSuccess && !string.IsNullOrWhiteSpace(stored.Value);
  }

  private string PasswordFor(MailboxAccount box) {
    var stored = _secrets.Get(FileSecretStore.MailboxKey(box.Id));
    return stored.IsSuccess ? stored.Value ?? "" : "";
  }

  private async Task<IMailSession?> ConnectAsync(
    Configuration configuration,
    MailboxAccount box,
    CancellationToken cancellationToken) {
    if (MailAuthKind.IsOAuth(box.AuthKind)) {
      using var hubCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
      hubCts.CancelAfter(TimeSpan.FromSeconds(45));
      var material = await _auth.ResolveAsync(box, null, hubCts.Token).ConfigureAwait(false);
      if (!material.IsSuccess) {
        NoteHubFailure(configuration, box, material.Messages);
        return null;
      }
    }

    var session = _sessions.Create(box);
    var connected = await session.ConnectAsync(box, PasswordFor(box), cancellationToken).ConfigureAwait(false);
    if (connected.IsSuccess)
      return session;
    AppLog.Write("Sync skipped " + box.Label + ": " + string.Join(" ", connected.Messages));
    if (MailAuthKind.IsOAuth(box.AuthKind))
      NoteHubFailure(configuration, box, connected.Messages);
    await session.DisposeAsync().ConfigureAwait(false);
    return null;
  }

  private bool IsHubCooling(string mailboxId) {
    if (!_hubBackoff.TryGetValue(mailboxId, out var state))
      return false;
    return state.NextAttemptUtc > DateTimeOffset.UtcNow;
  }

  private void ClearHubBackoff(string mailboxId) =>
    _hubBackoff.Remove(mailboxId);

  private void NoteHubFailure(
    Configuration configuration,
    MailboxAccount box,
    IEnumerable<string> messages) {
    var text = string.Join("; ", messages);
    AppLog.Write("Hub/auth skipped " + box.Label + ": " + text);
    // Permanent when Hub session is gone or Hub/IdP says the refresh is dead - not transient blips.
    var permanent = !_auth.HasTokens(box.Id) || MailAuthFailure.IsPermanent(text);
    if (permanent) {
      box.NeedsReauth = true;
      PersistMailboxFlags(box);
      _hubBackoff.Remove(box.Id);
      return;
    }

    _hubBackoff.TryGetValue(box.Id, out var state);
    state ??= new HubBackoffState();
    state.Failures++;
    var index = Math.Min(state.Failures - 1, HubBackoffSchedule.Length - 1);
    state.NextAttemptUtc = DateTimeOffset.UtcNow.Add(HubBackoffSchedule[index]);
    state.LastError = text;
    _hubBackoff[box.Id] = state;
  }

  private async Task SyncMailboxAsync(
    Configuration configuration,
    MailboxAccount box,
    IMailSession session,
    CancellationToken cancellationToken) {
    var listed = await session.ListFoldersAsync(cancellationToken).ConfigureAwait(false);
    if (!listed.IsSuccess || listed.Value is null)
      return;
    var folders = listed.Value;
    MailboxQuota? quota = null;
    var quotaResult = await session.GetQuotaAsync(cancellationToken).ConfigureAwait(false);
    if (quotaResult.IsSuccess)
      quota = quotaResult.Value;
    _snapshots.Set(box.Id, folders, quota);
    var names = folders.Select(f => (f.Name, f.FullName)).ToList();
    var folderIndex = 0;
    var ruleFolders = _archive.ListFolders(box.Id).ToList();
    var ruleCursor = 0;
    var ruleOffset = 0;
    while (true) {
      cancellationToken.ThrowIfCancellationRequested();
      var listedPage = false;
      if (folderIndex < folders.Count) {
        var folderName = folders[folderIndex].FullName;
        var done = await SyncFolderAsync(
          configuration, box, session, folderName, names, cancellationToken)
          .ConfigureAwait(false);
        listedPage = true;
        if (done) {
          var counts = _archive.FolderCounts(box.Id, folderName);
          _snapshots.UpdateFolderCounts(box.Id, folderName, counts.Total, counts.Unread);
          folderIndex++;
        }
      }

      var ruled = false;
      if (ruleCursor < ruleFolders.Count) {
        var folder = ruleFolders[ruleCursor];
        var headers = _archive.ListFolder(box.Id, folder).Select(MailArchiveMap.ToHeader).ToList();
        if (ruleOffset > headers.Count)
          ruleOffset = 0;
        var slice = headers.Skip(ruleOffset).Take(MailPipeline.RulesBatch).ToList();
        if (slice.Count > 0)
          await ApplyRulesAsync(configuration, box, session, folder, slice, names, cancellationToken)
            .ConfigureAwait(false);
        ruled = true;
        if (ruleOffset + slice.Count >= headers.Count) {
          ruleCursor++;
          ruleOffset = 0;
        }
        else
          ruleOffset += slice.Count;
      }

      if (folderIndex >= folders.Count && !box.InitialSyncCompleted) {
        box.InitialSyncCompleted = true;
        PersistMailboxFlags(box);
      }

      _archive.SetKeywordIndexEnabled(box.Id, box.InitialSyncCompleted);
      var fetched = await IndexBodiesAsync(configuration, box, session, names, cancellationToken)
        .ConfigureAwait(false);
      if (fetched > 0)
        _semantic.Wake();
      if (!listedPage && !ruled && fetched == 0)
        break;
    }
  }

  private async Task<bool> SyncFolderAsync(
    Configuration configuration,
    MailboxAccount box,
    IMailSession session,
    string folder,
    IReadOnlyList<(string Name, string FullName)> names,
    CancellationToken cancellationToken) {
    var known = _archive.Uids(box.Id, folder);
    var page = await session.ListMessagesAsync(folder, known, cancellationToken, MailPipeline.HeaderPage)
      .ConfigureAwait(false);
    if (!page.IsSuccess)
      return false;
    var sync = page.Value ?? new MailFolderSync();
    _archive.SetKeywordIndexEnabled(box.Id, box.InitialSyncCompleted);
    var archiveTouched = false;
    if (sync.Flags.Count > 0) {
      _archive.UpdateFlags(box.Id, folder, sync.Flags.Select(f => (f.Id, f.IsSeen, f.IsFlagged)));
      archiveTouched = true;
    }

    if (sync.Headers.Count > 0) {
      _archive.UpsertHeaders(box.Id, sync.Headers.Select(MailArchiveMap.FromHeader), updateFlags: false);
      archiveTouched = true;
    }

    if (sync.Present is not null) {
      var keep = sync.Present.ToHashSet();
      var gone = _archive.Uids(box.Id, folder).Where(uid => !keep.Contains(uid)).ToList();
      if (gone.Count > 0) {
        DeleteArchivedUids(box.Id, folder, gone);
        archiveTouched = true;
      }
    }

    if (archiveTouched)
      _feed.NoteArchiveChanged(box.Id, folder);

    var fresh = sync.Headers.Where(h => !known.Contains(h.Id)).ToList();
    for (var offset = 0; offset < fresh.Count; offset += MailPipeline.RulesBatch) {
      var slice = fresh.Skip(offset).Take(MailPipeline.RulesBatch).ToList();
      await ApplyRulesAsync(configuration, box, session, folder, slice, names, cancellationToken)
        .ConfigureAwait(false);
    }

    // Newest-first pages often have no fresh UIDs once the top of the folder is archived.
    // Incomplete still means older pages remain - keep walking instead of marking the folder done.
    return !sync.Incomplete;
  }

  private async Task<int> IndexBodiesAsync(
    Configuration configuration,
    MailboxAccount box,
    IMailSession session,
    IReadOnlyList<(string Name, string FullName)> names,
    CancellationToken cancellationToken) {
    var pending = _archive.MissingBodies([box.Id], 512)
      .Where(item => item.Size <= 0 || item.Size <= MailFetch.MaxBackfillBytes)
      .Take(MailPipeline.BodyBatch)
      .ToList();
    var stored = new List<MailMessageHeader>();
    var fetched = 0;
    foreach (var item in pending) {
      cancellationToken.ThrowIfCancellationRequested();
      try {
        var result = await session.GetMessageAsync(item.Folder, item.Uid, cancellationToken, interactive: false)
          .ConfigureAwait(false);
        if (result.IsSuccess && result.Value is not null) {
          StoreBody(configuration, box, result.Value);
          stored.Add(result.Value.Header);
          fetched++;
          continue;
        }

        if (MailFetch.IsGone(result.Messages)) {
          DeleteArchivedUids(item.MailboxId, item.Folder, [item.Uid]);
          fetched++;
        }
      }
      catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
        throw;
      }
      catch (Exception ex) {
        AppLog.Write(ex);
      }
    }

    foreach (var group in stored.GroupBy(header => header.Folder))
      await ApplyRulesAsync(configuration, box, session, group.Key, group.ToList(), names, cancellationToken)
        .ConfigureAwait(false);
    return fetched;
  }

  private void StoreBody(Configuration configuration, MailboxAccount box, MailMessageBody body) {
    if (body.RawEml.Length == 0)
      return;
    var header = body.Header;
    var path = MailArchiveLayout.EmlPath(box, configuration.Mailboxes, header.Folder, header.Id);
    var dir = Path.GetDirectoryName(path);
    if (!string.IsNullOrWhiteSpace(dir))
      Directory.CreateDirectory(dir);
    File.WriteAllBytes(path, body.RawEml);
    _archive.UpsertBody(
      box.Id,
      MailArchiveMap.FromHeader(header),
      path,
      MailArchiveMap.BodyText(body, configuration.UnwrapEnvelope),
      MailArchiveMap.AttachmentIndex(body, configuration.UnwrapEnvelope));
  }

  private async Task ApplyRulesAsync(
    Configuration configuration,
    MailboxAccount box,
    IMailSession session,
    string folder,
    IReadOnlyList<MailMessageHeader> headers,
    IReadOnlyList<(string Name, string FullName)> names,
    CancellationToken cancellationToken) {
    if (box.IsLocalStore)
      return;
    var rules = MailRuleEngine.Ready(configuration.Rules)
      .Where(rule => MailRuleEngine.TargetsMailbox(rule, box.Id))
      .Where(rule => !AppConfigurationService.IsClientMailbox(rule.MailboxId, configuration.Mailboxes))
      .ToList();
    if (rules.Count == 0 || headers.Count == 0 || !session.SupportsFolders)
      return;
    var moves = new Dictionary<string, List<uint>>(StringComparer.OrdinalIgnoreCase);
    var read = new List<uint>();
    var flagged = new List<uint>();
    var labeled = false;
    foreach (var header in headers) {
      foreach (var rule in rules) {
        if (!MailRuleEngine.CanApply(rule, box.Id, names))
          continue;
        var body = _archive.MessageBody(box.Id, folder, header.Id);
        if (!MailRuleEngine.Matches(rule, header.From, "", header.Subject, body, header.HasAttachments))
          continue;
        if (rule.Action == MailRuleAction.Delete) {
          var trash = MailRetention.ResolveTrash(names);
          if (!string.IsNullOrWhiteSpace(trash))
            AddUid(moves, trash, header.Id);
        }
        else if (rule.Action == MailRuleAction.Move) {
          var dest = MailRuleEngine.ExactFolder(rule.Folder, names);
          var destBox = MailRuleEngine.FolderMailbox(rule);
          if (!string.IsNullOrWhiteSpace(dest)
              && destBox.Equals(box.Id, StringComparison.OrdinalIgnoreCase)
              && !dest.Equals(folder, StringComparison.OrdinalIgnoreCase))
            AddUid(moves, dest, header.Id);
        }

        if (rule.Action == MailRuleAction.MarkRead)
          read.Add(header.Id);
        if (rule.Action == MailRuleAction.Flag)
          flagged.Add(header.Id);
        if (rule.Action == MailRuleAction.Label && !string.IsNullOrWhiteSpace(rule.Label)) {
          _archive.AddLabel(box.Id, folder, header.Id, rule.Label);
          labeled = true;
        }

        if (rule.Stop)
          break;
      }
    }

    var movedIds = moves.SelectMany(pair => pair.Value).ToHashSet();
    read.RemoveAll(movedIds.Contains);
    flagged.RemoveAll(movedIds.Contains);
    var flagsTouched = false;
    foreach (var pair in moves) {
      var moved = await session.MoveMessagesAsync(folder, pair.Value, pair.Key, cancellationToken)
        .ConfigureAwait(false);
      if (moved.IsSuccess)
        RelocateArchivedUids(box.Id, folder, pair.Key, pair.Value);
    }

    if (read.Count > 0) {
      var stored = await session
        .SetMessageFlagsAsync(folder, read, new MailFlagUpdate { Seen = true }, cancellationToken)
        .ConfigureAwait(false);
      if (stored.IsSuccess) {
        _archive.UpdateFlags(
          box.Id,
          folder,
          headers.Where(header => read.Contains(header.Id))
            .Select(header => (header.Id, true, header.IsFlagged || flagged.Contains(header.Id))),
          respectPending: true);
        flagsTouched = true;
      }
    }

    if (flagged.Count > 0) {
      var stored = await session
        .SetMessageFlagsAsync(folder, flagged, new MailFlagUpdate { Flagged = true }, cancellationToken)
        .ConfigureAwait(false);
      if (stored.IsSuccess) {
        _archive.UpdateFlags(
          box.Id,
          folder,
          headers.Where(header => flagged.Contains(header.Id))
            .Select(header => (header.Id, header.IsSeen || read.Contains(header.Id), true)),
          respectPending: true);
        flagsTouched = true;
      }
    }

    if (flagsTouched || labeled)
      _feed.NoteArchiveChanged(box.Id, folder);
  }

  private async Task RetentionAsync(
    Configuration configuration,
    Dictionary<string, IMailSession> sessions,
    CancellationToken cancellationToken) {
    configuration.EnsureDefaults();
    foreach (var job in MailRetention.Jobs(configuration.Retention)) {
      cancellationToken.ThrowIfCancellationRequested();
      var box = configuration.FindMailbox(job.MailboxId);
      if (box is null || box.IsLocalStore)
        continue;
      if (!sessions.TryGetValue(box.Id, out var session) || !session.IsConnected)
        continue;
      var known = _archive.ListFolders(box.Id);
      var folder = MailRetention.BindFolder(job.Folder, known);
      if (string.IsNullOrWhiteSpace(folder))
        continue;
      var cutoff = DateTimeOffset.UtcNow.AddDays(-job.Days);
      var ids = _archive.UidsOlderThan(box.Id, folder, cutoff, useReceivedDate: MailRetention.IsTrash(folder));
      if (ids.Count == 0)
        continue;
      if (MailRetention.IsTrash(folder) || !session.SupportsFolders) {
        if (!MailRetention.IsTrash(folder))
          continue;
        var purged = await session
          .SetMessageFlagsAsync(folder, ids, new MailFlagUpdate { Deleted = true }, cancellationToken)
          .ConfigureAwait(false);
        if (purged.IsSuccess)
          DeleteArchivedUids(box.Id, folder, ids);
        continue;
      }

      var names = known.Select(name => (Name: name, FullName: name)).ToList();
      var trash = MailRetention.ResolveTrash(names);
      if (string.IsNullOrWhiteSpace(trash) || folder.Equals(trash, StringComparison.OrdinalIgnoreCase)) {
        var purged = await session
          .SetMessageFlagsAsync(folder, ids, new MailFlagUpdate { Deleted = true }, cancellationToken)
          .ConfigureAwait(false);
        if (purged.IsSuccess)
          DeleteArchivedUids(box.Id, folder, ids);
        continue;
      }

      var moved = await session.MoveMessagesAsync(folder, ids, trash, cancellationToken).ConfigureAwait(false);
      if (moved.IsSuccess)
        RelocateArchivedUids(box.Id, folder, trash, ids);
    }
  }

  private void RelocateArchivedUids(
    string mailboxId,
    string fromFolder,
    string toFolder,
    IReadOnlyCollection<uint> uids) {
    if (uids.Count == 0)
      return;
    _archive.RelocateUids(mailboxId, fromFolder, toFolder, uids.ToList());
    _feed.NoteArchiveChanged(mailboxId, fromFolder);
    if (!fromFolder.Equals(toFolder, StringComparison.OrdinalIgnoreCase))
      _feed.NoteArchiveChanged(mailboxId, toFolder);
  }

  private void DeleteArchivedUids(string mailboxId, string folder, IReadOnlyCollection<uint> uids) {
    foreach (var path in _archive.RemoveUids(mailboxId, folder, uids)) {
      try {
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
          File.Delete(path);
      }
      catch {
      }
    }

    if (uids.Count > 0)
      _feed.NoteArchiveChanged(mailboxId, folder);
  }

  private static void AddUid(Dictionary<string, List<uint>> map, string folder, uint id) {
    if (!map.TryGetValue(folder, out var ids)) {
      ids = [];
      map[folder] = ids;
    }

    if (!ids.Contains(id))
      ids.Add(id);
  }
}
