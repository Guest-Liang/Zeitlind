using System.Buffers.Binary;
using Zeitlind.Core.Interop;

namespace Zeitlind.Hook.Common;

public readonly ref struct PlainPacketFrame
{
    public PlainPacketFrame(ushort commandId, ReadOnlySpan<byte> header, ReadOnlySpan<byte> body)
    {
        CommandId = commandId;
        Header = header;
        Body = body;
    }

    public ushort CommandId { get; }

    public ReadOnlySpan<byte> Header { get; }

    public ReadOnlySpan<byte> Body { get; }
}

public static unsafe class PlainPacketFrameParser
{
    private const int MinimumPacketLength = 16;
    private const int PacketPrefixLength = 12;
    private const int PacketSuffixLength = 4;

    public static bool TryParse(
        nint managedArray,
        uint offset,
        int availableLength,
        uint headMagic,
        uint tailMagic,
        out PlainPacketFrame frame
    )
    {
        frame = default;
        if (
            availableLength < MinimumPacketLength
            || !Il2CppByteArray.TryGetData(managedArray, out var data, out var arrayLength)
        )
        {
            return false;
        }

        if ((nuint)offset >= arrayLength)
        {
            return false;
        }

        var remainingArrayLength = arrayLength - offset;
        if (remainingArrayLength < MinimumPacketLength)
        {
            return false;
        }

        var packet = data + offset;
        var prefix = new ReadOnlySpan<byte>(packet, PacketPrefixLength);
        if (BinaryPrimitives.ReadUInt32BigEndian(prefix) != headMagic)
        {
            return false;
        }

        var commandId = BinaryPrimitives.ReadUInt16BigEndian(prefix[4..]);
        var headerLength = BinaryPrimitives.ReadUInt16BigEndian(prefix[6..]);
        var bodyLength = BinaryPrimitives.ReadUInt32BigEndian(prefix[8..]);
        if (bodyLength > HookProtocol.MaximumPacketBodyLength)
        {
            return false;
        }

        var totalLength = (ulong)PacketPrefixLength + headerLength + bodyLength + PacketSuffixLength;
        if (totalLength > (ulong)availableLength || totalLength > remainingArrayLength)
        {
            return false;
        }

        var span = new ReadOnlySpan<byte>(packet, checked((int)totalLength));
        var header = span.Slice(PacketPrefixLength, headerLength);
        var body = span.Slice(PacketPrefixLength + headerLength, checked((int)bodyLength));
        var tail = span[^PacketSuffixLength..];
        if (BinaryPrimitives.ReadUInt32BigEndian(tail) != tailMagic)
        {
            return false;
        }

        frame = new PlainPacketFrame(commandId, header, body);
        return true;
    }
}
