using Avalonia.Threading;
using MaksIT.PostClient.Engine.Query;
using MaksIT.PostClient.UI.Mail;
using MaksIT.PostClient.UI.Mail.OpenFolder;


namespace MaksIT.PostClient.UI.ViewModels;


public partial class MainViewModel : IOpenFolderHost {
  private MailWorkspace? _workspace;
  private readonly ArchiveOnlyFolderSync _archiveOnlySync = new();

  public IMailSurfaceFacade MailSurface =>
    _workspace ?? throw new InvalidOperationException("Mail workspace is not ready.");

  public FolderPaneViewModel FolderPane { get; private set; } = null!;

  public MessageListViewModel MessageList { get; private set; } = null!;

  private void EnsureMailSurfaceViewModels() {
    if (FolderPane is null)
      FolderPane = new FolderPaneViewModel(this);
    if (MessageList is null)
      MessageList = new MessageListViewModel(this);
  }

  private void EnsureMailWorkspace() {
    EnsureMailSurfaceViewModels();
    if (_workspace is not null)
      return;
    _workspace = new MailWorkspace(this);
    _workspace.BindDrop(
      CanDropMessagesOn,
      DropMessagesAsync,
      CanDropFolderOn,
      DropFoldersAsync);
  }

  private void ClearOpenFolderSession() {
    EnsureMailWorkspace();
    _workspace!.Session.Clear();
  }

  public Task<IReadOnlyList<MailArchiveHeader>> ListArchiveAsync(
    string mailboxId,
    string folder,
    CancellationToken token) =>
    Task.Run(() => (IReadOnlyList<MailArchiveHeader>)_archive.ListFolder(mailboxId, folder), token);

  public async Task PaintArchiveAsync(
    string mailboxId,
    string folder,
    IReadOnlyList<MailArchiveHeader> rows,
    int generation,
    CancellationToken token) {
    token.ThrowIfCancellationRequested();
    await UiAsync(() => {
      if (_workspace?.Session.Generation != generation)
        return;
      if (!mailboxId.Equals(SelectedMailbox?.Id, StringComparison.OrdinalIgnoreCase))
        return;
      if (SelectedFolder is null
          || !SelectedFolder.FullName.Equals(folder, StringComparison.OrdinalIgnoreCase))
        return;
      BindArchive(mailboxId, folder, rows);
    }).ConfigureAwait(false);
  }

  public IFolderContentSync ResolveSync(string mailboxId) {
    var box = MailboxById(mailboxId);
    if (box is null || !box.IsLocalStore)
      return _archiveOnlySync;
    return new DelegateFolderContentSync(async (id, folder, token) => {
      var account = MailboxById(id);
      if (account is null)
        return;
      await LoadMessagesSyncStepAsync(account, folder, token).ConfigureAwait(false);
    });
  }

  public void OnOpenFolderStatus(string _) {
    if (!Dispatcher.UIThread.CheckAccess()) {
      Dispatcher.UIThread.Post(() => Status = Copy.OpeningFolder);
      return;
    }

    Status = Copy.OpeningFolder;
  }

  public void OnOpenFolderIdle() {
    if (!Dispatcher.UIThread.CheckAccess()) {
      Dispatcher.UIThread.Post(OnOpenFolderIdle);
      return;
    }

    if (Status == Copy.OpeningFolder)
      Status = "";
    // Open+archive paint finished still empty: drop stale STATUS unread badges.
    ApplyOpenedFolderCounts(confirmEmpty: true);
    RefreshFolderStats();
  }

  private void OpenFolderViaWorkspace(MailboxAccount? box, string folder) {
    if (box is null || string.IsNullOrWhiteSpace(folder))
      return;
    EnsureMailWorkspace();
    _workspace!.OpenFolder(box.Id, folder);
  }

  private void ReloadOpenFolderViaWorkspace() {
    EnsureMailWorkspace();
    _workspace!.ReloadOpenFolder();
  }

