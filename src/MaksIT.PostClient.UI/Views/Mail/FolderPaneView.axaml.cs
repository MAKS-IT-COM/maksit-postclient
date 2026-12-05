using Avalonia;
using Avalonia.Input;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Interactivity;
using MaksIT.PostClient.UI.Layout;
using MaksIT.PostClient.UI.Mail;
using MaksIT.PostClient.UI.ViewModels;


namespace MaksIT.PostClient.UI.Views.Mail;


public partial class FolderPaneView : UserControl {
  private FolderPaneViewModel? _pane;
  private Point _dragOrigin;
  private FolderNodeViewModel? _dragFolder;
  private PointerPressedEventArgs? _dragPress;
  private bool _dragging;
  private bool _syncingSelection;
  private bool _messageDropActive;
  private bool _constrainingHost;
  private double _lastHostHeight;

  public FolderPaneView() {
    InitializeComponent();
    FolderTree.AddHandler(
      InputElement.PointerPressedEvent,
      OnPointerPressed,
      RoutingStrategies.Tunnel | RoutingStrategies.Bubble,
      true);
    FolderTree.AddHandler(
      InputElement.PointerMovedEvent,
      OnPointerMoved,
      RoutingStrategies.Tunnel | RoutingStrategies.Bubble,
      true);
    FolderTree.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    FolderTree.AddHandler(DragDrop.DragLeaveEvent, OnDragLeave, RoutingStrategies.Bubble);
    DataContextChanged += (_, _) => Hook(DataContext as FolderPaneViewModel);
    Loaded += (_, _) => {
      ConstrainFolderTreeHost();
      RestoreSelection();
    };
    SizeChanged += (_, _) => ConstrainFolderTreeHost();
    LayoutUpdated += (_, _) => ConstrainFolderTreeHost();
    Hook(DataContext as FolderPaneViewModel);
  }

  protected override Size MeasureOverride(Size availableSize) {
    // Cap height so the folder ScrollViewer gets a window-sized viewport.
    // Keep the grid column width untouched (width clamp hid this pane).
    var limit = MailLayoutClamp.CapHeight(availableSize, this);
    var measured = base.MeasureOverride(limit);
    var width = double.IsInfinity(availableSize.Width) ? measured.Width : availableSize.Width;
    var height = double.IsInfinity(availableSize.Height) || availableSize.Height <= 0
      ? limit.Height
      : Math.Min(availableSize.Height, limit.Height);

    return new Size(width, height);
  }

  private void ConstrainFolderTreeHost() {
    if (_constrainingHost || FolderTreeHost is null || Bounds.Height <= 0)
      return;

    var header = FoldersHeader?.Bounds.Height ?? 0;
    var marginTop = FolderTreeScroll?.Margin.Top ?? 0;
    var marginBottom = FolderTreeScroll?.Margin.Bottom ?? 0;
    var height = Math.Floor(Bounds.Height - header - marginTop - marginBottom);
    if (height < 40 || Math.Abs(_lastHostHeight - height) < 0.5)
      return;

    _constrainingHost = true;

    try {
      _lastHostHeight = height;
      // MaxHeight keeps Stretch measure working; fixed Height fought the grid.
      FolderTreeHost.MaxHeight = height;
      if (FolderTreeScroll is not null)
        FolderTreeScroll.MaxHeight = height;
    }
    finally {
      _constrainingHost = false;
    }
  }

  private MainViewModel? Shell =>
    _pane?.Shell;

  private IMailSurfaceFacade? Surface =>
    _pane?.MailSurface;

  private void Hook(FolderPaneViewModel? pane) {
    if (ReferenceEquals(_pane, pane))
      return;

    if (_pane is not null)
      _pane.FolderTreeSelectionRestoreRequested -= RestoreSelection;

    _pane = pane;

    if (_pane is null)
      return;

    _pane.FolderTreeSelectionRestoreRequested += RestoreSelection;
  }

