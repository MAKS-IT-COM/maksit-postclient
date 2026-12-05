using Avalonia.Controls;
using Avalonia.Threading;
using CoreDesktopNotes = MaksIT.Core.Desktop.ReleaseNotes;
using CoreWhatsNew = MaksIT.Core.UI.WhatsNew.WhatsNewWindow;
using CoreWhatsNewVm = MaksIT.Core.UI.WhatsNew.WhatsNewViewModel;
using AppReleaseNotes = MaksIT.PostClient.Shared.App.ReleaseNotes;


namespace MaksIT.PostClient.UI.Windows;

public static class WhatsNewWindow {
  /// <summary>
  /// Opens What's New without blocking the owner. Fire-and-forget on the UI thread.
  /// </summary>
  public static void ShowIfNeeded(Window owner, AppConfigurationService files) {
    ArgumentNullException.ThrowIfNull(owner);
    ArgumentNullException.ThrowIfNull(files);

    if (!Dispatcher.UIThread.CheckAccess()) {
      Dispatcher.UIThread.Post(() => ShowIfNeeded(owner, files));

      return;
    }

    var cfg = files.Current;
    var version = AppVersion.Display();

    if (string.IsNullOrWhiteSpace(version))
      return;

    if (!files.FileExisted) {
      Remember(files, version);

      return;
    }

    var notes = CoreDesktopNotes.AddedSince(
      AppReleaseNotes.Text(),
      cfg.WhatsNewSeenVersion,
      version);

    if (notes.Count == 0)
      return;

    // Always Show (never ShowDialog) so pairing / background work keep running.
    var model = new CoreWhatsNewVm(notes);
    var window = new CoreWhatsNew {
      DataContext = model,
      Icon = owner.Icon,
      WindowStartupLocation = WindowStartupLocation.CenterOwner
    };
    window.Closed += (_, _) => {
      if (model.DoNotShowAgain)
        Remember(files, version);
    };
    window.Show(owner);
  }

  private static void Remember(AppConfigurationService files, string version) {
    var cfg = files.Current;

    if (string.Equals(cfg.WhatsNewSeenVersion, version, StringComparison.Ordinal))
      return;

    cfg.WhatsNewSeenVersion = version;
    files.Save(cfg);
  }
}
