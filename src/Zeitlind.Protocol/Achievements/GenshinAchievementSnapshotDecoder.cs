using Zeitlind.Core.Achievements;
using Zeitlind.Core.Games;
using Zeitlind.Core.Profiles;
using Zeitlind.Protocol.Capture;
using Zeitlind.Protocol.Metadata;

namespace Zeitlind.Protocol.Achievements;

public sealed class GenshinAchievementSnapshotDecoder
{
    private readonly Engine _engine;

    public GenshinAchievementSnapshotDecoder(
        AchievementCatalog catalog,
        string gameVersion,
        GenshinAchievementProtocolProfile profile
    )
    {
        ArgumentNullException.ThrowIfNull(profile);
        _engine = new Engine(catalog, gameVersion, profile);
    }

    public AchievementCandidateDiagnostic? BestCandidate => _engine.BestCandidate;

    public bool TryDecode(CapturedPacket packet, out AchievementSnapshot? snapshot) =>
        _engine.TryDecode(packet, out snapshot);

    private sealed class Engine(
        AchievementCatalog catalog,
        string gameVersion,
        GenshinAchievementProtocolProfile profile
    )
        : AchievementSnapshotDecoderBase(
            catalog,
            gameVersion,
            new AchievementDecoderProfile
            {
                Game = GameKind.GI,
                FullSnapshotCommandId = profile.FullSnapshotCommandId,
                RecordFieldPath = profile.RecordFieldPath,
                IdFieldNumber = profile.IdFieldNumber,
                FinishTimestampFieldNumber = profile.FinishTimestampFieldNumber,
                PackedVarintFieldNumbers = profile.PackedVarintFieldNumbers,
            }
        )
    {
        protected override bool LooksLikeAchievementId(uint value) => value is >= 80_000 and <= 89_999;

        protected override InferredSnapshotFields InferExtraFields(
            IReadOnlyList<RecordRow> rows,
            uint idFieldNumber,
            uint? finishTimestampFieldNumber,
            bool usesKnownRecordShape,
            bool isExactKnownProfile
        )
        {
            var fields = AchievementFieldInference.InferStatusAndProgress(
                rows,
                idFieldNumber,
                finishTimestampFieldNumber,
                usesKnownRecordShape,
                isExactKnownProfile,
                profile.StatusFieldNumber,
                profile.ProgressFieldNumber
            );
            return fields with
            {
                TotalProgressFieldNumber = GetTotalProgressField(
                    rows,
                    idFieldNumber,
                    finishTimestampFieldNumber,
                    fields.StatusFieldNumber,
                    fields.ProgressFieldNumber,
                    isExactKnownProfile
                ),
            };
        }

        private uint? GetTotalProgressField(
            IReadOnlyList<RecordRow> rows,
            uint idFieldNumber,
            uint? finishTimestampFieldNumber,
            uint? statusFieldNumber,
            uint? progressFieldNumber,
            bool isExactKnownProfile
        )
        {
            // 目标数量只按已确认的完整快照配置读取；自发现结构继续保留原始字段。
            var fieldNumber = profile.TotalProgressFieldNumber;
            return
                isExactKnownProfile
                && fieldNumber != 0
                && fieldNumber != idFieldNumber
                && fieldNumber != finishTimestampFieldNumber
                && fieldNumber != statusFieldNumber
                && fieldNumber != progressFieldNumber
                && rows.Any(row => row.ContainsKey(fieldNumber))
                ? fieldNumber
                : null;
        }
    }
}
