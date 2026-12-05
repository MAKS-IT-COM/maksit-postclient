using MaksIT.PostClient.Contracts.Sync;
using MaksIT.PostClient.UI.Mail.Commands;
using MaksIT.PostClient.UI.Mail.FolderTree;
using MaksIT.PostClient.UI.Mail.OpenFolder;
using MaksIT.PostClient.UI.ViewModels;


namespace MaksIT.PostClient.UI.Mail;


/// <summary>Mediator between folder pane, message list, open-folder session, and commands.</summary>
public sealed class MailWorkspace : IMailSurfaceFacade, IDisposable {
  private readonly OpenFolderSession _session;
  private readonly MailCommandInvoker _invoker = new();
  private readonly FolderTreeModel _tree = new();
  private Func<FolderNodeViewModel?, string, string, bool>? _canDropMessages;
  private Func<FolderNodeViewModel, string, string, IReadOnlyList<uint>, Task>? _dropMessages;
  private Func<FolderNodeViewModel?, string, string, bool>? _canDropFolder;
  private Func<FolderNodeViewModel, IReadOnlyList<(string MailboxId, string Folder)>, Task>? _dropFolders;

  public MailWorkspace(IOpenFolderHost host) {
    _session = new OpenFolderSession(host);
  }

  public OpenFolderSession Session => _session;

  public MailCommandInvoker Invoker => _invoker;

  public FolderTreeModel Tree => _tree;

  public void BindDrop(
    Func<FolderNodeViewModel?, string, string, bool> canDropMessages,
    Func<FolderNodeViewModel, string, string, IReadOnlyList<uint>, Task> dropMessages,
    Func<FolderNodeViewModel?, string, string, bool> canDropFolder,
    Func<FolderNodeViewModel, IReadOnlyList<(string MailboxId, string Folder)>, Task> dropFolders) {
    _canDropMessages = canDropMessages;
    _dropMessages = dropMessages;
    _canDropFolder = canDropFolder;
    _dropFolders = dropFolders;
  }

  public void OpenFolder(string mailboxId, string folder) =>
    _ = _invoker.RunAsync(new OpenFolderCommand(_session, mailboxId, folder));

  public void ReloadOpenFolder() =>
    _ = _invoker.RunAsync(new ReloadOpenFolderCommand(_session));

  public Task RunMutationAsync(string name, Func<CancellationToken, Task> work) =>
    _invoker.RunAsync(new DelegateMutationCommand(name, work));

  public void NotifyArchiveChanged(ArchiveFolderChangedEvent change) =>
    _session.OnArchiveChanged(change);

  public void NotifyPassCompleted(SyncPassCompletedEvent change) =>
    _session.OnPassCompleted(change);

  public bool CanDropMessages(FolderNodeViewModel? dest, string sourceMailboxId, string fromFolder) =>
    _canDropMessages?.Invoke(dest, sourceMailboxId, fromFolder) ?? false;

  public Task DropMessagesAsync(
    FolderNodeViewModel dest,
    string sourceMailboxId,
    string fromFolder,
    IReadOnlyList<uint> ids) {
    if (_dropMessages is null)
      return Task.CompletedTask;
    return RunMutationAsync(
      "MoveMessages",
      token => _dropMessages(dest, sourceMailboxId, fromFolder, ids));
  }

  public bool CanDropFolder(FolderNodeViewModel? dest, string sourceMailboxId, string sourceFolder) =>
    _canDropFolder?.Invoke(dest, sourceMailboxId, sourceFolder) ?? false;

  public Task DropFoldersAsync(
    FolderNodeViewModel dest,
    IReadOnlyList<(string MailboxId, string Folder)> sources) {
    if (_dropFolders is null)
      return Task.CompletedTask;
    return RunMutationAsync("MoveFolders", token => _dropFolders(dest, sources));
  }

  public void Dispose() {
    _session.Dispose();
    _invoker.Dispose();
  }
}
