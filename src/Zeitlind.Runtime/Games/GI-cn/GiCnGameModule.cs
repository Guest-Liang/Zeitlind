using Zeitlind.Core.Achievements;
using Zeitlind.Core.Games;
using Zeitlind.Core.Profiles;
using Zeitlind.Formats.Backup;
using Zeitlind.Formats.Genshin;
using Zeitlind.Protocol.Achievements;
using Zeitlind.Protocol.Capture;
using Zeitlind.Protocol.Metadata;

namespace Zeitlind.Runtime.Games;

internal sealed class GiCnGameModule : IGameModule
{
    private const string ExpectedPublisher = "miHoYo";
    private const string ExpectedProduct = "原神";

    public static GiCnGameModule Instance { get; } = new();

    public GameDescriptor Descriptor { get; } =
        new(
            GameKind.GI,
            "gi-cn",
            "原神国服",
            "YuanShen.exe",
            "YuanShen",
            @"Software\miHoYo\HYP\1_1\hk4e_cn",
            "Zeitlind.Hooks.gi.dll",
            "ZeitlindGiHookMain"
        );

    public string ValidateInstallation(string executablePath)
    {
        var directory = Path.GetDirectoryName(executablePath) ?? throw new InvalidDataException("无法确定游戏安装目录");
        var dataDirectory = Path.Combine(directory, "YuanShen_Data");
        if (!Directory.Exists(dataDirectory))
        {
            throw new DirectoryNotFoundException("原神目录缺少 YuanShen_Data");
        }

        MiHoYoInstallationValidator.ValidateAppInfo(
            Path.Combine(dataDirectory, "app.info"),
            ExpectedPublisher,
            ExpectedProduct,
            missingMessage: string.Empty,
            "app.info 与国服《原神》不匹配",
            required: false
        );
        return MiHoYoInstallationValidator.ValidateCnOfficialConfig(directory, "原神");
    }

    public IGameCaptureAdapter CreateCaptureAdapter(AchievementCatalog catalog, string gameVersion)
    {
        return new GiCaptureAdapter(catalog, gameVersion);
    }

    public string Serialize(ExportTarget target, AchievementSnapshot snapshot, ulong? uid, AchievementCatalog catalog)
    {
        return target switch
        {
            ExportTarget.AchievementBackup => AchievementBackupExporter.Serialize(
                snapshot,
                uid,
                catalog.LatestVersion,
                catalog.Count
            ),
            ExportTarget.Uiaf => GenshinUiafExporter.Serialize(snapshot, ApplicationBuildInfo.Version),
            ExportTarget.UiafV12 => GenshinUiafV12Exporter.Serialize(snapshot, uid),
            ExportTarget.Liyin => throw new InvalidDataException(
                "原神国服不支持 Liyin 导出，请使用 backup、uiaf 或 uiaf12"
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(target), target, "未知导出目标"),
        };
    }

    public string BuildExportSummary(ExportTarget target, AchievementSnapshot snapshot, AchievementCatalog catalog)
    {
        var total = snapshot.Records.Count;
        var completed = snapshot.Records.Count(static record => record.IsCompleted);
        var uiaf = snapshot.Records.Count(GenshinUiafProjection.ShouldExport);
        return target switch
        {
            ExportTarget.AchievementBackup =>
                $"读取 {total} 条，实际导出 {total} 条。\n完整备份保留全部记录，其中 {completed} 条已完成。",
            ExportTarget.Uiaf or ExportTarget.UiafV12 =>
                $"读取 {total} 条，实际导出 {uiaf} 条，按格式规则未导出 {total - uiaf} 条。\n仅导出已完成或已有进度的成就。",
            ExportTarget.Liyin => throw new InvalidDataException("原神国服不支持 Liyin 导出"),
            _ => throw new ArgumentOutOfRangeException(nameof(target), target, "未知导出目标"),
        };
    }

    private sealed class GiCaptureAdapter(AchievementCatalog catalog, string gameVersion)
        : GameCaptureAdapterBase("原神", LocalLogUidFiles.Genshin)
    {
        private static readonly GenshinAchievementProtocolProfile Profile = new()
        {
            FullSnapshotCommandId = 4164,
            RecordFieldPath = "$.9[]",
            IdFieldNumber = 9,
            StatusFieldNumber = 7,
            FinishTimestampFieldNumber = 4,
            ProgressFieldNumber = 6,
            TotalProgressFieldNumber = 8,
            PackedVarintFieldNumbers = [],
        };

        private readonly GenshinAchievementSnapshotDecoder _decoder = new(catalog, gameVersion, Profile);

        public override string StartInstruction =>
            "请正常登录并打开成就页面；Zeitlind 会等待原神完整成就快照和本地日志中的当前 UID";

        public override bool CanExportWithoutConfirmedUid => true;

        protected override AchievementCandidateDiagnostic? BestCandidate => _decoder.BestCandidate;

        protected override string ProtocolHint => $"正式协议提示：命令 {Profile.FullSnapshotCommandId}";

        public override bool TryDecodeSnapshot(CapturedPacket packet, out AchievementSnapshot? snapshot) =>
            _decoder.TryDecode(packet, out snapshot);

        public override string FormatSnapshotDetails(AchievementSnapshot snapshot)
        {
            return $"命令 {snapshot.SourceCommandId}，路径 {snapshot.RecordFieldPath}，"
                + $"ID/状态/完成时间/进度/目标数量字段 {snapshot.IdFieldNumber}/{Display(snapshot.StatusFieldNumber)}/"
                + $"{Display(snapshot.FinishTimestampFieldNumber)}/{Display(snapshot.ProgressFieldNumber)}/"
                + $"{Display(snapshot.TotalProgressFieldNumber)}";
        }

        protected override string FormatCandidateDiagnostic(AchievementCandidateDiagnostic diagnostic)
        {
            return $"命令 {diagnostic.CommandId}，路径 {diagnostic.RecordFieldPath}，"
                + $"ID 字段 {diagnostic.IdFieldNumber}，状态字段 {Display(diagnostic.StatusFieldNumber)}，"
                + $"完成时间字段 {Display(diagnostic.FinishTimestampFieldNumber)}，"
                + $"进度字段 {Display(diagnostic.ProgressFieldNumber)}，"
                + $"目标数量字段 {Display(diagnostic.TotalProgressFieldNumber)}；记录 {diagnostic.RecordCount} 条，"
                + $"元数据命中 {diagnostic.CatalogMatchCount} 条，未知 ID {diagnostic.UnknownIdCount} 条，"
                + $"完成时间证据 {diagnostic.CompletionEvidenceCount} 条；{diagnostic.Decision}";
        }
    }
}
