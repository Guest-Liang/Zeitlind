using Zeitlind.Core.Achievements;
using Zeitlind.Protocol.Capture;
using Zeitlind.Protocol.Metadata;
using Zeitlind.Protocol.Protobuf;

namespace Zeitlind.Protocol.Achievements;

internal abstract class AchievementSnapshotDecoderBase
{
    private const int MinimumVerifiedRecordCount = 3;
    private const int MinimumDiscoveredRecordCount = 20;

    private readonly AchievementCatalog _catalog;
    private readonly string _gameVersion;
    private readonly AchievementDecoderProfile _profile;
    private readonly AchievementRecordReader _recordReader;

    protected AchievementSnapshotDecoderBase(
        AchievementCatalog catalog,
        string gameVersion,
        AchievementDecoderProfile profile
    )
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _gameVersion = string.IsNullOrWhiteSpace(gameVersion) ? "unknown" : gameVersion;
        _profile = profile;

        // 解码过程可以发现发生变动的字段，但如果内置配置本身格式有误，
        // 仍应在启动时以确定且一致的方式失败。
        _ = AchievementRecordPath.Parse(profile.RecordFieldPath);
        if (
            profile.PackedVarintFieldNumbers.Any(static fieldNumber => fieldNumber == 0)
            || profile.PackedVarintFieldNumbers.Distinct().Count() != profile.PackedVarintFieldNumbers.Count
        )
        {
            throw new ArgumentException("packed varint 字段号必须非零且不能重复", nameof(profile));
        }

