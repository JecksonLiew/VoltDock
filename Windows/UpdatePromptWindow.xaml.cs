using System.Windows;
using System.Windows.Media.Animation;
using VoltDock.Native;
using VoltDock.Services;

namespace VoltDock.Windows;

public partial class UpdatePromptWindow : Window
{
    private readonly UpdateManifest _manifest;
    private readonly UpdateService _updater;
    private readonly Action _exitApplication;
    private readonly Action _onDismiss;
    private CancellationTokenSource? _downloadCts;

    public UpdatePromptWindow(
        UpdateManifest manifest,
        UpdateService updater,
        Action exitApplication,
        Action onDismiss)
    {
        InitializeComponent();
        _manifest = manifest;
        _updater = updater;
        _exitApplication = exitApplication;
        _onDismiss = onDismiss;

        string sourceTag = manifest.IsCloudRelease
            ? Loc.Pick("云端一键更新", "Cloud 1-Click Update")
            : Loc.Pick("本地极速热更新", "Instant Hot-Update");

        VersionSubtitleText.Text = $"v{updater.InstalledVersion} → v{manifest.Version} · {sourceTag}";
        ReleaseNotesText.Text = string.IsNullOrWhiteSpace(manifest.Notes)
            ? Loc.Pick("包含最新外设协议支持与功能优化。", "Includes latest peripheral support and UI improvements.")
            : manifest.Notes.Trim();

        Loaded += (_, _) =>
        {
            var work = SystemParameters.WorkArea;
            Left = work.Right - ActualWidth - 10;
            Top = work.Bottom - ActualHeight - 10;

            Opacity = 0;
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DwmHelper.SetToolWindowStyle(this, noActivate: false);
    }

    private void LaterBtn_Click(object sender, RoutedEventArgs e)
    {
        _downloadCts?.Cancel();
        _onDismiss();
        Close();
    }

    private async void UpdateNowBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!_manifest.IsCloudRelease)
        {
            Close();
            _updater.LaunchLocalSelfUpdateAndExit(_exitApplication);
            return;
        }

        // Cloud GitHub Release: stream download with live progress bar, then swap & restart
        UpdateNowBtn.IsEnabled = false;
        LaterBtn.Content = Loc.Pick("取消下载", "Cancel");
        DownloadProgressPanel.Visibility = Visibility.Visible;
        DownloadStatusText.Text = Loc.Pick("正在连接 GitHub 下载新版本...", "Downloading from GitHub Releases...");

        _downloadCts = new CancellationTokenSource();
        var progress = new Progress<(double Percent, long DownloadedBytes, long TotalBytes)>(p =>
        {
            DownloadBar.Value = p.Percent;
            DownloadPctText.Text = $"{(int)Math.Round(p.Percent)}%";
            double mbDown = p.DownloadedBytes / (1024.0 * 1024.0);
            if (p.TotalBytes > 0)
            {
                double mbTotal = p.TotalBytes / (1024.0 * 1024.0);
                DownloadStatusText.Text = Loc.Pick(
                    $"正在下载 v{_manifest.Version}（{mbDown:0.1} / {mbTotal:0.1} MB）...",
                    $"Downloading v{_manifest.Version} ({mbDown:0.1} / {mbTotal:0.1} MB)...");
            }
            else
            {
                DownloadStatusText.Text = Loc.Pick(
                    $"正在下载 v{_manifest.Version}（{mbDown:0.1} MB）...",
                    $"Downloading v{_manifest.Version} ({mbDown:0.1} MB)...");
            }
        });

        bool ok = await _updater.DownloadAndApplyCloudUpdateAsync(_manifest, progress, _exitApplication, _downloadCts.Token);
        if (!ok && !_downloadCts.IsCancellationRequested)
        {
            UpdateNowBtn.IsEnabled = true;
            LaterBtn.SetResourceReference(ContentProperty, "Str_BtnLater");
            DownloadStatusText.Text = Loc.Pick(
                "下载失败，请检查网络连接后重试。",
                "Download failed. Please check your network and try again.");
        }
    }
}
