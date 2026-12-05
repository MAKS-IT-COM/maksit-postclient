using System.ComponentModel;
using Avalonia;
using Avalonia.Input;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Interactivity;
using MaksIT.PostClient.UI.Layout;
using MaksIT.PostClient.UI.ViewModels;


namespace MaksIT.PostClient.UI.Views.Mail;


public partial class MessageListView : UserControl {
  private MessageListViewModel? _list;
  private Point _dragOrigin;
  private MessageRowViewModel? _dragRow;
  private PointerPressedEventArgs? _dragPress;
  private bool _dragging;
  private bool _syncingSelection;
  private bool _constrainingHost;
  private double _lastHostHeight;

  public MessageListView() {
    InitializeComponent();
    MessagesGrid.AddHandler(
      InputElement.PointerPressedEvent,
      OnPointerPressed,
      RoutingStrategies.Tunnel,
      true);
    // Track move on the pane too: leaving the grid must still start DoDragDrop.
    AddHandler(
      InputElement.PointerMovedEvent,
      OnPointerMoved,
      RoutingStrategies.Tunnel | RoutingStrategies.Bubble,
      true);
    MessagesGrid.AddHandler(
      InputElement.PointerMovedEvent,
      OnPointerMoved,
      RoutingStrategies.Tunnel | RoutingStrategies.Bubble,
      true);
    MessagesGrid.AddHandler(
      InputElement.PointerReleasedEvent,
      OnPointerReleased,
      RoutingStrategies.Bubble,
      true);
    MessagesGrid.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    DataContextChanged += (_, _) => Hook(DataContext as MessageListViewModel);
    SizeChanged += (_, _) => ConstrainMessagesHost();
    LayoutUpdated += (_, _) => ConstrainMessagesHost();
    Loaded += (_, _) => ConstrainMessagesHost();
    Hook(DataContext as MessageListViewModel);
  }

  protected override Size MeasureOverride(Size availableSize) {
    var limit = MailLayoutClamp.CapHeight(availableSize, this);
    var measured = base.MeasureOverride(limit);
    var width = double.IsInfinity(availableSize.Width) ? measured.Width : availableSize.Width;
    var height = double.IsInfinity(availableSize.Height) || availableSize.Height <= 0
      ? limit.Height
      : Math.Min(availableSize.Height, limit.Height);

    return new Size(width, height);
  }

  private void ConstrainMessagesHost() {
    if (_constrainingHost || MessagesHost is null || Bounds.Height <= 0)
      return;

    // Explicit host height so DataGrid gets a finite viewport while rows bind.
    var filterHeight = FilterBar?.Bounds.Height ?? 0;
    var height = Math.Floor(Bounds.Height - filterHeight);
    if (height < 40 || Math.Abs(_lastHostHeight - height) < 0.5)
      return;

    _constrainingHost = true;

    try {
      _lastHostHeight = height;
      MessagesHost.MaxHeight = height;
      MessagesHost.Height = height;
    }
    finally {
      _constrainingHost = false;
    }
  }

  private MainViewModel? Shell =>
    _list?.Shell;

  private void Hook(MessageListViewModel? list) {
    if (ReferenceEquals(_list, list))
      return;

    if (_list is not null) {
      _list.Shell.PropertyChanged -= OnModelPropertyChanged;
      _list.MessageListSelectionRestoreRequested -= RestoreSelection;
    }

    _list = list;

    if (_list is null)
      return;

    _list.Shell.PropertyChanged += OnModelPropertyChanged;
    _list.MessageListSelectionRestoreRequested += RestoreSelection;
    ApplyColumnHeaders();
  }

