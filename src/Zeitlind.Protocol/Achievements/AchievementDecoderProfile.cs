using Zeitlind.Core.Games;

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
