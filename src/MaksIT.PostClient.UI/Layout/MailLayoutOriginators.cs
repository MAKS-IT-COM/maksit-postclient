using System.Globalization;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Interactivity;
using MaksIT.PostClient.UI.ViewModels;


namespace MaksIT.PostClient.UI.Layout;


internal static class MailLayoutClamp {
  public const double ChromeReserve = 120;

  public static double ListHeight(double listHeight, double hostHeight) {
    const double splitter = 4;
    const double listMin = 120;
    const double readingMin = 160;

    if (hostHeight <= 0)
      return Math.Max(listMin, listHeight);

    var maxList = hostHeight - splitter - readingMin;
    if (maxList < listMin)
      return listMin;

    return Math.Clamp(listHeight, listMin, maxList);
  }

  /// <summary>
  /// Caps height only. Never invent or expand width to the window — that
  /// collapses Grid columns (folder/reading disappear; list looks centered).
  /// </summary>
  public static Size CapHeight(Size available, Control? relative) {
    var maxHeight = ContentViewportHeight(relative);
    var height = available.Height;

    if (double.IsInfinity(height) || height <= 0)
      height = maxHeight > 0 ? maxHeight : 640;
    else if (maxHeight > 0 && height > maxHeight + 2)
      height = maxHeight;

    return new Size(available.Width, height);
  }

  public static Size ContentViewport(Control? relative) {
    if (TopLevel.GetTopLevel(relative) is Window { ClientSize.Width: > 0, ClientSize.Height: > 0 } window)
      return new Size(
        window.ClientSize.Width,
        Math.Max(200, window.ClientSize.Height - ChromeReserve));

    if (relative is { Bounds.Width: > 0, Bounds.Height: > 0 })
      return relative.Bounds.Size;

    return default;
  }

  public static double ContentViewportHeight(Control? relative) =>
    ContentViewport(relative).Height;
}


internal sealed class MailGridOriginator : ILayoutOriginator {
  private readonly Grid _grid;
  private readonly Func<LayoutSettings> _layout;
  private MainViewModel? _hooked;
  private Window? _window;
  private bool _appliedOnce;
  private bool _syncing;
  private Size _lastHostSize;

  public MailGridOriginator(Grid grid, Func<LayoutSettings> layout) {
    _grid = grid;
    _layout = layout;
  }

  public bool DeferSave => false;

  public bool ApplyFirst => true;

  public void Attach(Action changed) {
    _ = changed;
    Hook(_grid.DataContext as MainViewModel);
    _grid.DataContextChanged += (_, _) => Hook(_grid.DataContext as MainViewModel);
    _grid.AttachedToVisualTree += (_, _) => HookWindow();
    _grid.DetachedFromVisualTree += (_, _) => UnhookWindow();
    HookWindow();
  }

