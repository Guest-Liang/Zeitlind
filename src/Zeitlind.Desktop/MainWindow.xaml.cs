using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Zeitlind.Runtime;
using Zeitlind.Runtime.Infrastructure;

namespace Zeitlind.Desktop;

public partial class MainWindow : Window
{
    private string? _manualExecutable;
    private string? _lastError;

    public MainWindow()
    {
        InitializeComponent();
        var logo = new IconBitmapDecoder(
            new Uri("pack://application:,,,/Assets/Zeitlind.ico"),
            BitmapCreateOptions.PreservePixelFormat,
            BitmapCacheOption.OnLoad
        );
        Icon = logo.Frames[0];
        LogoBrush.ImageSource = logo.Frames[^1];
        VersionText.Text = $"v{ApplicationBuildInfo.Version}";
    }

    private void About_Click(object sender, RoutedEventArgs e) =>
        new AboutWindow(_lastError) { Owner = this }.ShowDialog();

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        RefreshGames();
        if (ApplicationLog.CurrentFilePath is null)
        {
            SetStatus("准备就绪 · 日志不可用", "程序目录不可写，无法创建运行日志。请选择游戏开始导出。", isError: true);
        }
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshGames(showStatus: true);

    private bool RefreshGames(bool showStatus = false)
    {
        if (_operationCancellation is not null)
        {
            return false;
        }
        try
        {
            var statuses = ExportService.DiscoverGames();
            GamesList.ItemsSource = statuses.Select(static status => new GameCard(status)).ToArray();
            var invalidPathCount = statuses.Count(static status => status.State == RegistryGameState.InvalidPath);
            var readFailedCount = statuses.Count(static status => status.State == RegistryGameState.ReadFailed);
            var hasIssues = invalidPathCount + readFailedCount != 0;
            if (showStatus || hasIssues)
            {
                var detectedCount = statuses.Count(static status => status.IsDetected);
                var missingCount = statuses.Count(static status => status.State == RegistryGameState.NotDetected);
                var parts = new List<string> { $"检测到 {detectedCount} / {statuses.Length} 款游戏" };
                if (missingCount != 0)
                {
                    parts.Add($"{missingCount} 款未检测到安装");
                }
                if (invalidPathCount != 0)
                {
                    parts.Add($"{invalidPathCount} 项路径无效");
                }
                if (readFailedCount != 0)
                {
                    parts.Add($"{readFailedCount} 项读取失败");
                }
                var hint = hasIssues
                    ? "请查看对应游戏卡片的原因，也可手动选择 EXE。"
                    : "未检测到的游戏可手动选择 EXE。";
                SetStatus(
                    hasIssues ? "注册表读取完成 · 请检查提示" : "注册表读取完成",
                    $"已重新读取注册表并更新游戏路径，{string.Join("，", parts)}。\n"
                        + $"{hint}更新时间：{DateTime.Now:HH:mm:ss}。",
                    isError: hasIssues
                );
            }
            return !hasIssues;
        }
        catch (Exception exception)
        {
            ShowError("读取注册表失败", exception);
            return false;
        }
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        if (_operationCancellation is not null || _capture is not null)
        {
            return;
        }
        try
        {
            var dialog = new OpenFileDialog
            {
                Title = "选择游戏本体：ZenlessZoneZero.exe / StarRail.exe / YuanShen.exe",
                Filter = "游戏本体 EXE|ZenlessZoneZero.exe;StarRail.exe;YuanShen.exe|可执行文件 (*.exe)|*.exe",
                CheckFileExists = true,
                CheckPathExists = true,
                Multiselect = false,
                DereferenceLinks = true,
            };
            var initialPath = _manualExecutable
                ?? (GamesList.ItemsSource as GameCard[])
                    ?.FirstOrDefault(static card => card.IsAvailable)
                    ?.ExecutablePath;
            if (initialPath is not null)
            {
                dialog.InitialDirectory = Path.GetDirectoryName(initialPath);
            }
            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            var selection = ExportService.ResolveInstallation(dialog.FileName);
            _manualExecutable = selection.ExecutablePath;
            ManualTitle.Text = selection.Module.Descriptor.DisplayName;
            ManualDetail.Text = selection.ExecutablePath;
            ManualExportButton.Visibility = Visibility.Visible;
            SetStatus(
                "游戏已选择",
                $"{selection.Module.Descriptor.DisplayName} · {selection.Version}，点击右侧“导出成就”开始。"
            );
        }
        catch (Exception exception)
        {
            ShowError("无法选择游戏", exception);
        }
    }

    private void ShowError(string title, Exception exception)
    {
        ApplicationLog.WriteException(title, exception);
        var logHint = ApplicationLog.CurrentFilePath is { } path ? $"\n详细信息：{path}" : "";
        SetStatus(title, exception.Message + logHint, isError: true);
    }

    private void SetStatus(string title, string detail, bool isError = false)
    {
        StatusTitle.Text = title;
        StatusTitle.Foreground = isError ? Brushes.Firebrick : (Brush)FindResource("TextBrush");
        StatusDetail.Text = detail;
        if (isError)
        {
            _lastError = $"{title}{Environment.NewLine}{detail}";
        }
    }
}
