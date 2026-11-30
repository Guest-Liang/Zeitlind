using Zeitlind.Core.Achievements;
using Zeitlind.Core.Games;
using Zeitlind.Core.Profiles;
using Zeitlind.Protocol.Capture;
using Zeitlind.Protocol.Metadata;

namespace Zeitlind.Protocol.Achievements;

public sealed class HsrAchievementSnapshotDecoder
{
    private readonly Engine _engine;

    public HsrAchievementSnapshotDecoder(
        AchievementCatalog catalog,
        string gameVersion,
        HsrAchievementProtocolProfile profile
    )
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(profile);
        _engine = new Engine(catalog, gameVersion, profile);
    }

    public AchievementCandidateDiagnostic? BestCandidate => _engine.BestCandidate;

    public bool TryDecode(CapturedPacket packet, out AchievementSnapshot? snapshot) =>
        _engine.TryDecode(packet, out snapshot);

    private sealed class Engine(AchievementCatalog catalog, string gameVersion, HsrAchievementProtocolProfile profile)
        : AchievementSnapshotDecoderBase(
            catalog,
            gameVersion,
            new AchievementDecoderProfile
            {
                Game = GameKind.HSR,
                FullSnapshotCommandId = profile.FullSnapshotCommandId,
                RecordFieldPath = profile.RecordFieldPath,
                IdFieldNumber = profile.IdFieldNumber,
                FinishTimestampFieldNumber = profile.FinishTimestampFieldNumber,
                PackedVarintFieldNumbers = profile.PackedVarintFieldNumbers,
            }
        )
    {
        protected override bool LooksLikeAchievementId(uint value) => value is >= 4_000_000 and <= 4_999_999;

        protected override InferredSnapshotFields InferExtraFields(
            IReadOnlyList<RecordRow> rows,
            uint idFieldNumber,
            uint? finishTimestampFieldNumber,
            bool usesKnownRecordShape,
            bool isExactKnownProfile
        )
        {
            var statusFieldNumber = InferStatusField(
                rows,
                idFieldNumber,
                finishTimestampFieldNumber,
                usesKnownRecordShape,
                profile.StatusFieldNumber
            );
            var progressFieldNumber = InferProgressField(
                rows,
                idFieldNumber,
                finishTimestampFieldNumber,
                statusFieldNumber,
                usesKnownRecordShape,
                profile.ProgressFieldNumber
            );
            return new InferredSnapshotFields(
                statusFieldNumber,
                finishTimestampFieldNumber,
                CompletedFlagFieldNumber: null,
                progressFieldNumber,
                TotalProgressFieldNumber: null
            );
        }
    }
}