  public void Apply(LayoutSettings layout) {
    _appliedOnce = true;
    var folderPane = Child(MailPaneRole.Folder);
    var folderSplitter = Child(MailPaneRole.FolderSplitter);
    var list = Child(MailPaneRole.List);
    var reading = Child(MailPaneRole.Reading);
    var stackedSplitter = Child(MailPaneRole.StackedSplitter);
    var wideSplitter = Child(MailPaneRole.WideSplitter);

    if (folderPane is null || folderSplitter is null || list is null || reading is null)
      return;

    layout.Normalize();
    var folder = layout.ResolvedFolderWidth();
    var wide = _grid.DataContext is MainViewModel { IsWideLayout: true };

    if (wide) {
      // List is * so it grows with the window; reading keeps a fixed width.
      var readingWidth = ClampReadingWidth(
        layout.ResolvedReadingWidth(),
        ResolveHostWidth(),
        folder);
      _grid.ColumnDefinitions = ColumnDefinitions.Parse(
        string.Create(CultureInfo.InvariantCulture, $"{folder:0.##},4,*,4,{readingWidth:0.##}"));
      _grid.ColumnDefinitions[0].MinWidth = 160;
      _grid.ColumnDefinitions[2].MinWidth = 220;
      _grid.ColumnDefinitions[4].MinWidth = 280;
      _grid.RowDefinitions = RowDefinitions.Parse("*");
      Grid.SetRowSpan(folderPane, 1);
      Grid.SetRowSpan(folderSplitter, 1);
      Grid.SetColumn(list, 2);
      Grid.SetRow(list, 0);

      if (stackedSplitter is not null)
        stackedSplitter.IsVisible = false;

      if (wideSplitter is not null)
        wideSplitter.IsVisible = true;

      Grid.SetColumn(reading, 4);
      Grid.SetRow(reading, 0);
      RememberHostSize();

      return;
    }

    _grid.ColumnDefinitions = ColumnDefinitions.Parse(
      string.Create(CultureInfo.InvariantCulture, $"{folder:0.##},4,*"));
    _grid.ColumnDefinitions[0].MinWidth = 160;
    _grid.ColumnDefinitions[2].MinWidth = 280;

    // Absolute list rows must fit the host. A saved ListHeight near the window
    // height (plus reading MinHeight) grows the shell past the client area, so
    // the folder pane (RowSpan 3) never shrinks and its ScrollViewer never scrolls.
    var hostHeight = ResolveHostHeight();
    if (layout.ListHeight >= 120) {
      var listHeight = MailLayoutClamp.ListHeight(layout.ResolvedListHeight(), hostHeight);
      _grid.RowDefinitions = RowDefinitions.Parse(
        string.Create(CultureInfo.InvariantCulture, $"{listHeight:0.##},4,*"));
    }
    else {
      _grid.RowDefinitions = RowDefinitions.Parse("*,4,1.15*");
    }

    _grid.RowDefinitions[0].MinHeight = 120;
    _grid.RowDefinitions[2].MinHeight = 160;
    Grid.SetRowSpan(folderPane, 3);
    Grid.SetRowSpan(folderSplitter, 3);
    Grid.SetColumn(list, 2);
    Grid.SetRow(list, 0);

    if (stackedSplitter is not null)
      stackedSplitter.IsVisible = true;

    if (wideSplitter is not null)
      wideSplitter.IsVisible = false;

    Grid.SetColumn(reading, 2);
    Grid.SetRow(reading, 2);
    RememberHostSize();
  }

  public void Capture(LayoutSettings layout) {
    CaptureFixed(layout);
  }

  private void Hook(MainViewModel? vm) {
    if (ReferenceEquals(_hooked, vm))
      return;

    if (_hooked is not null)
      _hooked.PropertyChanged -= OnViewModelPropertyChanged;

    _hooked = vm;

    if (_hooked is null)
      return;

    _hooked.PropertyChanged += OnViewModelPropertyChanged;

    if (!_appliedOnce)
      return;

    using (LayoutMemento.SuspendSave(_grid))
      Apply(_layout());
  }

  private void HookWindow() {
    var window = TopLevel.GetTopLevel(_grid) as Window;

    if (ReferenceEquals(_window, window))
      return;

    UnhookWindow();
    _window = window;

    if (_window is null)
      return;

    _window.Resized += OnWindowResized;
    _window.PropertyChanged += OnWindowPropertyChanged;
  }

  private void UnhookWindow() {
    if (_window is null)
      return;

    _window.Resized -= OnWindowResized;
    _window.PropertyChanged -= OnWindowPropertyChanged;
    _window = null;
  }

  private void OnWindowResized(object? sender, WindowResizedEventArgs e) =>
    SyncFlexibleBands();

