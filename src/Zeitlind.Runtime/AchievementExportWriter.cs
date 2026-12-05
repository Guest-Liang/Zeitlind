using System.Globalization;
using Zeitlind.Core.Achievements;
using Zeitlind.Formats;
using Zeitlind.Formats.Backup;
using Zeitlind.Protocol.Metadata;
using Zeitlind.Runtime.Games;
using Zeitlind.Runtime.Infrastructure;

namespace Zeitlind.Runtime;

internal static class AchievementExportWriter
{
    public static async Task<ExportResult> WriteAsync(
        IGameModule module,
        AchievementSnapshot snapshot,
        ulong? uid,
        AchievementCatalog catalog,
        ExportFormatOption format,
        string outputDirectory,
        CancellationToken cancellationToken
    )
    {
        var stamp = snapshot
            .CapturedAt.ToOffset(AchievementTimestamp.ChinaStandardOffset)
            .ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

        var fileName = $"Zeitlind-{module.Descriptor.Id}-{format.FileNameSegment}-{stamp}.json";
        var (content, filteredCount, detail) =
            format.Target == ExportTarget.AchievementBackup
                ? (
                    AchievementBackupExporter.Serialize(snapshot, uid, catalog.LatestVersion, catalog.Count),
                    (int?)null,
                    $"完整备份保留全部记录，其中 {snapshot.Records.Count(static record => record.IsCompleted)} 条已完成。"
                )
                : module.CreateExport(format.Target, snapshot, uid, catalog);
        var total = snapshot.Records.Count;
        var counts = filteredCount is { } count
            ? $"读取 {total} 条，实际导出 {count} 条，按格式规则未导出 {total - count} 条。"
            : $"读取 {total} 条，实际导出 {total} 条。";
        var outputPath = UniquePath(outputDirectory, fileName);
        await AtomicFile.WriteAllTextAsync(outputPath, content, cancellationToken);
        return new ExportResult(format.DisplayName, outputPath, $"{counts}\n{detail}");
    }

    private static string UniquePath(string directory, string fileName)
    {
        var path = Path.Combine(directory, fileName);
        if (!File.Exists(path))
        {
            return path;
        }

        var stem = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);
        for (var suffix = 2; suffix < 10_000; suffix++)
        {
            var candidate = Path.Combine(directory, $"{stem}-{suffix}{extension}");
            if (!File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new IOException("无法为导出结果选择未占用的文件名");
    }
}

internal sealed record ExportResult(string DisplayName, string Path, string Summary);
