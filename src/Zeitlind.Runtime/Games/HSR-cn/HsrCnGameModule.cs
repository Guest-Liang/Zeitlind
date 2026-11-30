using Zeitlind.Core.Achievements;
using Zeitlind.Core.Games;
using Zeitlind.Core.Profiles;
using Zeitlind.Formats.Backup;
using Zeitlind.Formats.Hsr;
using Zeitlind.Protocol.Achievements;
using Zeitlind.Protocol.Capture;
using Zeitlind.Protocol.Metadata;

namespace Zeitlind.Runtime.Games;

internal sealed class HsrCnGameModule : IGameModule
{
    private const string ExpectedPublisher = "miHoYo";
    private const string ExpectedProduct = "崩坏：星穹铁道";

    public static HsrCnGameModule Instance { get; } = new();

    public GameDescriptor Descriptor { get; } =
        new(
            GameKind.HSR,
            "hsr-cn",
            "崩坏：星穹铁道国服",
            "StarRail.exe",
            "StarRail",
            @"Software\miHoYo\HYP\1_1\hkrpg_cn",
            "Zeitlind.Hooks.hsr.dll",
            "ZeitlindHsrHookMain"
        );

    public string ValidateInstallation(string executablePath)
    {
        var directory = Path.GetDirectoryName(executablePath) ?? throw new InvalidDataException("无法确定游戏安装目录");
        var gameAssemblyPath = Path.Combine(directory, "GameAssembly.dll");
        if (!File.Exists(gameAssemblyPath))
        {
            throw new FileNotFoundException("星穹铁道目录缺少 GameAssembly.dll", gameAssemblyPath);
        }

        MiHoYoInstallationValidator.ValidateAppInfo(
            Path.Combine(directory, "StarRail_Data", "app.info"),
            ExpectedPublisher,
            ExpectedProduct,
            "星穹铁道目录缺少 StarRail_Data\\app.info",
            "app.info 与国服《崩坏：星穹铁道》不匹配",
            required: true
        );
        return MiHoYoInstallationValidator.ValidateCnOfficialConfig(directory, "星穹铁道");
    }

    public IGameCaptureAdapter CreateCaptureAdapter(AchievementCatalog catalog, string gameVersion)
    {
        return new HsrCaptureAdapter(catalog, gameVersion);
    }

    public string Serialize(ExportTarget target, AchievementSnapshot snapshot, ulong? uid, AchievementCatalog catalog)
    {
        var confirmedUid = uid ?? throw new InvalidOperationException("星穹铁道导出需要已确认的 UID");
        return target switch
        {
            ExportTarget.AchievementBackup => AchievementBackupExporter.Serialize(
                snapshot,
                confirmedUid,
                catalog.LatestVersion,
                catalog.Count
            ),
            ExportTarget.Liyin => HsrLiyinExporter.Serialize(snapshot, confirmedUid, catalog.Ids),
            ExportTarget.Uiaf => HsrUiafExporter.Serialize(snapshot, confirmedUid, catalog.Ids),
            _ => throw new ArgumentOutOfRangeException(nameof(target), target, "未知导出目标"),
        };
    }

    public string BuildExportSummary(ExportTarget target, AchievementSnapshot snapshot, AchievementCatalog catalog)
    {
        var total = snapshot.Records.Count;
        var completed = snapshot.Records.Count(static record => record.IsCompleted);
        var knownCompleted = snapshot.Records.Count(record => catalog.Ids.Contains(record.Id) && record.IsCompleted);
        var uiaf = snapshot.Records.Count(record => catalog.Ids.Contains(record.Id) && record.Status is >= 1 and <= 3);
        return target switch
        {
            ExportTarget.AchievementBackup =>
                $"读取 {total} 条，实际导出 {total} 条。\n完整备份保留全部记录，其中 {completed} 条已完成。",
            ExportTarget.Liyin =>
                $"读取 {total} 条，实际导出 {knownCompleted} 条，按格式规则未导出 {total - knownCompleted} 条。\n仅导出已完成且本地成就目录已收录的记录。",
            ExportTarget.Uiaf =>
                $"读取 {total} 条，实际导出 {uiaf} 条，按格式规则未导出 {total - uiaf} 条。\n仅导出本地成就目录已收录、且状态为未完成 / 已完成 / 已领奖的记录。",
            _ => throw new ArgumentOutOfRangeException(nameof(target), target, "未知导出目标"),
        };
    }

    private sealed class HsrCaptureAdapter(AchievementCatalog catalog, string gameVersion)
        : GameCaptureAdapterBase("星穹铁道", LocalLogUidFiles.Hsr)
    {
        private static readonly HsrAchievementProtocolProfile Profile = new()
        {
            FullSnapshotCommandId = 919,
            RecordFieldPath = "$.9[]",
            IdFieldNumber = 11,
            StatusFieldNumber = 3,
            FinishTimestampFieldNumber = 10,
            ProgressFieldNumber = 8,
            PackedVarintFieldNumbers = [],
        };

        private readonly HsrAchievementSnapshotDecoder _decoder = new(catalog, gameVersion, Profile);

        public override string StartInstruction =>
            "请正常登录并打开成就页面；Zeitlind 会等待星穹铁道完整成就快照和本地日志中的当前 UID";

        protected override AchievementCandidateDiagnostic? BestCandidate => _decoder.BestCandidate;

        public override bool TryDecodeSnapshot(CapturedPacket packet, out AchievementSnapshot? snapshot) =>
            _decoder.TryDecode(packet, out snapshot);

        public override string FormatSnapshotDetails(AchievementSnapshot snapshot)
        {
            return $"命令 {snapshot.SourceCommandId}，路径 {snapshot.RecordFieldPath}，"
                + $"ID/状态/完成时间/进度字段 {snapshot.IdFieldNumber}/{Display(snapshot.StatusFieldNumber)}/"
                + $"{Display(snapshot.FinishTimestampFieldNumber)}/{Display(snapshot.ProgressFieldNumber)}";
        }

        protected override string FormatCandidateDiagnostic(AchievementCandidateDiagnostic diagnostic)
        {
            return $"命令 {diagnostic.CommandId}，路径 {diagnostic.RecordFieldPath}，"
                + $"ID 字段 {diagnostic.IdFieldNumber}，状态字段 {Display(diagnostic.StatusFieldNumber)}，"
                + $"完成时间字段 {Display(diagnostic.FinishTimestampFieldNumber)}，"
                + $"进度字段 {Display(diagnostic.ProgressFieldNumber)}；记录 {diagnostic.RecordCount} 条，"
                + $"元数据命中 {diagnostic.CatalogMatchCount} 条，未知 ID {diagnostic.UnknownIdCount} 条，"
                + $"完成时间证据 {diagnostic.CompletionEvidenceCount} 条；{diagnostic.Decision}";
        }
    }
}
