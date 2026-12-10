using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Zeitlind.Runtime;

namespace Zeitlind.Desktop;

public partial class MainWindow
{
    private CancellationTokenSource? _operationCancellation;
    private AchievementCapture? _capture;
    private string? _resultDirectory;
    private bool _closeAfterOperation;

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: GameCard { ExecutablePath: { } path } })
        {
            await CaptureAsync(path);
        }
    }

    private async void ManualExport_Click(object sender, RoutedEventArgs e)
    {
        if (_manualExecutable is { } path)
        {
            await CaptureAsync(path);
        }
    }

    private async Task CaptureAsync(string executablePath)
    {
        if (_operationCancellation is not null || _capture is not null)
        {
            return;
        }
        _resultDirectory = null;
        OpenResultButton.Visibility = Visibility.Collapsed;
        using var cancellation = BeginOperation();
        SetStatus("正在准备", "正在检查游戏安装与运行状态…");
        var startedAt = Stopwatch.GetTimestamp();
        var elapsedTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        elapsedTimer.Tick += (_, _) =>
            ElapsedText.Text = $"已等待 {(int)Stopwatch.GetElapsedTime(startedAt).TotalSeconds} 秒";
        ElapsedText.Text = "已等待 0 秒";
        ElapsedText.Visibility = Visibility.Visible;
        elapsedTimer.Start();
        var progress = new Progress<ExportProgress>(update =>
        {
            // Queued dispatcher updates must not overwrite cancellation or a finished result.
            if (_operationCancellation == cancellation && !cancellation.IsCancellationRequested)
            {
                SetStatus("正在导出", update.Message);
                if (update.Stage is ExportStage.ConfirmingAccount or ExportStage.ClosingGame)
                {
                    CancelButton.Content = "结束等待";
                }
            }
        });
        try
        {
            _capture = await Task.Run(
                () =>
                    ExportService.CaptureAsync(
                        ExportService.ResolveInstallation(executablePath),
                        progress,
                        cancellation.Token
                    ),
                cancellation.Token
            );
            FormatSelector.ItemsSource = _capture.Formats;
            FormatSelector.SelectedIndex = 0;
            SavePanel.Visibility = Visibility.Visible;
            var uid = _capture.Uid?.ToString() ?? "未确认（下方列出本次可保存的格式）";
            SetStatus(
                "成就读取完成",
                $"{_capture.GameName} · UID {uid}\n共 {_capture.RecordCount} 条成就，已完成 {_capture.CompletedCount} 条。请选择格式并保存。"
            );
            SavePanel.BringIntoView();
        }
        catch (OperationCanceledException)
        {
            SetStatus("已取消", "本次采集已结束，临时资源已清理，没有写入成就文件。");
        }
        catch (Exception exception)
        {
            ShowError("导出失败", exception);
        }
        finally
        {
            elapsedTimer.Stop();
            ElapsedText.Visibility = Visibility.Collapsed;
            FinishOperation();
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (
            _operationCancellation is not null
            || _capture is not { } capture
            || FormatSelector.SelectedItem is not ExportFormatOption option
        )
        {
            return;
        }
        using var cancellation = BeginOperation();
        SetStatus("正在保存", "正在写入成就文件…");
        try
        {
            var directory = Path.Combine(App.ExecutableDirectory, "Exports");
            var result = await Task.Run(() => capture.SaveAsync(option, directory, cancellation.Token));
            _resultDirectory = Path.GetDirectoryName(result.Path);
            OpenResultButton.Visibility = Visibility.Visible;
            SetStatus("导出完成", $"{capture.GameName} · {result.DisplayName}\n{result.Summary}\n{result.Path}");
        }
        catch (OperationCanceledException)
        {
            SetStatus("保存已取消", "成就数据仍保留在本窗口，可以重新保存。");
        }
        catch (Exception exception)
        {
            ShowError("保存失败 · 可以重试", exception);
        }
        finally
        {
            FinishOperation();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => CancelOperation();

    private void CancelOperation()
    {
        _operationCancellation?.Cancel();
        CancelButton.IsEnabled = false;
        SetStatus("正在结束操作", "正在清理本次操作的临时资源，请稍候…");
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_operationCancellation is null)
        {
            e.Cancel = !ConfirmDiscardUnsavedCapture();
            return;
        }
        e.Cancel = true;
        _closeAfterOperation = true;
        CancelOperation();
    }

    private CancellationTokenSource BeginOperation()
    {
        var cancellation = new CancellationTokenSource();
        _operationCancellation = cancellation;
        CancelButton.Content = "取消";
        SetBusy(true);
        return cancellation;
    }

    private void FinishOperation()
    {
        _operationCancellation = null;
        SetBusy(false);
        if (_closeAfterOperation)
        {
            _closeAfterOperation = false;
            Close();
        }
    }

    private void SetBusy(bool busy)
    {
        GameActions.IsEnabled = !busy && _capture is null;
        SavePanel.IsEnabled = !busy;
        CancelButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.IsEnabled = busy;
        ExportProgressBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (_operationCancellation is not null || !ConfirmDiscardUnsavedCapture())
        {
            return;
        }
        _capture = null;
        _resultDirectory = null;
        SavePanel.Visibility = Visibility.Collapsed;
        SetBusy(false);
        if (RefreshGames())
        {
            SetStatus("准备就绪", "选择游戏，开始下一次成就导出。");
        }
        GameActions.BringIntoView();
    }

    private bool ConfirmDiscardUnsavedCapture()
    {
        return _capture is null
            || _resultDirectory is not null
            || MessageBox.Show(
                this,
                "本次读取的成就尚未保存，离开后需要重新读取。\n\n确定放弃本次结果吗？",
                "尚未保存",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No
            ) == MessageBoxResult.Yes;
    }

    private void OpenResult_Click(object sender, RoutedEventArgs e)
    {
        if (_resultDirectory is not { } directory)
        {
            return;
        }
        try
        {
            using var process = Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            ShowError("无法打开输出目录", exception);
        }
    }
}