  private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e) {
    if (e.Property == Window.WindowStateProperty)
      SyncFlexibleBands();
  }

  private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e) {
    if (e.PropertyName is not (nameof(MainViewModel.ReadingLayout) or nameof(MainViewModel.IsWideLayout)))
      return;

    using (LayoutMemento.SuspendSave(_grid))
      Apply(_layout());
  }

  private void SyncFlexibleBands() {
    if (!_appliedOnce || _syncing)
      return;

    // Prefer the window client size on resize - grid Bounds can still be the
    // pre-resize absolute row total and would re-clamp to a stale height.
    var host = _window?.ClientSize ?? default;
    if (host.Width <= 0 || host.Height <= 0)
      host = _grid.Bounds.Size;

    if (host.Width <= 0 || host.Height <= 0)
      return;

    // Shell sits under menu/toolbar/status; use content height for row clamp.
    var content = new Size(host.Width, Math.Max(200, host.Height - 120));
    if (NearlySame(content, _lastHostSize) && FlexibleBandsAreStar())
      return;

    _syncing = true;

    try {
      var layout = _layout();
      // Keep folder/list splitter sizes, but do not snapshot list height from a
      // stale oversized arrange - Apply reclamps against the new host.
      CaptureFixed(layout, captureListHeight: false);

      using (LayoutMemento.SuspendSave(_grid))
        Apply(layout);

      _lastHostSize = content;
      _grid.InvalidateMeasure();
      _grid.InvalidateArrange();
    }
    finally {
      _syncing = false;
    }
  }

  private void CaptureFixed(LayoutSettings layout, bool captureListHeight = true) {
    var folder = Child(MailPaneRole.Folder);
    var list = Child(MailPaneRole.List);
    var reading = Child(MailPaneRole.Reading);
    var wide = _grid.DataContext is MainViewModel { IsWideLayout: true };

    var hostWidth = ResolveHostWidth();
    if (folder is { Bounds.Width: > 0 }
        && (hostWidth <= 0 || folder.Bounds.Width < hostWidth * 0.7))
      layout.FolderWidth = folder.Bounds.Width;

    if (wide) {
      if (reading is { Bounds.Width: >= 280 }
          && (hostWidth <= 0 || reading.Bounds.Width < hostWidth * 0.7))
        layout.ReadingWidth = reading.Bounds.Width;

      return;
    }

    if (list is null)
      return;

    if (captureListHeight && list.Bounds.Height >= 120) {
      var host = ResolveHostHeight();
      layout.ListHeight = host > 0
        ? MailLayoutClamp.ListHeight(list.Bounds.Height, host)
        : Math.Min(list.Bounds.Height, 2000);
    }
  }

  private bool FlexibleBandsAreStar() {
    var wide = _grid.DataContext is MainViewModel { IsWideLayout: true };

    if (wide) {
      if (_grid.ColumnDefinitions.Count < 5)
        return false;

      // List column (2) is the flexible band in wide layout.
      return _grid.ColumnDefinitions[2].Width.IsStar;
    }

    if (_grid.ColumnDefinitions.Count < 3 || _grid.RowDefinitions.Count < 3)
      return false;

    return _grid.ColumnDefinitions[2].Width.IsStar && _grid.RowDefinitions[2].Height.IsStar;
  }

  private double ResolveHostWidth() {
    if (_grid.Bounds.Width > 0)
      return _grid.Bounds.Width;

    if (_window is { ClientSize.Width: > 0 })
      return _window.ClientSize.Width;

    return _lastHostSize.Width;
  }

  private static double ClampReadingWidth(double readingWidth, double hostWidth, double folderWidth) {
    const double splitters = 8;
    const double listMin = 220;
    const double readingMin = 280;

    if (hostWidth <= 0)
      return Math.Max(readingMin, readingWidth);

    var maxReading = hostWidth - folderWidth - splitters - listMin;
    if (maxReading < readingMin)
      return readingMin;

    return Math.Clamp(readingWidth, readingMin, maxReading);
  }

  private void RememberHostSize() {
    var size = ResolveContentHostSize();
    if (size.Width > 0 && size.Height > 0)
      _lastHostSize = size;
  }

  private double ResolveHostHeight() {
    var size = ResolveContentHostSize();
    return size.Height > 0 ? size.Height : 0;
  }

  private Size ResolveContentHostSize() {
    // Window client minus chrome is the authority on resize. Grid Bounds can
    // still reflect an oversized absolute list row from the previous arrange.
    if (_window is { ClientSize.Width: > 0, ClientSize.Height: > 0 }) {
      var contentHeight = Math.Max(200, _window.ClientSize.Height - 120);
      var width = _grid.Bounds.Width > 0 ? _grid.Bounds.Width : _window.ClientSize.Width;
      var height = _grid.Bounds.Height > 0 && _grid.Bounds.Height <= contentHeight + 2
        ? _grid.Bounds.Height
        : contentHeight;

      return new Size(width, height);
    }

    if (_grid.Bounds.Width > 0 && _grid.Bounds.Height > 0)
      return _grid.Bounds.Size;

    return _lastHostSize;
  }

  private static bool NearlySame(Size left, Size right) =>
    Math.Abs(left.Width - right.Width) < 0.5 && Math.Abs(left.Height - right.Height) < 0.5;

  private Control? Child(MailPaneRole role) {
    foreach (var child in _grid.Children) {
      if (child is Control control && LayoutMemento.GetPaneRole(control) == role)
        return control;
    }

    return null;
  }
}

