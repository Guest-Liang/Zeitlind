using Zeitlind.Core.Achievements;
using Zeitlind.Protocol.Metadata;
using Zeitlind.Runtime.Games;
using Zeitlind.Runtime.Infrastructure;

namespace Zeitlind.Runtime;

internal sealed class AchievementCapture(
    IGameModule module,
    AchievementSnapshot snapshot,
    ulong? uid,
    AchievementCatalog catalog
)
{
    public string GameName => module.Descriptor.DisplayName;
    public ulong? Uid => uid;
    public int RecordCount => snapshot.Records.Count;
    public int CompletedCount => snapshot.Records.Count(static record => record.IsCompleted);
    public ExportFormatOption[] Formats => ExportFormats.For(module.Descriptor.Kind, uid);

    public async Task<ExportResult> SaveAsync(
        ExportFormatOption format,
        string outputDirectory,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = await AchievementExportWriter.WriteAsync(
            module,
            snapshot,
            uid,
            catalog,
            format,
            outputDirectory,
            cancellationToken
        );
        ApplicationLog.WriteInfo($"导出完成：{result.Summary}");
        ApplicationLog.WriteInfo($"{result.DisplayName}：{result.Path}");
        return result;
    }
}
