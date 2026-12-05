using Avalonia;
using Avalonia.Controls;
using MaksIT.PostClient.UI.Layout;
using MaksIT.PostClient.UI.ViewModels;


namespace MaksIT.PostClient.UI.Views.Mail;


public partial class MailShellView : UserControl {
  public MailShellView() {
    InitializeComponent();
    DataContextChanged += (_, _) => BindPanes();
    Loaded += (_, _) => BindPanes();
  }

  protected override Size MeasureOverride(Size availableSize) {
    // Cap height only so star rows get a finite viewport. Do not touch width —
    // inventing a window-wide measure collapses folder/reading columns.
    var limit = MailLayoutClamp.CapHeight(availableSize, this);
    if (double.IsInfinity(limit.Width)) {
      var max = MailLayoutClamp.ContentViewport(this);
      if (max.Width > 0)
        limit = new Size(max.Width, limit.Height);
    }

    var measured = base.MeasureOverride(limit);
    var width = double.IsInfinity(availableSize.Width) ? measured.Width : availableSize.Width;
    var height = double.IsInfinity(availableSize.Height) || availableSize.Height <= 0
      ? limit.Height
      : Math.Min(availableSize.Height, limit.Height);

    return new Size(width, height);
  }

  private void BindPanes() {
    if (DataContext is not MainViewModel shell)
      return;
    FolderPane.DataContext = shell.FolderPane;
    MessageList.DataContext = shell.MessageList;
  }
}
