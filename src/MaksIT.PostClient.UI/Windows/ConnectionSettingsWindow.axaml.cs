using Avalonia.Controls;
using Avalonia.Interactivity;
using MaksIT.PostClient.UI.ViewModels;


namespace MaksIT.PostClient.UI.Windows;


public partial class ConnectionSettingsWindow : Window {
  public ConnectionSettingsWindow() {
    InitializeComponent();
    Opened += OnOpened;
  }

  private void OnOpened(object? sender, EventArgs e) {
    if (DataContext is ConnectionSettingsViewModel vm)
      _ = vm.CheckReachabilityCommand.ExecuteAsync(null);
  }

  private void OnCloseClick(object? sender, RoutedEventArgs e) =>
    Close();
}