  /// <summary>Refresh the open list via session (or All Emails special path). Never ShowArchive bypass.</summary>
  private void RefreshOpenList() {
    if (IsAllEmailsFolder(SelectedFolder)) {
      KickAllEmailsLoad();
      return;
    }

    if (SelectedMailbox is null || SelectedFolder is null || string.IsNullOrWhiteSpace(SelectedFolder.FullName))
      return;
    if (MailFolderRole.IsNamespace(SelectedFolder.Name, SelectedFolder.FullName))
      return;
    ReloadOpenFolderViaWorkspace();
  }

  /// <summary>Mutation lane with busy chrome; nested calls reuse the same lane (no deadlock).</summary>
  private async Task RunMailMutationAsync(string busy, Func<CancellationToken, Task> work) {
    EnsureMailWorkspace();
    await _workspace!.RunMutationAsync(busy, async token => {
      await UiAsync(() => {
        IsBusy = true;
        ConnectCommand.NotifyCanExecuteChanged();
        GetMessagesCommand.NotifyCanExecuteChanged();
        SignInGoogleCommand.NotifyCanExecuteChanged();
        SignInMicrosoftCommand.NotifyCanExecuteChanged();
        NotifyMessageCommands();
        Status = busy;
      }).ConfigureAwait(false);
      try {
        await work(token).ConfigureAwait(false);
      }
      catch (OperationCanceledException) when (token.IsCancellationRequested) {
        await UiAsync(() => Status = Copy.Cancelled).ConfigureAwait(false);
      }
      finally {
        await UiAsync(() => {
          IsBusy = false;
          ConnectCommand.NotifyCanExecuteChanged();
          GetMessagesCommand.NotifyCanExecuteChanged();
          SignInGoogleCommand.NotifyCanExecuteChanged();
          SignInMicrosoftCommand.NotifyCanExecuteChanged();
          NotifyMessageCommands();
          NotifyFolderCommands();
        }).ConfigureAwait(false);
      }
    }).ConfigureAwait(false);
  }

  /// <summary>Local/PST LIST sync only; OpenFolderSession paints archive before/after.</summary>
  private async Task LoadMessagesSyncStepAsync(
    MailboxAccount box,
    string folder,
    CancellationToken token) {
    var session = SessionFor(box);
    if (session is not { IsConnected: true })
      return;

    var clearedBusy = false;
    while (true) {
      var known = await Task.Run(() => _archive.Uids(box.Id, folder), token).ConfigureAwait(false);
      var epoch = Volatile.Read(ref _mailEpoch);
      var result = await session.ListMessagesAsync(folder, known, token, IndexUiChunk).ConfigureAwait(false);
      if (!result.IsSuccess)
        return;

      token.ThrowIfCancellationRequested();
      var applyFlags = Volatile.Read(ref _mailEpoch) == epoch;
      var sync = result.Value ?? new MailFolderSync();
      ApplyFolderSync(box.Id, folder, sync, applyFlags);
      var fresh = sync.Headers.Where(h => !known.Contains(h.Id)).ToList();
      if (known.Count > 0) {
        await UiAsync(() => {
          if (SelectedMailbox?.Id == box.Id)
            NoticeNewMail(fresh);
        }).ConfigureAwait(false);
      }

      await ApplyIncomingRulesAsync(folder, fresh, token).ConfigureAwait(false);
      if (!clearedBusy) {
        clearedBusy = true;
        await UiAsync(() => {
          IsBusy = false;
          NotifyFolderCommands();
        }).ConfigureAwait(false);
      }

      if (!sync.Incomplete)
        break;
    }

    await UiAsync(() => MarkFolderCataloged(box, folder, session)).ConfigureAwait(false);
    if (TracksCertifiedReceipts(box) && MailFolderRole.Kind(null, folder) == "sent") {
      await IngestReceiptFoldersAsync(token).ConfigureAwait(false);
      await UiAsync(OverlaySentMarks).ConfigureAwait(false);
    }

    if (IsInitialSyncComplete(box.Id))
      await UiAsync(() => EnsureBodyBackfill(box.Id)).ConfigureAwait(false);
  }
}
