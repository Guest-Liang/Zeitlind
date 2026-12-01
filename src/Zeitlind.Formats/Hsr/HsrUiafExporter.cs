using System.Text.Json;
using System.Text.Json.Serialization;
using Zeitlind.Core.Achievements;
using Zeitlind.Formats.Uiaf;

namespace Zeitlind.Formats.Hsr;

public static class HsrUiafExporter
{
    private const uint MinimumObservedStatus = 1;
    private const uint MaximumObservedStatus = 3;

    public static string Serialize(AchievementSnapshot snapshot, ulong uid, IReadOnlySet<uint> knownAchievementIds) =>
        Serialize(snapshot, uid, knownAchievementIds, out _);

    internal static string Serialize(
        AchievementSnapshot snapshot,
        ulong uid,
        IReadOnlySet<uint> knownAchievementIds,
        out int exportedCount
    )
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(knownAchievementIds);
        ArgumentOutOfRangeException.ThrowIfZero(uid);

        var document = new UiafDocument
        {
            Info = UiafExportContract.CreateInfo(snapshot),
            Hkrpg = new UiafGameData
            {
                Uid = uid,
                List = snapshot
                    .Records.Where(record =>
                        knownAchievementIds.Contains(record.Id)
                        && record.Status is >= MinimumObservedStatus and <= MaximumObservedStatus
                    )
                    .OrderBy(static record => record.Id)
                    .Select(static record => new UiafAchievement
                    {
                        Id = record.Id,
                        Current = record.Progress ?? 0,
                        // 1 = 未完成，2 = 已完成但未领取奖励，3 = 已领取奖励。
                        Status = record.Status!.Value,
                        Timestamp = UiafExportContract.NormalizeTimestamp(record.FinishTimestamp),
                    })
                    .ToArray(),
            },
        };

        exportedCount = document.Hkrpg.List.Length;
        return JsonSerializer.Serialize(document, HsrUiafJsonContext.Default.UiafDocument);
    }
}

internal sealed class UiafDocument
{
    [JsonPropertyName("info")]
    public required UiafInfo Info { get; init; }

    [JsonPropertyName("hkrpg")]
    public required UiafGameData Hkrpg { get; init; }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(UiafDocument))]
internal sealed partial class HsrUiafJsonContext : JsonSerializerContext;
