using Zeitlind.Core.Games;
using Zeitlind.Runtime.Infrastructure;

namespace Zeitlind.Desktop;

internal sealed class GameCard(RegistryGameStatus status)
{
    public string Name => status.Module.Descriptor.DisplayName;
    public string? ExecutablePath => status.ExecutablePath;
    public bool IsAvailable => status.IsDetected;
    public string Detail => ExecutablePath ?? $"{status.Description} · 可手动选择";
    public string ExportLabel => $"导出{Name}成就";
    public string Badge => status.Module.Descriptor.Kind.ToString();
    public string BadgeBackground =>
        status.Module.Descriptor.Kind switch
        {
            GameKind.ZZZ => "#FFF0DE",
            GameKind.HSR => "#EDE9FB",
            _ => "#E6F1FD",
        };
    public string BadgeForeground =>
        status.Module.Descriptor.Kind switch
        {
            GameKind.ZZZ => "#9A570A",
            GameKind.HSR => "#6550A3",
            _ => "#32679D",
        };
}
