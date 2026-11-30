using Zeitlind.Core.Achievements;
using Zeitlind.Protocol.Achievements;
using Zeitlind.Protocol.Capture;
using Zeitlind.Runtime.Infrastructure;

namespace Zeitlind.Runtime.Games;

internal abstract class GameCaptureAdapterBase(
    string gameDisplayName,
    IReadOnlyList<(string Path, bool IsValueFile)> uidLogFiles
) : IGameCaptureAdapter
{
    private const ulong MinimumUid = 10_000_000;
    private const ulong MaximumUid = 9_999_999_999;

    private readonly PacketCaptureDiagnostics _diagnostics = new();
    private readonly LocalPlayerLogUidSource _playerLogUidSource = new(uidLogFiles, MinimumUid, MaximumUid);

    public abstract string StartInstruction { get; }

    public virtual bool CanExportWithoutConfirmedUid => false;

    protected abstract AchievementCandidateDiagnostic? BestCandidate { get; }

    protected virtual string? ProtocolHint => null;

    public void OnHookReady(HookReadyMessage message)
    {
        ApplicationLog.WriteDebug(
            $"{gameDisplayName} Hook：解析器 RVA 0x{message.ParserRva:X}，定位版本 {message.ParserLocatorVersion}",
            writeToConsole: true
        );
    }

    public void ObservePacket(CapturedPacket packet) => _diagnostics.Observe(packet);

    public bool TryReadIdentity(out PlayerIdentityEvidence evidence)
    {
        if (_playerLogUidSource.TryReadNewUid(out var playerLogUid, out var detail))
        {
            evidence = new PlayerIdentityEvidence(playerLogUid, detail);
            return true;
        }

        evidence = default;
        return false;
    }

    public string FormatIdentityDiagnostics() => _playerLogUidSource.FormatDiagnostics();

    public abstract bool TryDecodeSnapshot(CapturedPacket packet, out AchievementSnapshot? snapshot);

    public string FormatDiagnostics()
    {
        var diagnostic = BestCandidate;
        var candidate = diagnostic is null
            ? "成就候选：尚未发现至少 3 条且元数据命中率达到 60% 的记录组"
            : $"最佳成就候选：{FormatCandidateDiagnostic(diagnostic)}";
        var summary = _diagnostics.FormatForLog(limit: 12);
        return ProtocolHint is { } hint ? $"{summary}；{hint}；{candidate}" : $"{summary}；{candidate}";
    }

    public abstract string FormatSnapshotDetails(AchievementSnapshot snapshot);

    protected abstract string FormatCandidateDiagnostic(AchievementCandidateDiagnostic diagnostic);

    protected static string Display(uint? value) => value?.ToString() ?? "未识别";
}
