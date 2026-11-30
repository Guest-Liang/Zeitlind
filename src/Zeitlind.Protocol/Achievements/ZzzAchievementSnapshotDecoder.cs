using Zeitlind.Core.Achievements;
using Zeitlind.Core.Games;
using Zeitlind.Core.Profiles;
using Zeitlind.Protocol.Capture;
using Zeitlind.Protocol.Metadata;

namespace Zeitlind.Protocol.Achievements;

public sealed class ZzzAchievementSnapshotDecoder
{
    private readonly Engine _engine;

    public ZzzAchievementSnapshotDecoder(
        AchievementCatalog catalog,
        string gameVersion,
        ZzzAchievementProtocolProfile profile
    )
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(profile);
        _engine = new Engine(catalog, gameVersion, profile);
    }

    public AchievementCandidateDiagnostic? BestCandidate => _engine.BestCandidate;

    public bool TryDecode(CapturedPacket packet, out AchievementSnapshot? snapshot) =>
        _engine.TryDecode(packet, out snapshot);

    private sealed class Engine(AchievementCatalog catalog, string gameVersion, ZzzAchievementProtocolProfile profile)
        : AchievementSnapshotDecoderBase(
            catalog,
            gameVersion,
            new AchievementDecoderProfile
            {
                Game = GameKind.ZZZ,
                FullSnapshotCommandId = profile.FullSnapshotCommandId,
                RecordFieldPath = profile.RecordFieldPath,
                IdFieldNumber = profile.IdFieldNumber,
                FinishTimestampFieldNumber = profile.FinishTimestampFieldNumber,
                MinimumPacketBodyLength = 16,
                MaximumTraversalDepth = 6,
                MaximumFieldsPerRecord = 32,
                RejectDuplicateVarints = true,
                MinimumPlausibleRowPercent = 90,
            }
        )
    {
        protected override bool LooksLikeAchievementId(uint value) => value is >= 1_000_000 and <= 9_999_999;

        protected override InferredSnapshotFields InferExtraFields(
            IReadOnlyList<RecordRow> rows,
            uint idFieldNumber,
            uint? finishTimestampFieldNumber,
            bool usesKnownRecordShape,
            bool isExactKnownProfile
        )
        {
            var completedFlagFieldNumber = InferCompletedFlagField(
                rows,
                idFieldNumber,
                finishTimestampFieldNumber,
                usesKnownRecordShape
            );
            return new InferredSnapshotFields(
                StatusFieldNumber: null,
                finishTimestampFieldNumber,
                completedFlagFieldNumber,
                ProgressFieldNumber: null,
                TotalProgressFieldNumber: null
            );
        }

        protected override bool TryCreateRecord(
            RecordRow row,
            uint id,
            in InferredSnapshotFields fields,
            DateTimeOffset capturedAt,
            bool isExactKnownProfile,
            out AchievementRecord record
        )
        {
            var finishTimestamp = VarintFieldReader.ReadInt64(row, fields.FinishTimestampFieldNumber);
            if (finishTimestamp is > 0 && !AchievementTimestampEvidence.IsPlausible(finishTimestamp.Value, capturedAt))
            {
                var rejectImplausibleTimestamps =
                    isExactKnownProfile && fields.FinishTimestampFieldNumber == Profile.FinishTimestampFieldNumber;
                if (rejectImplausibleTimestamps)
                {
                    record = null!;
                    return false;
                }

                finishTimestamp = null;
            }

            var completedFlag = VarintFieldReader.ReadBoolean(row, fields.CompletedFlagFieldNumber);
            record = new AchievementRecord
            {
                Id = id,
                IsCompleted = finishTimestamp is > 0 || completedFlag is true,
                FinishTimestamp = finishTimestamp,
                CompletedFlag = completedFlag,
                RawVarints = new Dictionary<uint, ulong>(row),
                RawPackedVarints = new Dictionary<uint, ulong[]>(),
            };
            return true;
        }

        protected override bool Prefer(AchievementRecord candidate, AchievementRecord previous)
        {
            if (candidate.IsCompleted != previous.IsCompleted)
            {
                return candidate.IsCompleted;
            }

            return candidate.RawVarints.Count > previous.RawVarints.Count;
        }

        protected override int CountCompletionEvidence(IReadOnlyList<AchievementRecord> records)
        {
            return records.Count(static record => record.FinishTimestamp is > 0 || record.CompletedFlag is true);
        }

        protected override bool HasAcceptedCompletionEvidence(
            IReadOnlyList<AchievementRecord> records,
            uint? finishTimestampFieldNumber,
            int completionEvidence,
            bool isExactKnownProfile
        )
        {
            return isExactKnownProfile
                || (
                    finishTimestampFieldNumber is not null
                    && records.Any(static record => record.FinishTimestamp is > 0)
                );
        }

        private uint? InferCompletedFlagField(
            IReadOnlyList<RecordRow> rows,
            uint idFieldNumber,
            uint? finishTimestampFieldNumber,
            bool useKnownHint
        )
        {
            uint? bestField = null;
            var bestScore = long.MinValue;
            foreach (var fieldNumber in rows.SelectMany(static row => row.Keys).Distinct())
            {
                if (fieldNumber == idFieldNumber || fieldNumber == finishTimestampFieldNumber)
                {
                    continue;
                }

                var observed = 0;
                var ones = 0;
                var agreement = 0;
                var valid = true;
                for (var index = 0; index < rows.Count; index++)
                {
                    var hasFlag = rows[index].TryGetValue(fieldNumber, out var rawValue);
                    if (hasFlag)
                    {
                        observed++;
                        if (rawValue > 1)
                        {
                            valid = false;
                            break;
                        }

                        if (rawValue == 1)
                        {
                            ones++;
                        }
                    }

                    var completed =
                        finishTimestampFieldNumber is not null
                        && rows[index].TryGetValue(finishTimestampFieldNumber.Value, out var rawTimestamp)
                        && rawTimestamp > 0;
                    var flagged = hasFlag && rawValue == 1;
                    if (completed == flagged)
                    {
                        agreement++;
                    }
                }

                if (!valid || ones == 0 || ones == rows.Count)
                {
                    continue;
                }

                if (finishTimestampFieldNumber is not null && agreement * 10 < rows.Count * 8)
                {
                    continue;
                }

                var score = agreement * 10_000L + ones * 100L + observed;
                if (useKnownHint && fieldNumber == profile.CompletedFlagFieldNumber)
                {
                    score += 100_000_000L;
                }

                if (score > bestScore || score == bestScore && fieldNumber < bestField)
                {
                    bestField = fieldNumber;
                    bestScore = score;
                }
            }

            return bestField;
        }
    }
}
