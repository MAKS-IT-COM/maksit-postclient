using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MaksIT.PostClient.UI.Mail;


namespace MaksIT.PostClient.UI.ViewModels;


/// <summary>
/// Owns folder-tree surface state. Navigation/mutations go through MailWorkspace (Mediator).
/// </summary>
public sealed class FolderPaneViewModel : ObservableObject {
  private readonly MainViewModel _shell;

  public FolderPaneViewModel(MainViewModel shell) {
    _shell = shell ?? throw new ArgumentNullException(nameof(shell));
  }

  public MainViewModel Shell => _shell;

  public IMailSurfaceFacade MailSurface =>
    _shell.MailSurface;

  public ObservableCollection<FolderNodeViewModel> FolderTree { get; } = [];

  public UiCopy Copy =>
    _shell.Copy;

  public bool ShowNewFolder =>
    _shell.ShowNewFolder;

  public bool ShowFolderContext =>
    _shell.ShowFolderContext;

  public bool ShowDetachPst =>
    _shell.ShowDetachPst;

  public string EmptyFolderLabel =>
    _shell.EmptyFolderLabel;

  public IRelayCommand CreateFolderCommand =>
    _shell.CreateFolderCommand;

  public IRelayCommand EmptyFolderCommand =>
    _shell.EmptyFolderCommand;

  public IRelayCommand MarkFolderReadCommand =>
    _shell.MarkFolderReadCommand;

  public IRelayCommand MarkFolderUnreadCommand =>
    _shell.MarkFolderUnreadCommand;

  public IRelayCommand DeleteCustomFolderCommand =>
    _shell.DeleteCustomFolderCommand;

  public IRelayCommand DetachPstCommand =>
    _shell.DetachPstCommand;

  public IRelayCommand MoveStoreCommand =>
    _shell.MoveStoreCommand;

  public void SetSelectedFolders(
    IEnumerable<FolderNodeViewModel> nodes,
    FolderNodeViewModel? primary) =>
    _shell.SetSelectedFolders(nodes, primary);

  public List<FolderNodeViewModel> SelectedFolderNodes =>
    _shell.SelectedFolderNodes;

  public FolderNodeViewModel? SelectedFolderNode {
    get => _shell.SelectedFolderNode;
    set => _shell.SelectedFolderNode = value;
  }

  public IReadOnlyList<string> DragFolderNames(FolderNodeViewModel source) =>
    _shell.DragFolderNames(source);

  public void RefreshFolderMenu() =>
    _shell.RefreshFolderMenu();

  public event Action? FolderTreeSelectionRestoreRequested {
    add => _shell.FolderTreeSelectionRestoreRequested += value;
    remove => _shell.FolderTreeSelectionRestoreRequested -= value;
  }

  public void NotifyPresentation() {
    OnPropertyChanged(nameof(Copy));
    OnPropertyChanged(nameof(ShowNewFolder));
    OnPropertyChanged(nameof(ShowFolderContext));
    OnPropertyChanged(nameof(ShowDetachPst));
    OnPropertyChanged(nameof(EmptyFolderLabel));
  }
}
