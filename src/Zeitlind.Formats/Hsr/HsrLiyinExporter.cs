using Zeitlind.Core.Achievements;
using Zeitlind.Formats.Liyin;

namespace Zeitlind.Formats.Hsr;

public static class HsrLiyinExporter
{
    public static string Serialize(AchievementSnapshot snapshot, ulong? uid, IReadOnlySet<uint> knownAchievementIds) =>
        Serialize(snapshot, uid, knownAchievementIds, out _);

    internal static string Serialize(
        AchievementSnapshot snapshot,
        ulong? uid,
        IReadOnlySet<uint> knownAchievementIds,
        out int exportedCount
    )
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(knownAchievementIds);

        return LiyinExporter.Serialize(
            snapshot,
            uid,
            snapshot.Records.Where(record => knownAchievementIds.Contains(record.Id) && record.IsCompleted),
            out exportedCount
        );
    }
}