        _recordReader = new AchievementRecordReader(profile, MinimumVerifiedRecordCount);
    }

    public AchievementCandidateDiagnostic? BestCandidate { get; private set; }

    protected AchievementDecoderProfile Profile => _profile;

    public bool TryDecode(CapturedPacket packet, out AchievementSnapshot? snapshot)
    {
        ArgumentNullException.ThrowIfNull(packet);
        snapshot = null;

        if (
            packet.Body.Length < _profile.MinimumPacketBodyLength
            || !ProtoWire.TryParse(packet.Body, out var root)
            || root is null
        )
        {
            return false;
        }

        SnapshotCandidate? best = null;
        foreach (var collection in _recordReader.ReadCollections(root))
        {
            foreach (var idFieldNumber in collection.Rows.SelectMany(static row => row.Keys).Distinct().Order())
            {
                var candidate = EvaluateIdField(packet, collection, idFieldNumber);
                if (candidate is not null && (best is null || IsBetter(candidate, best)))
                {
                    best = candidate;
                }
            }
        }

        if (best is null)
        {
            return false;
        }

        RememberDiagnostic(ToDiagnostic(best));
        if (!best.IsAccepted)
        {
            return false;
        }

        snapshot = new AchievementSnapshot
        {
            Game = _profile.Game,
            CapturedAt = packet.CapturedAt,
            GameVersion = _gameVersion,
            SourceCommandId = packet.CommandId,
            RecordFieldPath = best.RecordFieldPath,
            IdFieldNumber = best.IdFieldNumber,
            StatusFieldNumber = best.Fields.StatusFieldNumber,
            FinishTimestampFieldNumber = best.Fields.FinishTimestampFieldNumber,
            CompletedFlagFieldNumber = best.Fields.CompletedFlagFieldNumber,
            ProgressFieldNumber = best.Fields.ProgressFieldNumber,
            TotalProgressFieldNumber = best.Fields.TotalProgressFieldNumber,
            PackedVarintFieldNumbers = best
                .Records.SelectMany(static record => record.RawPackedVarints.Keys)
                .Distinct()
                .Order()
                .ToArray(),
            CatalogMatchCount = best.CatalogMatchCount,
            UnknownIdCount = best.UnknownIdCount,
            Records = best.Records,
        };
        return true;
    }

    protected abstract bool LooksLikeAchievementId(uint value);

    protected abstract InferredSnapshotFields InferExtraFields(
        IReadOnlyList<RecordRow> rows,
        uint idFieldNumber,
        uint? finishTimestampFieldNumber,
        bool usesKnownRecordShape,
        bool isExactKnownProfile
    );

    protected virtual bool TryCreateRecord(
        RecordRow row,
        uint id,
        in InferredSnapshotFields fields,
        DateTimeOffset capturedAt,
        bool isExactKnownProfile,
        out AchievementRecord record
    )
    {
        var finishTimestamp = VarintFieldReader.ReadInt64(row, fields.FinishTimestampFieldNumber);
        record = new AchievementRecord
        {
            Id = id,
            IsCompleted = finishTimestamp is > 0,
            Status = VarintFieldReader.ReadUInt32(row, fields.StatusFieldNumber, defaultWhenMissing: true),
            Progress = VarintFieldReader.ReadUInt64(row, fields.ProgressFieldNumber, defaultWhenMissing: true),
            TotalProgress = VarintFieldReader.ReadUInt64(
                row,
                fields.TotalProgressFieldNumber,
                defaultWhenMissing: false
            ),
            FinishTimestamp = finishTimestamp,
            RawVarints = new Dictionary<uint, ulong>(row),
            RawPackedVarints =
                isExactKnownProfile && row.PackedVarints is { } packedVarints
                    ? packedVarints.ToDictionary(static pair => pair.Key, static pair => pair.Value.ToArray())
                    : new Dictionary<uint, ulong[]>(),
        };
        return true;
    }

    protected virtual bool Prefer(AchievementRecord candidate, AchievementRecord previous)
    {
        if (candidate.IsCompleted != previous.IsCompleted)
        {
            return candidate.IsCompleted;
        }

        if (candidate.FinishTimestamp.HasValue != previous.FinishTimestamp.HasValue)
        {
            return candidate.FinishTimestamp.HasValue;
        }

        if (candidate.Status.HasValue != previous.Status.HasValue)
        {
            return candidate.Status.HasValue;
        }

        if (candidate.RawVarints.Count != previous.RawVarints.Count)
        {
            return candidate.RawVarints.Count > previous.RawVarints.Count;
        }

        return candidate.RawPackedVarints.Sum(static pair => pair.Value.Length)
            > previous.RawPackedVarints.Sum(static pair => pair.Value.Length);
    }

    protected virtual int CountCompletionEvidence(IReadOnlyList<AchievementRecord> records)
    {
        return records.Count(static record => record.FinishTimestamp is > 0);
    }

    protected virtual bool HasAcceptedCompletionEvidence(
        IReadOnlyList<AchievementRecord> records,
        uint? finishTimestampFieldNumber,
        int completionEvidence,
        bool isExactKnownProfile
    )
    {
        return finishTimestampFieldNumber is not null && completionEvidence > 0;
    }

    private SnapshotCandidate? EvaluateIdField(
        CapturedPacket packet,
        AchievementRecordCollection collection,
        uint idFieldNumber
    )
    {
        var rowsWithId = collection.Rows.Where(row => row.ContainsKey(idFieldNumber)).ToArray();
        if (rowsWithId.Length < MinimumVerifiedRecordCount)
        {
            return null;
        }

        var plausibleRows = rowsWithId
            .Where(row => row[idFieldNumber] <= uint.MaxValue && IsPlausibleAchievementId((uint)row[idFieldNumber]))
            .ToArray();
        if (
            plausibleRows.Length < MinimumVerifiedRecordCount
            || (
                _profile.MinimumPlausibleRowPercent > 0
                && plausibleRows.Length * 100 < rowsWithId.Length * _profile.MinimumPlausibleRowPercent
            )
        )
        {
            return null;
        }

        var knownRows = plausibleRows.Count(row => _catalog.Ids.Contains((uint)row[idFieldNumber]));
        if (knownRows < MinimumVerifiedRecordCount || knownRows * 5 < plausibleRows.Length * 3)
        {
            return null;
        }

        var recordFieldPath = AchievementRecordPath.Format(collection.Path);
        var usesKnownRecordShape = idFieldNumber == _profile.IdFieldNumber;
        var isExactKnownProfile =
            packet.CommandId == _profile.FullSnapshotCommandId
            && string.Equals(recordFieldPath, _profile.RecordFieldPath, StringComparison.Ordinal)
            && usesKnownRecordShape;
        var finishTimestampFieldNumber = AchievementFieldInference.InferFinishTimestampField(
            plausibleRows,
            idFieldNumber,
            packet.CapturedAt,
            usesKnownRecordShape,
            _profile.FinishTimestampFieldNumber
        );
        var fields = InferExtraFields(
            plausibleRows,
            idFieldNumber,
            finishTimestampFieldNumber,
            usesKnownRecordShape,
            isExactKnownProfile
        );
        var records = BuildRecords(plausibleRows, idFieldNumber, fields, packet.CapturedAt, isExactKnownProfile);
        if (records is null || records.Count < MinimumVerifiedRecordCount)
        {
            return null;
        }

        var catalogMatches = records.Count(record => _catalog.Ids.Contains(record.Id));
        var unknownIds = records.Count - catalogMatches;
        var completionEvidence = CountCompletionEvidence(records);
        var minimumRecordCount = isExactKnownProfile ? MinimumVerifiedRecordCount : MinimumDiscoveredRecordCount;

        string decision;
        var isAccepted = false;
        if (records.Count < minimumRecordCount || catalogMatches < minimumRecordCount)
        {
            decision = isExactKnownProfile
                ? $"候选不足 {MinimumVerifiedRecordCount} 条"
                : $"自发现候选不足 {MinimumDiscoveredRecordCount} 条";
        }
        else if (catalogMatches * 5 < records.Count * 3)
        {
            decision = "元数据命中率低于 60%";
        }
        else if (
            !HasAcceptedCompletionEvidence(
                records,
                fields.FinishTimestampFieldNumber,
                completionEvidence,
                isExactKnownProfile
            )
        )
        {
            decision = "未找到可信的完成时间字段，拒绝生成可能为空的导出";
        }
        else
        {
            decision = isExactKnownProfile ? "通过内置结构提示和元数据校验" : "通过元数据驱动的协议结构发现";
            isAccepted = true;
        }

        return new SnapshotCandidate(
            packet.CommandId,
            recordFieldPath,
            idFieldNumber,
            fields,
            records,
            catalogMatches,
            unknownIds,
            completionEvidence,
            isExactKnownProfile,
            isAccepted,
            decision
        );
    }

    private IReadOnlyList<AchievementRecord>? BuildRecords(
        IReadOnlyList<RecordRow> plausibleRows,
        uint idFieldNumber,
        in InferredSnapshotFields fields,
        DateTimeOffset capturedAt,
        bool isExactKnownProfile
    )
    {
        var byId = new Dictionary<uint, AchievementRecord>();

        foreach (var row in plausibleRows)
        {
            var id = (uint)row[idFieldNumber];
            if (!TryCreateRecord(row, id, fields, capturedAt, isExactKnownProfile, out var record))
            {
                return null;
            }

            if (!byId.TryGetValue(id, out var previous) || Prefer(record, previous))
            {
                byId[id] = record;
            }
        }

        return byId.Values.OrderBy(static record => record.Id).ToArray();
    }

    private void RememberDiagnostic(AchievementCandidateDiagnostic diagnostic)
    {
        if (
            BestCandidate is null
            || diagnostic.IsAccepted && !BestCandidate.IsAccepted
            || diagnostic.IsAccepted == BestCandidate.IsAccepted
                && (
                    diagnostic.CatalogMatchCount > BestCandidate.CatalogMatchCount
                    || diagnostic.CatalogMatchCount == BestCandidate.CatalogMatchCount
                        && diagnostic.RecordCount > BestCandidate.RecordCount
                    || diagnostic.CatalogMatchCount == BestCandidate.CatalogMatchCount
                        && diagnostic.RecordCount == BestCandidate.RecordCount
                        && diagnostic.CompletionEvidenceCount > BestCandidate.CompletionEvidenceCount
                )
        )
        {
            BestCandidate = diagnostic;
        }
    }

    private static AchievementCandidateDiagnostic ToDiagnostic(SnapshotCandidate candidate)
    {
        return new AchievementCandidateDiagnostic
        {
            CommandId = candidate.CommandId,
            RecordFieldPath = candidate.RecordFieldPath,
            IdFieldNumber = candidate.IdFieldNumber,
            StatusFieldNumber = candidate.Fields.StatusFieldNumber,
            FinishTimestampFieldNumber = candidate.Fields.FinishTimestampFieldNumber,
            ProgressFieldNumber = candidate.Fields.ProgressFieldNumber,
            TotalProgressFieldNumber = candidate.Fields.TotalProgressFieldNumber,
            CompletedFlagFieldNumber = candidate.Fields.CompletedFlagFieldNumber,
            RecordCount = candidate.Records.Count,
            CatalogMatchCount = candidate.CatalogMatchCount,
            UnknownIdCount = candidate.UnknownIdCount,
            CompletionEvidenceCount = candidate.CompletionEvidenceCount,
            IsAccepted = candidate.IsAccepted,
            Decision = candidate.Decision,
        };
    }

    private static bool IsBetter(SnapshotCandidate candidate, SnapshotCandidate previous)
    {
        if (candidate.IsAccepted != previous.IsAccepted)
        {
            return candidate.IsAccepted;
        }

        if (candidate.CatalogMatchCount != previous.CatalogMatchCount)
        {
            return candidate.CatalogMatchCount > previous.CatalogMatchCount;
        }

        if (candidate.Records.Count != previous.Records.Count)
        {
            return candidate.Records.Count > previous.Records.Count;
        }

        if (candidate.CompletionEvidenceCount != previous.CompletionEvidenceCount)
        {
            return candidate.CompletionEvidenceCount > previous.CompletionEvidenceCount;
        }

        return candidate.IsExactKnownProfile && !previous.IsExactKnownProfile;
    }

    private bool IsPlausibleAchievementId(uint value)
    {
        return _catalog.Ids.Contains(value) || LooksLikeAchievementId(value);
    }

    private sealed record SnapshotCandidate(
        uint CommandId,
        string RecordFieldPath,
        uint IdFieldNumber,
        InferredSnapshotFields Fields,
        IReadOnlyList<AchievementRecord> Records,
        int CatalogMatchCount,
        int UnknownIdCount,
        int CompletionEvidenceCount,
        bool IsExactKnownProfile,
        bool IsAccepted,
        string Decision
    );
}
