using Zeitlind.Core.Achievements;
using Zeitlind.Core.Games;
using Zeitlind.Protocol.Capture;
using Zeitlind.Protocol.Metadata;
using Zeitlind.Protocol.Protobuf;

namespace Zeitlind.Protocol.Achievements;

internal sealed record AchievementDecoderProfile
{
    public required GameKind Game { get; init; }

    public required uint FullSnapshotCommandId { get; init; }

    public required string RecordFieldPath { get; init; }

    public required uint IdFieldNumber { get; init; }

    public required uint FinishTimestampFieldNumber { get; init; }

    public IReadOnlyList<uint> PackedVarintFieldNumbers { get; init; } = [];

    public int MinimumPacketBodyLength { get; init; } = 8;

    public int MaximumTraversalDepth { get; init; } = 5;

    public int MaximumFieldsPerRecord { get; init; } = 64;

    public bool RejectDuplicateVarints { get; init; }

    public int MinimumPlausibleRowPercent { get; init; }
}

internal readonly record struct InferredSnapshotFields(
    uint? StatusFieldNumber,
    uint? FinishTimestampFieldNumber,
    uint? CompletedFlagFieldNumber,
    uint? ProgressFieldNumber,
    uint? TotalProgressFieldNumber
);

internal abstract class AchievementSnapshotDecoderBase
{
    protected const int MinimumVerifiedRecordCount = 3;
    private const int MinimumDiscoveredRecordCount = 20;

    private readonly AchievementCatalog _catalog;
    private readonly string _gameVersion;
    private readonly AchievementDecoderProfile _profile;

    protected AchievementSnapshotDecoderBase(
        AchievementCatalog catalog,
        string gameVersion,
        AchievementDecoderProfile profile
    )
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _gameVersion = string.IsNullOrWhiteSpace(gameVersion) ? "unknown" : gameVersion;
        _profile = profile ?? throw new ArgumentNullException(nameof(profile));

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

        var collections = new List<RecordCollection>();
        CollectRecordCollections([root], [], depth: 0, collections);

