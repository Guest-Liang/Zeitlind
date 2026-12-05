using System.Buffers.Binary;
using Zeitlind.Core.Interop;
using Zeitlind.Hook.Common;

namespace Zeitlind.Hook.Genshin;

internal readonly ref struct GenshinPacketFrame
{
    public GenshinPacketFrame(ushort commandId, ReadOnlySpan<byte> header, ReadOnlySpan<byte> body)
    {
        CommandId = commandId;
        Header = header;
        Body = body;
    }

    public ushort CommandId { get; }

    public ReadOnlySpan<byte> Header { get; }

    public ReadOnlySpan<byte> Body { get; }
}

internal static unsafe class GenshinPacketFrameParser
{
    internal const ushort HeadMagic = 0x4567;
    internal const ushort TailMagic = 0x89AB;

    private const int MinimumPacketLength = 12;
    private const int PacketPrefixLength = 10;
    private const int PacketSuffixLength = 2;

    public static bool TryParse(nint managedArray, int availableLength, out GenshinPacketFrame frame)
    {
        frame = default;
        if (
            availableLength < MinimumPacketLength
            || !Il2CppByteArray.TryGetData(managedArray, out var packet, out var arrayLength)
        )
        {
            return false;
        }

        if (arrayLength < MinimumPacketLength)
        {
            return false;
        }

        var prefix = new ReadOnlySpan<byte>(packet, PacketPrefixLength);
        if (BinaryPrimitives.ReadUInt16BigEndian(prefix) != HeadMagic)
        {
            return false;
        }

        var commandId = BinaryPrimitives.ReadUInt16BigEndian(prefix[2..]);
        var headerLength = BinaryPrimitives.ReadUInt16BigEndian(prefix[4..]);
        var bodyLength = BinaryPrimitives.ReadUInt32BigEndian(prefix[6..]);
        if (bodyLength > HookProtocol.MaximumPacketBodyLength)
        {
            return false;
        }

        var totalLength = (ulong)PacketPrefixLength + headerLength + bodyLength + PacketSuffixLength;
        if (totalLength > (ulong)availableLength || totalLength > arrayLength)
        {
            return false;
        }

        var span = new ReadOnlySpan<byte>(packet, checked((int)totalLength));
        var header = span.Slice(PacketPrefixLength, headerLength);
        var body = span.Slice(PacketPrefixLength + headerLength, checked((int)bodyLength));
        var tail = span[^PacketSuffixLength..];
        if (BinaryPrimitives.ReadUInt16BigEndian(tail) != TailMagic)
        {
            return false;
        }

        frame = new GenshinPacketFrame(commandId, header, body);
        return true;
    }

    public static bool TryGetDecompressedSize(ReadOnlySpan<byte> header, out uint unzipLength)
    {
        unzipLength = 0;
        var offset = 0;
        while (offset < header.Length)
        {
            if (!TryReadVarint(header, ref offset, out var tag) || tag == 0)
            {
                return false;
            }

            if (tag == 64)
            {
                if (!TryReadVarint(header, ref offset, out var length) || length == 0 || length > uint.MaxValue)
                {
                    return false;
                }

                unzipLength = (uint)length;
                return true;
            }

            switch (tag & 7)
            {
                case 0:
                    if (!TryReadVarint(header, ref offset, out _))
                    {
                        return false;
                    }

                    break;
                case 1:
                    if (!TryAdvance(header, ref offset, sizeof(ulong)))
                    {
                        return false;
                    }

                    break;
                case 2:
                    if (
                        !TryReadVarint(header, ref offset, out var len)
                        || len > int.MaxValue
                        || !TryAdvance(header, ref offset, (int)len)
                    )
                    {
                        return false;
                    }

                    break;
                case 5:
                    if (!TryAdvance(header, ref offset, sizeof(uint)))
                    {
                        return false;
                    }

                    break;
                default:
                    return false;
            }

            if (offset > header.Length)
            {
                return false;
            }
        }

        return false;
    }

    private static bool TryAdvance(ReadOnlySpan<byte> span, ref int offset, int count)
    {
        if ((uint)offset > (uint)span.Length || count < 0 || count > span.Length - offset)
        {
            return false;
        }

        offset += count;
        return true;
    }

    private static bool TryReadVarint(ReadOnlySpan<byte> span, ref int offset, out ulong value)
    {
        value = 0;
        for (var i = 0; i < 10; i++)
        {
            if (offset >= span.Length)
            {
                return false;
            }

            var b = span[offset++];
            if (i == 9 && b > 1)
            {
                return false;
            }

            value |= (ulong)(b & 0x7F) << (i * 7);
            if (b < 0x80)
            {
                return true;
            }
        }

        return false;
    }
}
