using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;


namespace MaksIT.PostClient.UI.ViewModels;


/// <summary>
/// Owns message-list surface state. Open/reload paint goes through OpenFolderSession via shell host.
/// </summary>
public sealed class MessageListViewModel : ObservableObject {
  private readonly MainViewModel _shell;

  public MessageListViewModel(MainViewModel shell) {
    _shell = shell ?? throw new ArgumentNullException(nameof(shell));
  }

  public MainViewModel Shell => _shell;

  public ObservableCollection<MessageRowViewModel> Messages { get; } = [];

  public ObservableCollection<MessageRowViewModel> VisibleMessages { get; } = [];

  public UiCopy Copy =>
    _shell.Copy;

  public string MessageFilter {
    get => _shell.MessageFilter;
    set => _shell.MessageFilter = value;
  }

  public bool HasMessageFilter =>
    _shell.HasMessageFilter;

  public string PracticeLabel {
    get => _shell.PracticeLabel;
    set => _shell.PracticeLabel = value;
  }

  public bool UseDeliveryColumn =>
    _shell.UseDeliveryColumn;

  public bool UseTypeColumn =>
    _shell.UseTypeColumn;

  public bool IsSyncingMessageList =>
    _shell.IsSyncingMessageList;

  public IRelayCommand ApplyPracticeLabelCommand =>
    _shell.ApplyPracticeLabelCommand;

  public IRelayCommand ClearMessageFilterCommand =>
    _shell.ClearMessageFilterCommand;

  public IRelayCommand DeleteMessagesCommand =>
    _shell.DeleteMessagesCommand;

  public IRelayCommand ToggleFlagCommand =>
    _shell.ToggleFlagCommand;

  public IRelayCommand OpenMessageWindowCommand =>
    _shell.OpenMessageWindowCommand;

  public IRelayCommand MoveToFolderCommand =>
    _shell.MoveToFolderCommand;

  public IRelayCommand ReplyCommand =>
    _shell.ReplyCommand;

  public IRelayCommand ReplyAllCommand =>
    _shell.ReplyAllCommand;

  public IRelayCommand ForwardCommand =>
    _shell.ForwardCommand;

  public IRelayCommand MarkReadCommand =>
    _shell.MarkReadCommand;

  public IRelayCommand MarkUnreadCommand =>
    _shell.MarkUnreadCommand;

  public IRelayCommand MarkSpamCommand =>
    _shell.MarkSpamCommand;

  public IRelayCommand MarkNotSpamCommand =>
    _shell.MarkNotSpamCommand;

  public IRelayCommand SetPriorityCommand =>
    _shell.SetPriorityCommand;

  public ObservableCollection<FolderRowViewModel> Folders =>
    _shell.Folders;

  public void SetSelectedMessages(IEnumerable<MessageRowViewModel> rows) =>
    _shell.SetSelectedMessages(rows);

  public IReadOnlyList<MessageRowViewModel> VisibleSelectedMessages() =>
    _shell.VisibleSelectedMessages();

  public IReadOnlyList<uint> DragMessageIds(MessageRowViewModel source) =>
    _shell.DragMessageIds(source);

  public void RefreshMessageMenu() =>
    _shell.RefreshMessageMenu();

  public event Action? MessageListSelectionRestoreRequested {
    add => _shell.MessageListSelectionRestoreRequested += value;
    remove => _shell.MessageListSelectionRestoreRequested -= value;
  }

  public void NotifyPresentation() {
    OnPropertyChanged(nameof(Copy));
    OnPropertyChanged(nameof(HasMessageFilter));
    OnPropertyChanged(nameof(UseDeliveryColumn));
    OnPropertyChanged(nameof(UseTypeColumn));
    OnPropertyChanged(nameof(MessageFilter));
    OnPropertyChanged(nameof(PracticeLabel));
  }
}