internal sealed class ListPaneOriginator : ILayoutOriginator {
  private readonly Control _view;

  public ListPaneOriginator(Control view) => _view = view;

  public bool DeferSave => false;

  public void Attach(Action changed) {
    // SizeChanged only: LayoutUpdated fires on every message bind and was
    // capturing mid-layout Bounds that broke folder/reading columns.
    _view.SizeChanged += (_, _) => changed();
  }

  public void Apply(LayoutSettings layout) {
    if (_view.Parent is not Grid grid)
      return;

    if (IsWide()) {
      // Wide list column is *; MailGridOriginator owns the absolute reading width.
      return;
    }

    var row = Grid.GetRow(_view);

    if (row < 0 || row >= grid.RowDefinitions.Count)
      return;

    // Prefer window client height - grid Bounds can still be an oversized
    // absolute-row total from a corrupt ListHeight capture.
    var viewport = MailLayoutClamp.ContentViewport(_view);
    var hostHeight = viewport.Height > 0
      ? viewport.Height
      : grid.Bounds.Height > 0
        ? grid.Bounds.Height
        : 0;
    var listHeight = hostHeight > 0
      ? MailLayoutClamp.ListHeight(layout.ResolvedListHeight(), hostHeight)
      : layout.ResolvedListHeight();
    grid.RowDefinitions[row].Height = new GridLength(listHeight);
  }

  public void Capture(LayoutSettings layout) {
    if (IsWide()) {
      // Reading width is captured by MailGridOriginator from the reading pane.
      return;
    }

    var height = Measure(horizontal: false);

    if (height >= 120) {
      var host = MailLayoutClamp.ContentViewport(_view).Height;
      layout.ListHeight = host > 0
        ? MailLayoutClamp.ListHeight(height, host)
        : Math.Min(height, 2000);
    }
  }

  private bool IsWide() =>
    _view.DataContext is MainViewModel { IsWideLayout: true };

  private double Measure(bool horizontal) {
    if (_view.IsVisible) {
      var bound = horizontal ? _view.Bounds.Width : _view.Bounds.Height;

      if (bound > 0)
        return bound;
    }

    if (_view.Parent is not Grid grid)
      return 0;

    if (horizontal) {
      var column = Grid.GetColumn(_view);

      if (column < 0 || column >= grid.ColumnDefinitions.Count)
        return 0;

      var definition = grid.ColumnDefinitions[column];

      return definition.Width.IsAbsolute ? definition.Width.Value : 0;
    }

    var row = Grid.GetRow(_view);

    if (row < 0 || row >= grid.RowDefinitions.Count)
      return 0;

    var height = grid.RowDefinitions[row];

    return height.Height.IsAbsolute ? height.Height.Value : 0;
  }
}

internal sealed class MessageGridOriginator : ILayoutOriginator {
  private readonly DataGrid _grid;
  private readonly Func<LayoutSettings> _layout;
  private PendingColumnSort? _pending;
  private int _restoreSortPending;

  public MessageGridOriginator(DataGrid grid, Func<LayoutSettings> layout) {
    _grid = grid;
    _layout = layout;
  }

  public bool DeferSave => _restoreSortPending > 0;

  public void Attach(Action changed) {
    _grid.LayoutUpdated += (_, _) => TryApplyPendingSort();
    // Column width capture on SizeChanged only - not every row bind.
    _grid.SizeChanged += (_, _) => changed();
    _grid.Sorting += (_, e) => OnSorting(e, changed);
  }

  public void Apply(LayoutSettings layout) {
    ApplyColumnOrder(_grid, layout);
    ApplyColumnWidths(_grid, layout);
    ApplyColumnSort(layout);
  }

  public void Capture(LayoutSettings layout) {
    var widths = ReadColumnWidths(_grid);

    if (widths.Count > 0)
      layout.ColumnWidths = widths;

    var order = ReadColumnOrder(_grid);

    if (order.Count > 0)
      layout.ColumnOrder = order;
  }