        SnapshotCandidate? best = null;
        foreach (var collection in collections)
        {
            var candidate = EvaluateCollection(packet, collection);
            if (candidate is not null && (best is null || IsBetter(candidate, best)))
            {
                best = candidate;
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

    protected static uint? InferStatusField(
        IReadOnlyList<RecordRow> rows,
        uint idFieldNumber,
        uint? finishTimestampFieldNumber,
        bool useKnownHint,
        uint profileStatusFieldNumber
    )
    {
        if (finishTimestampFieldNumber is null)
        {
            return null;
        }

        uint? bestField = null;
        var bestScore = long.MinValue;
        foreach (var fieldNumber in rows.SelectMany(static row => row.Keys).Distinct())
        {
            if (fieldNumber == idFieldNumber || fieldNumber == finishTimestampFieldNumber)
            {
                continue;
            }

            var observed = 0;
            var values = new uint[rows.Count];
            var valid = true;
            for (var index = 0; index < rows.Count; index++)
            {
                if (!rows[index].TryGetValue(fieldNumber, out var rawValue))
                {
                    values[index] = 0;
                    continue;
                }

                observed++;
                var maximumValue =
                    useKnownHint && fieldNumber == profileStatusFieldNumber ? uint.MaxValue : byte.MaxValue;
                if (rawValue > maximumValue)
                {
                    valid = false;
                    break;
                }

                values[index] = (uint)rawValue;
            }

            if (!valid || observed == 0)
            {
                continue;
            }

            var distinct = values.Distinct().Count();
            if (distinct is < 2 or > 16)
            {
                continue;
            }

            var correctlySeparated = values
                .Select(
                    (value, index) =>
                        new
                        {
                            Value = value,
                            Completed = rows[index].TryGetValue(finishTimestampFieldNumber.Value, out var rawTimestamp)
                                && rawTimestamp > 0,
                        }
                )
                .GroupBy(static item => item.Value)
                .Sum(static group =>
                    Math.Max(group.Count(static item => item.Completed), group.Count(static item => !item.Completed))
                );
            if (correctlySeparated * 10 < rows.Count * 8)
            {
                continue;
            }

            var score = correctlySeparated * 10_000L + observed * 10L - distinct;
            if (useKnownHint && fieldNumber == profileStatusFieldNumber)
            {
                // 这仅用于提示字段位置。数值会按观测到的原始值保留，
                // 并由各输出格式自行解释。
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

    protected static uint? InferProgressField(
        IReadOnlyList<RecordRow> rows,
        uint idFieldNumber,
        uint? finishTimestampFieldNumber,
        uint? statusFieldNumber,
        bool useKnownHint,
        uint profileProgressFieldNumber
    )
    {
        if (
            useKnownHint
            && profileProgressFieldNumber != idFieldNumber
            && profileProgressFieldNumber != finishTimestampFieldNumber
            && profileProgressFieldNumber != statusFieldNumber
            && rows.Any(row => row.ContainsKey(profileProgressFieldNumber))
        )
        {
            return profileProgressFieldNumber;
        }

        // 仅凭数值特征无法可靠地推断进度。完整的原始 varint 映射会保留在备份中，以便后续确认协议结构。
        return null;
    }

    private SnapshotCandidate? EvaluateCollection(CapturedPacket packet, RecordCollection collection)
    {
        SnapshotCandidate? best = null;
        var possibleIdFields = collection.Rows.SelectMany(static row => row.Keys).Distinct().Order().ToArray();

        foreach (var idFieldNumber in possibleIdFields)
        {
            var candidate = EvaluateIdField(packet, collection, idFieldNumber);
            if (candidate is not null && (best is null || IsBetter(candidate, best)))
            {
                best = candidate;
            }
        }

        return best;
    }

    private SnapshotCandidate? EvaluateIdField(CapturedPacket packet, RecordCollection collection, uint idFieldNumber)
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
        var finishTimestampFieldNumber = InferFinishTimestampField(
            plausibleRows,
            idFieldNumber,
            packet.CapturedAt,
            usesKnownRecordShape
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

    private uint? InferFinishTimestampField(
        IReadOnlyList<RecordRow> rows,
        uint idFieldNumber,
        DateTimeOffset capturedAt,
        bool useKnownHint
    )
    {
        uint? bestField = null;
        var bestScore = long.MinValue;
        foreach (var fieldNumber in rows.SelectMany(static row => row.Keys).Distinct())
        {
            if (fieldNumber == idFieldNumber || !TryScoreTimestampField(rows, fieldNumber, capturedAt, out var score))
            {
                continue;
            }

            if (useKnownHint && fieldNumber == _profile.FinishTimestampFieldNumber)
            {
                // 已知字段提示可用于打破原本无法区分的平局，但新观测到的
                // 仅在部分记录中出现的时间戳字段，仍应优先于在所有记录中都存在的提示字段。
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

    private static bool TryScoreTimestampField(
        IReadOnlyList<RecordRow> rows,
        uint fieldNumber,
        DateTimeOffset capturedAt,
        out long score
    )
    {
        score = 0;
        var observed = 0;
        var positive = 0;

        foreach (var row in rows)
        {
            if (!row.TryGetValue(fieldNumber, out var rawValue))
            {
                continue;
            }

            observed++;
            if (rawValue == 0)
            {
                continue;
            }

            positive++;
            if (rawValue > long.MaxValue || !AchievementTimestampEvidence.IsPlausible((long)rawValue, capturedAt))
            {
                score = 0;
                return false;
            }
        }

        if (positive == 0)
        {
            return false;
        }

        // 完成时间戳通常只存在于已完成的记录中。相比在所有记录中都存在的
        // 时间戳（例如接受时间），应优先选择具有这种分布特征的字段。
        var partialCompletionBonus = positive < rows.Count ? 1_000_000_000L : 0L;
        score = partialCompletionBonus + positive * 1_000L + observed;
        return true;
    }

    private IReadOnlyList<AchievementRecord>? BuildRecords(
        IReadOnlyList<RecordRow> rows,
        uint idFieldNumber,
        in InferredSnapshotFields fields,
        DateTimeOffset capturedAt,
        bool isExactKnownProfile
    )
    {
        var byId = new Dictionary<uint, AchievementRecord>();

        foreach (var row in rows)
        {
            if (!row.TryGetValue(idFieldNumber, out var rawId) || rawId > uint.MaxValue)
            {
                continue;
            }

            var id = (uint)rawId;
            if (!IsPlausibleAchievementId(id))
            {
                continue;
            }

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

    private void CollectRecordCollections(
        IReadOnlyList<ProtoMessage> containers,
        IReadOnlyList<uint> pathPrefix,
        int depth,
        ICollection<RecordCollection> output
    )
    {
        if (depth >= _profile.MaximumTraversalDepth)
        {
            return;
        }

        var childrenByField = new Dictionary<uint, List<ProtoMessage>>();
        foreach (var container in containers)
        {
            foreach (var field in container.Fields)
            {
                if (
                    field.WireType != ProtoWireType.LengthDelimited
                    || !ProtoWire.TryParse(field.Bytes, out var child)
                    || child is null
                )
                {
                    continue;
                }

                if (!childrenByField.TryGetValue(field.Number, out var children))
                {
                    children = [];
                    childrenByField.Add(field.Number, children);
                }

                children.Add(child);
            }
        }

        foreach (var pair in childrenByField.OrderBy(static pair => pair.Key))
        {
            var path = AppendPath(pathPrefix, pair.Key);
            var rows = new List<RecordRow>();
            foreach (var child in pair.Value)
            {
                if (TryCreateRecordRow(child, out var row))
                {
                    rows.Add(row);
                }
            }

            if (rows.Count >= MinimumVerifiedRecordCount)
            {
                output.Add(new RecordCollection(path, rows));
            }

            CollectRecordCollections(pair.Value, path, depth + 1, output);
        }
    }

    private static uint[] AppendPath(IReadOnlyList<uint> prefix, uint fieldNumber)
    {
        var path = new uint[prefix.Count + 1];
        for (var index = 0; index < prefix.Count; index++)
        {
            path[index] = prefix[index];
        }

        path[^1] = fieldNumber;
        return path;
    }

    private bool TryCreateRecordRow(ProtoMessage message, out RecordRow row)
    {
        row = new RecordRow();
        if (message.Fields.Count is < 1 || message.Fields.Count > _profile.MaximumFieldsPerRecord)
        {
            return false;
        }

        foreach (var field in message.Fields)
        {
            if (field.WireType == ProtoWireType.Varint)
            {
                if (!row.TryAdd(field.Number, field.Varint) && _profile.RejectDuplicateVarints)
                {
                    row.Clear();
                    return false;
                }
            }
            else if (
                field.WireType == ProtoWireType.LengthDelimited
                && _profile.PackedVarintFieldNumbers.Contains(field.Number)
                && ProtoWire.TryParsePackedVarints(field.Bytes, out var values)
            )
            {
                // Wire type 2 也用于字符串、字节数据和子消息。
                // 只有经当前协议配置确认的字段才会按 packed varint 进行解码。
                var packedVarints = row.PackedVarints ??= [];
                if (packedVarints.TryGetValue(field.Number, out var previous))
                {
                    packedVarints[field.Number] = [.. previous, .. values];
                }
                else
                {
                    packedVarints.Add(field.Number, values);
                }
            }
        }

        return row.Count != 0;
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

    protected sealed class RecordRow : Dictionary<uint, ulong>
    {
        public Dictionary<uint, ulong[]>? PackedVarints { get; set; }
    }

    private sealed record RecordCollection(IReadOnlyList<uint> Path, IReadOnlyList<RecordRow> Rows);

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
