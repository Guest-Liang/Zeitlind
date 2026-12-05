namespace Zeitlind.Protocol.Achievements;

internal static class AchievementFieldInference
{
    public static uint? InferFinishTimestampField(
        IReadOnlyList<RecordRow> rows,
        uint idFieldNumber,
        DateTimeOffset capturedAt,
        bool useKnownHint,
        uint profileFinishTimestampFieldNumber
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

            if (useKnownHint && fieldNumber == profileFinishTimestampFieldNumber)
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

    public static InferredSnapshotFields InferStatusAndProgress(
        IReadOnlyList<RecordRow> rows,
        uint idFieldNumber,
        uint? finishTimestampFieldNumber,
        bool useKnownHint,
        bool isExactKnownProfile,
        uint profileStatusFieldNumber,
        uint profileProgressFieldNumber
    )
    {
        var statusFieldNumber = InferStatusField(
            rows,
            idFieldNumber,
            finishTimestampFieldNumber,
            useKnownHint,
            isExactKnownProfile,
            profileStatusFieldNumber
        );

        // 进度字段只按已知提示读取，其他字段的原始值仍会保存在备份中。
        uint? progressFieldNumber =
            useKnownHint
            && profileProgressFieldNumber != idFieldNumber
            && profileProgressFieldNumber != finishTimestampFieldNumber
            && profileProgressFieldNumber != statusFieldNumber
            && rows.Any(row => row.ContainsKey(profileProgressFieldNumber))
                ? profileProgressFieldNumber
                : null;

        return new InferredSnapshotFields(
            statusFieldNumber,
            finishTimestampFieldNumber,
            CompletedFlagFieldNumber: null,
            progressFieldNumber,
            TotalProgressFieldNumber: null
        );
    }

    private static uint? InferStatusField(
        IReadOnlyList<RecordRow> rows,
        uint idFieldNumber,
        uint? finishTimestampFieldNumber,
        bool useKnownHint,
        bool isExactKnownProfile,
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

            var isKnownStatusField = useKnownHint && fieldNumber == profileStatusFieldNumber;
            var maximumValue = isKnownStatusField ? uint.MaxValue : byte.MaxValue;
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
            if (distinct == 1 && isExactKnownProfile && isKnownStatusField && values[0] is >= 1 and <= 3)
            {
                return fieldNumber;
            }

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
            if (isKnownStatusField)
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
}

internal readonly record struct InferredSnapshotFields(
    uint? StatusFieldNumber,
    uint? FinishTimestampFieldNumber,
    uint? CompletedFlagFieldNumber,
    uint? ProgressFieldNumber,
    uint? TotalProgressFieldNumber
);