  private void OnSorting(DataGridColumnEventArgs e, Action changed) {
    PersistSort(e.Column, changed);

    if (_grid.DataContext is not MainViewModel vm)
      return;

    var saved = _layout().ColumnSort;
    var header = saved?.Header ?? ColumnKey(e.Column) ?? "Date";
    var descending = saved is not null
      && string.Equals(saved.Direction, nameof(ListSortDirection.Descending), StringComparison.OrdinalIgnoreCase);
    vm.ApplyListSort(header, descending);

    if (vm.GroupConversations)
      e.Handled = true;
  }

  private void ApplyColumnSort(LayoutSettings layout) {
    var saved = layout.ColumnSort;

    if (saved is null || string.IsNullOrWhiteSpace(saved.Header)) {
      _pending = null;

      return;
    }

    if (!Enum.TryParse<ListSortDirection>(saved.Direction, true, out var direction))
      direction = ListSortDirection.Ascending;

    _pending = new PendingColumnSort(saved.Header, direction);
    Dispatcher.UIThread.Post(TryApplyPendingSort, DispatcherPriority.Loaded);
  }

  private void TryApplyPendingSort() {
    if (_pending is not { } pending)
      return;

    var column = FindColumn(_grid, pending.Header);

    if (column is null) {
      _pending = null;

      return;
    }

    if (!_grid.IsAttachedToVisualTree() || !_grid.IsEffectivelyVisible || column.ActualWidth <= 0)
      return;

    _pending = null;
    _restoreSortPending++;

    if (_grid.DataContext is MainViewModel vm) {
      vm.ApplyListSort(pending.Header, pending.Direction == ListSortDirection.Descending);

      if (!vm.GroupConversations)
        column.Sort(pending.Direction);
    }

    Dispatcher.UIThread.Post(() => {
      if (_restoreSortPending > 0)
        _restoreSortPending--;
    }, DispatcherPriority.Background);
  }

  private void PersistSort(DataGridColumn column, Action changed) {
    if (DeferSave)
      return;

    var header = ColumnKey(column);

    if (header is null)
      return;

    var layout = _layout();
    var previous = layout.ColumnSort;
    var direction = ListSortDirection.Ascending;

    if (previous is not null
        && string.Equals(previous.Header, header, StringComparison.Ordinal)
        && string.Equals(previous.Direction, nameof(ListSortDirection.Ascending), StringComparison.OrdinalIgnoreCase))
      direction = ListSortDirection.Descending;

    layout.ColumnSort = new SavedColumnSort {
      Header = header,
      Direction = direction.ToString()
    };
    changed();
  }

  private static void ApplyColumnOrder(DataGrid grid, LayoutSettings layout) {
    var saved = layout.ColumnOrder;

    if (saved is null || saved.Count == 0)
      return;

    var index = 0;

    foreach (var key in saved) {
      var column = FindColumn(grid, key);

      if (column is null)
        continue;

      if (column.DisplayIndex != index)
        column.DisplayIndex = index;

      index++;
    }
  }

  private static void ApplyColumnWidths(DataGrid grid, LayoutSettings layout) {
    var saved = layout.ColumnWidths;

    if (saved is null || saved.Count == 0)
      return;

    foreach (var column in grid.Columns) {
      var header = ColumnKey(column);

      if (header is null || !saved.TryGetValue(header, out var width) || width < 8)
        continue;

      column.Width = new DataGridLength(width, DataGridLengthUnitType.Pixel);
    }
  }

  private static DataGridColumn? FindColumn(DataGrid grid, string header) {
    foreach (var candidate in grid.Columns) {
      if (string.Equals(ColumnKey(candidate), header, StringComparison.Ordinal))
        return candidate;
    }

    return null;
  }

  private static Dictionary<string, double> ReadColumnWidths(DataGrid grid) {
    var widths = new Dictionary<string, double>(StringComparer.Ordinal);

    foreach (var column in grid.Columns) {
      var header = ColumnKey(column);
      var width = column.ActualWidth > 0 ? column.ActualWidth : column.Width.Value;

      if (header is null || width < 8)
        continue;

      widths[header] = width;
    }

    return widths;
  }

