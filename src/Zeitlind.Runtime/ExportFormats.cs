using Zeitlind.Core.Games;

namespace Zeitlind.Runtime;

internal static class ExportFormats
{
    private static readonly ExportFormatOption Backup = new(
        ExportTarget.AchievementBackup,
        "成就数据备份 · 保留全部原始字段",
        "achievements",
        "Zeitlind 成就数据备份"
    );

    private static readonly ExportFormatOption Liyin = new(
        ExportTarget.Liyin,
        "Liyin JSON · 仅已完成成就",
        "liyin",
        "Zeitlind Liyin JSON"
    );

    private static readonly ExportFormatOption UiafV11 = new(
        ExportTarget.Uiaf,
        "UIAF v1.1 · 可导入椰羊",
        "uiaf",
        "UIAF v1.1"
    );

    private static readonly ExportFormatOption ExperimentalUiaf = new(
        ExportTarget.Uiaf,
        "UIAF v1.2 · 实验性 / 非官方",
        "uiaf",
        "Zeitlind 实验性 UIAF（非官方）"
    );

    private static readonly ExportFormatOption GenshinUiafV12 = ExperimentalUiaf with
    {
        Target = ExportTarget.UiafV12,
        FileNameSegment = "uiaf12",
        DisplayName = "Zeitlind 实验性 UIAF v1.2（非官方）",
    };

    public static ExportFormatOption[] For(GameKind game, ulong? uid)
    {
        if (game == GameKind.GI)
        {
            return [Backup, UiafV11, GenshinUiafV12];
        }
        return uid.HasValue ? [Backup, Liyin, ExperimentalUiaf] : [Backup, Liyin];
    }
}

internal sealed record ExportFormatOption(
    ExportTarget Target,
    string Label,
    string FileNameSegment,
    string DisplayName
);
