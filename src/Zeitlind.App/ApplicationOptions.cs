using System.Diagnostics.CodeAnalysis;
using Zeitlind.Runtime;

namespace Zeitlind.App;

internal sealed record ApplicationOptions(
    string? GamePath,
    ExportTarget? ConfiguredTarget,
    string? OutputDirectory,
    bool ShowHelp,
    bool ShowVersion
)
{
    private static readonly Dictionary<string, ExportTarget> FormatValues = new(StringComparer.OrdinalIgnoreCase)
    {
        ["backup"] = ExportTarget.AchievementBackup,
        ["liyin"] = ExportTarget.Liyin,
        ["uiaf"] = ExportTarget.Uiaf,
        ["uiaf12"] = ExportTarget.UiafV12,
    };

    public static bool TryParse(string[] args, [NotNullWhen(true)] out ApplicationOptions? options, out string? error)
    {
        string? gamePath = null;
        string? outputDirectory = null;
        ExportTarget? exportTarget = null;
        var showHelp = false;
        var showVersion = false;
        options = null;
        error = null;

        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            switch (argument)
            {
                case "--game":
                    if (!TryReadSingleValue(args, ref index, ref gamePath, "--game", out error))
                    {
                        return false;
                    }

                    break;

                case "--output":
                    if (!TryReadSingleValue(args, ref index, ref outputDirectory, "--output", out error))
                    {
                        return false;
                    }

                    break;

                case "--format":
                    if (exportTarget is not null)
                    {
                        error = "--format 不能重复指定";
                        return false;
                    }

                    if (++index >= args.Length || !FormatValues.TryGetValue(args[index], out var parsedTarget))
                    {
                        error = "--format 必须是 backup、liyin、uiaf 或 uiaf12";
                        return false;
                    }

                    exportTarget = parsedTarget;
                    break;

                case "--help":
                case "-h":
                    showHelp = true;
                    break;

                case "--version":
                    showVersion = true;
                    break;

                default:
                    error = $"无法识别命令行参数：{argument}";
                    return false;
            }
        }

        if ((showHelp || showVersion) && args.Length != 1)
        {
            error = "--help 和 --version 必须单独使用";
            return false;
        }

        options = new ApplicationOptions(gamePath, exportTarget, outputDirectory, showHelp, showVersion);
        return true;
    }

    private static bool TryReadSingleValue(
        string[] args,
        ref int index,
        ref string? destination,
        string option,
        out string? error
    )
    {
        error = null;
        if (destination is not null)
        {
            error = $"{option} 不能重复指定";
            return false;
        }

        if (++index >= args.Length || string.IsNullOrWhiteSpace(args[index]))
        {
            error = $"{option} 后必须提供值";
            return false;
        }

        destination = args[index];
        return true;
    }

    public static string ToCliValue(ExportTarget target)
    {
        foreach (var (value, candidate) in FormatValues)
        {
            if (candidate == target)
            {
                return value;
            }
        }

        throw new ArgumentOutOfRangeException(nameof(target), target, "未知导出目标");
    }
}