  private static List<string> ReadColumnOrder(DataGrid grid) {
    var order = new List<string>();

    foreach (var column in grid.Columns.OrderBy(item => item.DisplayIndex)) {
      var key = ColumnKey(column);

      if (key is null)
        continue;

      order.Add(key);
    }

    return order;
  }

  private static string? ColumnKey(DataGridColumn column) =>
    column.Tag as string ?? column.Header as string ?? column.Header?.ToString();

  private sealed record PendingColumnSort(string Header, ListSortDirection Direction);
}

internal sealed class FolderTreeOriginator : ILayoutOriginator {
  private readonly TreeView _tree;
  private readonly AppConfigurationService _configuration;

  public FolderTreeOriginator(TreeView tree, AppConfigurationService configuration) {
    _tree = tree;
    _configuration = configuration;
  }

  public bool DeferSave => false;

  public void Attach(Action changed) {
    _tree.AddHandler(TreeViewItem.ExpandedEvent, (_, _) => changed(), RoutingStrategies.Bubble);
    _tree.AddHandler(TreeViewItem.CollapsedEvent, (_, _) => changed(), RoutingStrategies.Bubble);
  }

  public void Apply(LayoutSettings layout) {
    if (_tree.DataContext is not MainViewModel vm)
      return;

    ApplyExpanded(vm.FolderTree, layout);
  }

  public void Capture(LayoutSettings layout) {
    if (_tree.DataContext is not MainViewModel vm)
      return;

    layout.CollapsedFolders = CaptureCollapsed(vm, layout);
  }

  private List<string> CaptureCollapsed(MainViewModel vm, LayoutSettings layout) {
    var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    var loaded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    var collapsed = new List<string>();
    Walk(vm.FolderTree);

    var mailboxes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    foreach (var box in _configuration.Current.Mailboxes)
      mailboxes.Add(box.Id);

    foreach (var key in layout.CollapsedFolders) {
      if (string.IsNullOrWhiteSpace(key) || present.Contains(key))
        continue;

      var mailboxId = MailboxIdOf(key);

      if (!mailboxes.Contains(mailboxId) || loaded.Contains(mailboxId))
        continue;

      collapsed.Add(key);
    }

    return collapsed;

    void Walk(IEnumerable<FolderNodeViewModel> nodes) {
      foreach (var node in nodes) {
        var key = LayoutSettings.FolderTreeKey(node.Mailbox?.Id, node.Folder?.FullName);

        if (key.Length > 0) {
          present.Add(key);

          if (!node.IsExpanded)
            collapsed.Add(key);
        }

        if (node.IsAccount && node.Children.Count > 0 && node.Mailbox is { } box)
          loaded.Add(box.Id);

        Walk(node.Children);
      }
    }
  }

  private static void ApplyExpanded(IEnumerable<FolderNodeViewModel> nodes, LayoutSettings layout) {
    foreach (var node in nodes) {
      var expanded = layout.IsFolderExpanded(node.Mailbox?.Id, node.Folder?.FullName);

      if (node.IsExpanded != expanded)
        node.IsExpanded = expanded;

      ApplyExpanded(node.Children, layout);
    }
  }

  private static string MailboxIdOf(string key) {
    var at = key.IndexOf('\t');

    return at < 0 ? key : key[..at];
  }
}

internal sealed class FilterOriginator : ILayoutOriginator {
  private readonly TextBox _box;

  public FilterOriginator(TextBox box) => _box = box;

  public bool DeferSave => false;

  public void Attach(Action changed) {
    _box.PropertyChanged += (_, e) => {
      if (e.Property.Name == nameof(TextBox.Text))
        changed();
    };
  }

  public void Apply(LayoutSettings layout) {
    if (_box.DataContext is not MainViewModel vm)
      return;

    var filter = layout.MessageFilter ?? "";

    if (!string.Equals(vm.MessageFilter, filter, StringComparison.Ordinal))
      vm.MessageFilter = filter;
  }

  public void Capture(LayoutSettings layout) {
    if (_box.DataContext is not MainViewModel vm)
      return;

    layout.MessageFilter = vm.MessageFilter ?? "";
  }
}