  private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e) {
    // Message drops must not switch the open folder - otherwise the list never
    // removes the moved rows (selection already jumped to the destination).
    if (_syncingSelection || _messageDropActive || _pane is null)
      return;

    _pane.SetSelectedFolders(
      FolderTree.SelectedItems.OfType<FolderNodeViewModel>(),
      FolderTree.SelectedItem as FolderNodeViewModel);
  }

  private void RestoreSelection() {
    if (_pane is null)
      return;

    var wanted = new List<FolderNodeViewModel>();
    foreach (var node in _pane.SelectedFolderNodes) {
      if (!wanted.Contains(node))
        wanted.Add(node);
    }

    if (_pane.SelectedFolderNode is not null && !wanted.Contains(_pane.SelectedFolderNode))
      wanted.Insert(0, _pane.SelectedFolderNode);

    var current = FolderTree.SelectedItems.OfType<FolderNodeViewModel>().ToList();
    if (current.Count == wanted.Count
        && current.Zip(wanted).All(pair => ReferenceEquals(pair.First, pair.Second)))
      return;

    _syncingSelection = true;

    try {
      FolderTree.SelectedItems.Clear();
      foreach (var node in wanted)
        FolderTree.SelectedItems.Add(node);
    }
    finally {
      _syncingSelection = false;
    }
  }

  private void OnContextRequested(object? sender, ContextRequestedEventArgs e) {
    if (_pane is null)
      return;

    var current = e.Source as Visual;

    while (current is not null) {
      if (current is Control { DataContext: FolderNodeViewModel node }) {
        if (!_pane.SelectedFolderNodes.Contains(node))
          _pane.SetSelectedFolders([node], node);
        else
          _pane.RefreshFolderMenu();

        RestoreSelection();

        return;
      }

      current = current.GetVisualParent();
    }
  }

  private void OnPointerPressed(object? sender, PointerPressedEventArgs e) {
    if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
      return;

    if (e.Source is Button)
      return;

    if (MailDrag.HasSelectionModifier(e.KeyModifiers))
      return;

    var node = NodeAt(e.Source);

    if (node?.Mailbox is null || node.Folder is null || node.IsAccount)
      return;

    if (!MailFolderRole.IsCustom(node.Folder.Name, node.Folder.FullName))
      return;

    _dragOrigin = e.GetPosition(this);
    _dragFolder = node;
    _dragPress = e;
  }

  private async void OnPointerMoved(object? sender, PointerEventArgs e) {
    if (_dragFolder is null || _dragging || _dragPress is null)
      return;

    if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) {
      _dragFolder = null;
      _dragPress = null;

      return;
    }

    var point = e.GetPosition(this);

    if (Math.Abs(point.X - _dragOrigin.X) < 8 && Math.Abs(point.Y - _dragOrigin.Y) < 8)
      return;

    if (_dragFolder.Mailbox is null || _dragFolder.Folder is null) {
      _dragFolder = null;
      _dragPress = null;

      return;
    }

    _dragging = true;
    var folders = Shell is { } shell
      ? shell.DragFolderNames(_dragFolder)
      : new List<string> { _dragFolder.Folder.FullName };

    if (folders.Count == 0) {
      _dragging = false;
      _dragFolder = null;
      _dragPress = null;

      return;
    }

    var transfer = new DataTransfer();
    transfer.Add(DataTransferItem.Create(
      MailDrag.Folders,
      MailDragPayload.PackFolders(_dragFolder.Mailbox.Id, folders)));

    try {
      await DragDrop.DoDragDropAsync(_dragPress, transfer, DragDropEffects.Move | DragDropEffects.Copy);
    }
    finally {
      _dragging = false;
      _dragFolder = null;
      _dragPress = null;
    }
  }

  private void OnDragOver(object? sender, DragEventArgs e) {
    if (e.DataTransfer?.Contains(MailDrag.Messages) == true)
      _messageDropActive = true;

    e.DragEffects = CanDrop(e, out _) ? DragDropEffects.Move : DragDropEffects.None;
    e.Handled = true;
  }

  private void OnDragLeave(object? sender, DragEventArgs e) {
    if (_messageDropActive) {
      _messageDropActive = false;
      RestoreSelection();
    }
  }

  private async void OnDrop(object? sender, DragEventArgs e) {
    e.Handled = true;

    if (Surface is null || Shell is null)
      return;

    var dest = DropNodeAt(e);

    if (dest?.Mailbox is null) {
      EndMessageDrop();
      return;
    }

    var data = e.DataTransfer;

    if (data is null) {
      EndMessageDrop();
      return;
    }

    try {
      if (data.Contains(MailDrag.Messages)) {
        var packed = data.TryGetValue(MailDrag.Messages);

        if (!MailDragPayload.TryUnpackMessages(packed, out var mailboxId, out var from, out var ids))
          return;

        if (!Surface.CanDropMessages(dest, mailboxId, from)) {
          if (dest.Mailbox.Id.Equals(mailboxId, StringComparison.OrdinalIgnoreCase)
              && dest.Folder is not null
              && dest.Folder.FullName.Equals(from, StringComparison.OrdinalIgnoreCase))
            Shell.Status = Shell.Copy.AlreadyInFolder;

          return;
        }

        // Keep the open folder; TreeView may have highlighted the drop target.
        RestoreSelection();
        await Surface.DropMessagesAsync(dest, mailboxId, from, ids);

        return;
      }

      if (data.Contains(MailDrag.Folders)) {
        var packed = data.TryGetValue(MailDrag.Folders);

        if (!MailDragPayload.TryUnpackFolders(packed, out var mailboxId, out var folders))
          return;

        var sources = folders.Select(folder => (mailboxId, folder)).ToList();

        if (sources.All(source => !Surface.CanDropFolder(dest, source.mailboxId, source.folder)))
          return;

        await Surface.DropFoldersAsync(dest, sources);
      }
    }
    finally {
      EndMessageDrop();
    }
  }

  private void EndMessageDrop() {
    if (!_messageDropActive)
      return;

    _messageDropActive = false;
    RestoreSelection();
  }

  private bool CanDrop(DragEventArgs e, out FolderNodeViewModel? dest) {
    dest = DropNodeAt(e);

    if (Surface is null || dest?.Mailbox is null || e.DataTransfer is null)
      return false;

    if (e.DataTransfer.Contains(MailDrag.Messages)) {
      var packed = e.DataTransfer.TryGetValue(MailDrag.Messages);

      return MailDragPayload.TryUnpackMessages(packed, out var mailboxId, out var from, out _)
        && Surface.CanDropMessages(dest, mailboxId, from);
    }

    if (e.DataTransfer.Contains(MailDrag.Folders)) {
      var packed = e.DataTransfer.TryGetValue(MailDrag.Folders);
      var node = dest;

      return MailDragPayload.TryUnpackFolders(packed, out var mailboxId, out var folders)
        && folders.Any(folder => Surface.CanDropFolder(node, mailboxId, folder));
    }

    return false;
  }

  private void OnKeyDown(object? sender, KeyEventArgs e) {
    if (e.Handled || e.Key != Key.Delete || IsTextInput())
      return;

    if (_pane is null || !_pane.DeleteCustomFolderCommand.CanExecute(null))
      return;

    _pane.DeleteCustomFolderCommand.Execute(null);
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

  private FolderNodeViewModel? DropNodeAt(DragEventArgs e) {
    var point = e.GetPosition(FolderTree);
    FolderNodeViewModel? folder = null;
    FolderNodeViewModel? account = null;
    var folderArea = double.PositiveInfinity;
    var accountArea = double.PositiveInfinity;

    foreach (var item in FolderTree.GetVisualDescendants().OfType<TreeViewItem>()) {
      if (!item.IsVisible || item.DataContext is not FolderNodeViewModel node || node.IsAllEmails)
        continue;

      if (item.TranslatePoint(new Point(0, 0), FolderTree) is not { } origin)
        continue;

      var rect = new Rect(origin, item.Bounds.Size);

      if (!rect.Contains(point))
        continue;

      var area = rect.Width * rect.Height;

      if (node.Folder is not null) {
        if (area >= folderArea)
          continue;

        folderArea = area;
        folder = node;

        continue;
      }

      if (area >= accountArea)
        continue;

      accountArea = area;
      account = node;
    }

    return folder
      ?? account
      ?? NodeAt(e.Source)
      ?? NodeAt(FolderTree.InputHitTest(point));
  }

  private static FolderNodeViewModel? NodeAt(object? source) {
    for (var current = source as Control; current is not null; current = current.Parent as Control) {
      if (current.DataContext is FolderNodeViewModel node)
        return node;
    }

    return null;
  }
}
