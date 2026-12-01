using Zeitlind.Runtime;
using Zeitlind.Runtime.Games;
using Zeitlind.Runtime.Infrastructure;

namespace Zeitlind.App;

internal static class ExportSelectionFlow
{
    public static ExportFormatOption Select(IGameModule module, CancellationToken cancellationToken)
    {
        if (Console.IsInputRedirected)
        {
            ApplicationLog.WriteInfo("标准输入不可交互，默认导出 Zeitlind 成就数据备份");
            return ExportFormats.Backup;
        }

        Console.WriteLine();
        ApplicationLog.WriteInfo($"请选择 {module.Descriptor.DisplayName} 导出格式（↑/↓ 选择，Enter 确认）：");
        var options = ExportFormats.For(module);
        var labels = options.Select(static option => option.Label).ToArray();
        var selected = ConsoleSelectionMenu.Read(labels, 0, cancellationToken);
        var option = options[selected];
        ApplicationLog.WriteInfo($"已选择：{option.Label}");
        WarnIfExperimental(option);
        return option;
    }

    public static ExportFormatOption? SelectConfigured(IGameModule module, ExportTarget target)
    {
        var options = ExportFormats.For(module);
        var formatName = ApplicationOptions.ToCliValue(target);
        var option = options.FirstOrDefault(option => option.Target == target);
        if (option is null)
        {
            var supported = string.Join("、", options.Select(option => ApplicationOptions.ToCliValue(option.Target)));
            ApplicationLog.WriteError(
                $"{module.Descriptor.DisplayName}不支持 --format {formatName}，请使用 {supported}"
            );
            return null;
        }

        ApplicationLog.WriteInfo($"导出格式来源：命令行 --format {formatName}");
        WarnIfExperimental(option);
        return option;
    }

    private static void WarnIfExperimental(ExportFormatOption option)
    {
        if (option.IsExperimental)
        {
            ApplicationLog.WriteWarning("提示：现行正式 UIAF 尚未定义 v1.2；Zeitlind 目前导出为实验性支持");
            ApplicationLog.WriteWarning("可查看 https://github.com/orgs/UIGF-org/discussions/18 以获取更多信息");
        }
    }
}
