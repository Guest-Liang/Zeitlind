using Zeitlind.Core.Achievements;
using Zeitlind.Core.Games;
using Zeitlind.Core.Profiles;
using Zeitlind.Formats.Zzz;
using Zeitlind.Protocol.Achievements;
using Zeitlind.Protocol.Capture;
using Zeitlind.Protocol.Metadata;
using Zeitlind.Runtime.Infrastructure;

namespace Zeitlind.Runtime.Games;

internal sealed class ZzzCnGameModule : IGameModule
{
    private const string ProductionMarker = "CNPRODWin";

    public static ZzzCnGameModule Instance { get; } = new();

    public GameDescriptor Descriptor { get; } =
        new(
            GameKind.ZZZ,
            "zzz-cn",
            "绝区零国服",
            "ZenlessZoneZero.exe",
            "ZenlessZoneZero",
            @"Software\miHoYo\HYP\1_1\nap_cn",
            "Zeitlind.Hooks.zzz.dll",
            "ZeitlindZzzHookMain"
        );

    public string ValidateInstallation(string executablePath)
    {
        var directory = Path.GetDirectoryName(executablePath) ?? throw new InvalidDataException("无法确定游戏安装目录");
        var versionPath = Path.Combine(directory, "version_info");
        if (!File.Exists(versionPath))
        {
            throw new FileNotFoundException("游戏目录缺少 version_info，无法确认绝区零渠道", versionPath);
        }

        var marker = BoundedTextFile.ReadAllText(versionPath, "version_info").Trim();
        if (!marker.StartsWith(ProductionMarker, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"构建标记 {marker} 不是 Zeitlind 支持的绝区零国服正式渠道");
        }

        var path = Path.Combine(directory, "GameAssembly.dll");
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("绝区零目录缺少 GameAssembly.dll", path);
        }

        return marker;
    }

    public IGameCaptureAdapter CreateCaptureAdapter(AchievementCatalog catalog, string gameVersion)
    {
        return new ZzzCaptureAdapter(catalog, gameVersion);
    }

    public (string Content, int? FilteredRecordCount, string Detail) CreateExport(
        ExportTarget target,
        AchievementSnapshot snapshot,
        ulong? uid,
        AchievementCatalog catalog
    )
    {
        return target switch
        {
            ExportTarget.Liyin => (
                ZzzLiyinExporter.Serialize(snapshot, uid, out var exportedCount),
                exportedCount,
                "仅导出已完成成就。"
            ),
            ExportTarget.Uiaf => (
                ZzzUiafExporter.Serialize(
                    snapshot,
                    uid ?? throw new InvalidOperationException("绝区零的实验性 UIAF 导出需要已确认的 UID")
                ),
                null,
                $"保留全部读取记录，其中 {snapshot.Records.Count(static record => record.IsCompleted)} 条已完成。"
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(target), target, "未知导出目标"),
        };
    }

    private sealed class ZzzCaptureAdapter(AchievementCatalog catalog, string gameVersion)
        : GameCaptureAdapterBase("绝区零", LocalLogUidFiles.Zzz)
    {
        private static readonly ZzzAchievementProtocolProfile Profile = new()
        {
            FullSnapshotCommandId = 1683,
            RecordFieldPath = "$.7.701.4[]",
            IdFieldNumber = 1,
            FinishTimestampFieldNumber = 3,
            CompletedFlagFieldNumber = 4,
        };

        private readonly ZzzAchievementSnapshotDecoder _decoder = new(catalog, gameVersion, Profile);

        public override string StartInstruction =>
            "请正常登录；Zeitlind 会等待绝区零完整成就快照和本地日志中的当前 UID";

        protected override AchievementCandidateDiagnostic? BestCandidate => _decoder.BestCandidate;

        protected override string ProtocolHint =>
            $"绝区零正式协议：命令 {Profile.FullSnapshotCommandId}，路径 {Profile.RecordFieldPath}";

        public override bool TryDecodeSnapshot(CapturedPacket packet, out AchievementSnapshot? snapshot) =>
            _decoder.TryDecode(packet, out snapshot);

        public override string FormatSnapshotDetails(AchievementSnapshot snapshot)
        {
            return $"命令 {snapshot.SourceCommandId}，路径 {snapshot.RecordFieldPath}，"
                + $"ID/完成时间/完成标志字段 {snapshot.IdFieldNumber}/{Display(snapshot.FinishTimestampFieldNumber)}/"
                + $"{Display(snapshot.CompletedFlagFieldNumber)}";
        }

        protected override string FormatCandidateDiagnostic(AchievementCandidateDiagnostic diagnostic)
        {
            return $"命令 {diagnostic.CommandId}，路径 {diagnostic.RecordFieldPath}，"
                + $"ID 字段 {diagnostic.IdFieldNumber}，完成时间字段 {Display(diagnostic.FinishTimestampFieldNumber)}，"
                + $"完成标志字段 {Display(diagnostic.CompletedFlagFieldNumber)}；记录 {diagnostic.RecordCount} 条，"
                + $"元数据命中 {diagnostic.CatalogMatchCount} 条，未知 ID {diagnostic.UnknownIdCount} 条，"
                + $"完成证据 {diagnostic.CompletionEvidenceCount} 条；{diagnostic.Decision}";
        }
    }
}
