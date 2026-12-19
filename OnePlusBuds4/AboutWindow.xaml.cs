using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Navigation;

namespace OnePlusBuds4;

public partial class AboutWindow : Window
{
    private UpdateChecker.UpdateInfo? _pendingUpdate;

    public AboutWindow()
    {
        InitializeComponent();
        VersionText.Text = "v" + UpdateChecker.CurrentVersion;
        if (UpdateChecker.IsConfigured)
            UpdateSection.Visibility = Visibility.Visible;
        if (Loc.Ru) Loc.Apply(this);
        SourceInitialized += (_, _) => MainWindow.EnableDarkMode(this);
        StartupCheck.IsChecked = MainWindow.IsRunOnStartupEnabled();
    }

    private async void OnCheckUpdatesClick(object sender, RoutedEventArgs e)
    {
        if (_pendingUpdate != null)
        {
            UpdateChecker.OpenUrl(_pendingUpdate.DownloadUrl ?? _pendingUpdate.ReleaseUrl);
            return;
        }
        CheckUpdatesBtn.IsEnabled = false;
        UpdateStatusText.Text = Loc.T("Checking…");
        UpdateStatusText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x9A, 0xA0, 0xB0));
        UpdateStatusText.Visibility = Visibility.Visible;
        try
        {
            var info = await UpdateChecker.CheckLatestAsync(manual: true);
            if (info != null)
            {
                _pendingUpdate = info;
                CheckUpdatesBtn.Content = $"{Loc.T("Download update")} (v{info.Version})";
                UpdateStatusText.Text = $"{Loc.T("Update available")}: v{info.Version}";
                UpdateStatusText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x4C, 0xC9, 0x5A));
            }
            else
            {
                UpdateStatusText.Text = $"v{UpdateChecker.CurrentVersion} · {Loc.T("Up to date")}";
                UpdateStatusText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x4C, 0xC9, 0x5A));
            }
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = ex.Message;
            UpdateStatusText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xD8, 0xC2, 0x4A));
        }
        finally
        {
            CheckUpdatesBtn.IsEnabled = true;
        }
    }

    private void OnStartupCheckClick(object sender, RoutedEventArgs e)
    {
        bool enable = StartupCheck.IsChecked == true;
        MainWindow.SetRunOnStartup(enable);
        (Owner as MainWindow)?.UpdateStartupCheckState();
    }

    private void OnDrag(object sender, System.Windows.Input.MouseButtonEventArgs e) => DragMove();
    private void OnClose(object sender, RoutedEventArgs e) => Close();
    private void OnNavigate(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }
}