  private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e) {
    if (e.PropertyName is nameof(MainViewModel.Copy)
        or nameof(MainViewModel.UseDeliveryColumn)
        or nameof(MainViewModel.UseTypeColumn))
      ApplyColumnHeaders();
  }

  private void ApplyColumnHeaders() {
    if (_list is null)
      return;

    var copy = _list.Copy;

    foreach (var column in MessagesGrid.Columns) {
      column.Header = (column.Tag as string) switch {
        "Unread" => HeaderGlyph("●", copy.Unread),
        "Spam" => HeaderGlyph("⚠", copy.MarkSpam),
        "SpamHint" => HeaderGlyph("?", copy.SpamHint),
        "Flag" => HeaderGlyph("★", copy.Flag),
        "Priority" => HeaderGlyph("!", copy.Priority),
        "Attachments" => HeaderGlyph("📎", copy.Attachments),
        "Delivery" => HeaderGlyph("✓", copy.Delivery),
        "Type" => copy.Type,
        "From" => copy.From,
        "Label" => copy.Label,
        "Subject" => copy.Subject,
        "Date" => copy.Date,
        "Size" => copy.Size,
        _ => column.Header
      };
      column.IsVisible = (column.Tag as string) switch {
        "Delivery" => _list.UseDeliveryColumn,
        "Type" => _list.UseTypeColumn,
        _ => true
      };
    }
  }

  private static TextBlock HeaderGlyph(string glyph, string tip) {
    var block = new TextBlock {
      Text = glyph,
      HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
      VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
    };
    ToolTip.SetTip(block, tip);

    return block;
  }

  private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e) {
    if (_syncingSelection || _list is { IsSyncingMessageList: true })
      return;

    SyncSelectionFromGrid();
  }

  private void RestoreSelection() {
    if (_list is null)
      return;

    _syncingSelection = true;

    try {
      MessagesGrid.SelectedItems.Clear();

      foreach (var row in _list.VisibleSelectedMessages())
        MessagesGrid.SelectedItems.Add(row);
    }
    finally {
      _syncingSelection = false;
    }
  }

  private void SyncSelectionFromGrid() {
    if (_list is null)
      return;

    _list.SetSelectedMessages(LiveGridRows());
  }

  private List<MessageRowViewModel> LiveGridRows() {
    if (_list is null)
      return [];

    var keys = MessagesGrid.SelectedItems.OfType<MessageRowViewModel>().Select(row => row.Key);

    return MailMessageList.Resolve(keys, _list.VisibleMessages, row => row.Key).ToList();
  }

  private void OnPointerReleased(object? sender, PointerReleasedEventArgs e) {
    if (_dragging || _syncingSelection || _list is { IsSyncingMessageList: true })
      return;

    SyncSelectionFromGrid();
  }

  private void OnToggleFlagClick(object? sender, RoutedEventArgs e) {
    if (_list is not null && sender is Button { DataContext: MessageRowViewModel row })
      _list.ToggleFlagCommand.Execute(row);
  }

  private void OnDoubleTapped(object? sender, TappedEventArgs e) {
    if (e.Source is Button)
      return;

    var row = RowAt(e.Source);

    if (_list is not null && row is not null)
      _list.OpenMessageWindowCommand.Execute(row);
  }

  private void OnPointerPressed(object? sender, PointerPressedEventArgs e) {
    _dragging = false;
    _dragRow = null;
    _dragPress = null;

    if (e.Source is Button)
      return;

    if (_list is null)
      return;

    if (MailDrag.HasSelectionModifier(e.KeyModifiers))
      return;

    if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
      return;

    var row = RowAt(e.Source);

    if (row is null
        || string.IsNullOrWhiteSpace(row.MailboxId)
        || string.IsNullOrWhiteSpace(row.Header.Folder)
        || row.Header.Folder.Equals(FolderNodeViewModel.AllEmailsId, StringComparison.OrdinalIgnoreCase))
      return;

    _dragOrigin = e.GetPosition(this);
    _dragRow = row;
    _dragPress = e;
  }

  private async void OnPointerMoved(object? sender, PointerEventArgs e) {
    if (_dragRow is null || _dragging || _dragPress is null)
      return;

    if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) {
      _dragRow = null;
      _dragPress = null;

      return;
    }

    var point = e.GetPosition(this);

    if (Math.Abs(point.X - _dragOrigin.X) < 8 && Math.Abs(point.Y - _dragOrigin.Y) < 8)
      return;

    if (_list is null) {
      _dragRow = null;
      _dragPress = null;

      return;
    }

    var mailboxId = _dragRow.MailboxId;
    var folder = _dragRow.Header.Folder;

    if (string.IsNullOrWhiteSpace(mailboxId)
        || string.IsNullOrWhiteSpace(folder)
        || folder.Equals(FolderNodeViewModel.AllEmailsId, StringComparison.OrdinalIgnoreCase)) {
      _dragRow = null;
      _dragPress = null;

      return;
    }

    _dragging = true;
    var ids = _list.DragMessageIds(_dragRow);

    if (ids.Count == 0) {
      _dragging = false;
      _dragRow = null;
      _dragPress = null;

      return;
    }

    var transfer = new DataTransfer();
    transfer.Add(DataTransferItem.Create(
      MailDrag.Messages,
      MailDragPayload.PackMessages(mailboxId, folder, ids)));

    try {
      await DragDrop.DoDragDropAsync(_dragPress, transfer, DragDropEffects.Move | DragDropEffects.Copy);
    }
    finally {
      _dragging = false;
      _dragRow = null;
      _dragPress = null;
      SyncSelectionFromGrid();
      MessagesGrid.Focus();
    }
  }

  private void OnContextRequested(object? sender, ContextRequestedEventArgs e) {
    if (_list is null)
      return;

    var row = RowAt(e.Source);

    if (row is null)
      return;

    var live = LiveGridRows();

    if (live.Any(item => item.Key == row.Key))
      _list.SetSelectedMessages(live);
    else
      _list.SetSelectedMessages([row]);

    RestoreSelection();
  }

  private void OnMenuOpening(object? sender, EventArgs e) {
    if (sender is not MenuFlyout flyout || _list is null)
      return;

    var live = LiveGridRows();

    if (live.Count > 0)
      _list.SetSelectedMessages(live);
    else {
      _list.SetSelectedMessages(_list.VisibleSelectedMessages());
      RestoreSelection();
    }

    _list.RefreshMessageMenu();
    MenuItem? move = null;

    foreach (var item in flyout.Items) {
      if (item is MenuItem menu && string.Equals(menu.Header as string, _list.Copy.MoveTo, StringComparison.Ordinal))
        move = menu;
    }

    if (move is null)
      return;

    move.Items.Clear();

    foreach (var folder in _list.Folders) {
      move.Items.Add(new MenuItem {
        Header = folder.Line,
        Command = _list.MoveToFolderCommand,
        CommandParameter = folder
      });
    }
  }

  private void OnKeyDown(object? sender, KeyEventArgs e) {
    if (e.Handled || e.Key != Key.Delete || IsTextInput())
      return;

    if (_list is null || !_list.DeleteMessagesCommand.CanExecute(null))
      return;

    _list.DeleteMessagesCommand.Execute(null);
    e.Handled = true;
  }

  private bool IsTextInput() {
    var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();

    for (var current = focused as Visual; current is not null; current = current.GetVisualParent()) {
      if (current is TextBox or ComboBox)
        return true;
    }

    return false;
  }

  private static MessageRowViewModel? RowAt(object? source) {
    for (var current = source as Visual; current is not null; current = current.GetVisualParent()) {
      if (current is Control { DataContext: MessageRowViewModel row })
        return row;
    }

    return null;
  }
}
