using Zeitlind.Protocol.Protobuf;

namespace Zeitlind.Protocol.Achievements;

internal sealed class AchievementRecordReader(AchievementDecoderProfile profile, int minimumRecordCount)
{
    public IReadOnlyList<AchievementRecordCollection> ReadCollections(ProtoMessage root)
    {
        var collections = new List<AchievementRecordCollection>();
        CollectRecordCollections([root], [], depth: 0, collections);
        return collections;
    }

    private void CollectRecordCollections(
        IReadOnlyList<ProtoMessage> containers,
        IReadOnlyList<uint> pathPrefix,
        int depth,
        ICollection<AchievementRecordCollection> output
    )
    {
        if (depth >= profile.MaximumTraversalDepth)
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

            if (rows.Count >= minimumRecordCount)
            {
                output.Add(new AchievementRecordCollection(path, rows));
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
        if (message.Fields.Count is < 1 || message.Fields.Count > profile.MaximumFieldsPerRecord)
        {
            return false;
        }

        foreach (var field in message.Fields)
        {
            if (field.WireType == ProtoWireType.Varint)
            {
                if (!row.TryAdd(field.Number, field.Varint) && profile.RejectDuplicateVarints)
                {
                    row.Clear();
                    return false;
                }
            }
            else if (
                field.WireType == ProtoWireType.LengthDelimited
                && profile.PackedVarintFieldNumbers.Contains(field.Number)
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
}

internal sealed record AchievementRecordCollection(IReadOnlyList<uint> Path, IReadOnlyList<RecordRow> Rows);

internal sealed class RecordRow : Dictionary<uint, ulong>
{
    public Dictionary<uint, ulong[]>? PackedVarints { get; set; }
}
