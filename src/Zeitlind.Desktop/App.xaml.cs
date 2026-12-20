using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Zeitlind.Runtime;
using Zeitlind.Runtime.Infrastructure;

namespace Zeitlind.Desktop;

public partial class App : Application
{
    internal static string ExecutableDirectory { get; } =
        Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;

    private ApplicationLog? _log;

    [ComImport, Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")]
    private class ShellWindows;

    internal static void OpenWithExplorer(string target)
    {
        // IShellWindows.Item expects a uint for SWC_DESKTOP. An int would select a window by index.
        const uint SwcDesktop = 8;
        dynamic windows = new ShellWindows();
        dynamic desktop = windows.Item(SwcDesktop) ?? throw new InvalidOperationException("无法连接到桌面资源管理器");
        desktop.Document.Application.ShellExecute(target, "", "", "open", 1);
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        _log = ApplicationLog.TryStart(ExecutableDirectory);
        DispatcherUnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception exception)
            {
                ApplicationLog.WriteException("未处理异常", exception);
            }
        };
        if (!ExportService.IsAdministrator())
        {
            MessageBox.Show(
                "请直接运行发布的 Zeitlind EXE，并允许管理员权限请求。",
                "Zeitlind",
                MessageBoxButton.OK,
                MessageBoxImage.Information
            );
            Shutdown(1);
            return;
        }

        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _log?.Dispose();
        base.OnExit(e);
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        ApplicationLog.WriteException("界面异常", e.Exception);
        MessageBox.Show(
            $"程序遇到错误，即将退出。\n{e.Exception.Message}",
            "Zeitlind",
            MessageBoxButton.OK,
            MessageBoxImage.Error
        );
        e.Handled = true;
        Shutdown(1);
    }
}
