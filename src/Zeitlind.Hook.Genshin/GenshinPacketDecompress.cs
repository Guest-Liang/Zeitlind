using Zeitlind.Core.Interop;
using Zeitlind.Hook.Common;

namespace Zeitlind.Hook.Genshin;

internal readonly unsafe struct GenshinPacketDecompress
{
    private const int CallSiteLength = 34;
    private const int CallOffset = 27;

    private readonly delegate* unmanaged<nint, nint, byte*, uint, void*, uint, byte> _decompress;
    private readonly nint _tcpStatePtr;
    private readonly nint _sharedInfoPtr;

    private GenshinPacketDecompress(
        delegate* unmanaged<nint, nint, byte*, uint, void*, uint, byte> decompress,
        nint tcpStatePtr,
        nint sharedInfoPtr
    )
    {
        _decompress = decompress;
        _tcpStatePtr = tcpStatePtr;
        _sharedInfoPtr = sharedInfoPtr;
    }

    public static GenshinPacketDecompress Locate(nint moduleBase, ParserLocation parser)
    {
        if (moduleBase == 0 || parser.Address == 0)
        {
            throw new InvalidDataException("原神解析器地址无效，无法定位解压函数");
        }

        var pe = PeImage.Open(moduleBase, "YuanShen.exe");
        var parserRva = parser.Rva;
        if (!pe.ContainsRange(parserRva, CallSiteLength))
        {
            throw new InvalidDataException("原神解析器范围过小，无法扫描解压调用");
        }

        var functionEnd = FindFunctionEnd(pe, parserRva);
        var functionLength = checked((int)(functionEnd - parserRva));
        var body = new ReadOnlySpan<byte>(pe.GetPointer(parserRva, (uint)functionLength, "原神解析器"), functionLength);
        var hit = -1;
        for (var offset = 0; offset <= body.Length - CallSiteLength; offset++)
        {
            if (!IsCallSite(body.Slice(offset, CallSiteLength)))
            {
                continue;
            }

            if (hit >= 0)
            {
                throw new InvalidDataException("原神解析器中找到多处解压调用，需要重新分析当前版本");
            }

            hit = offset;
        }

        if (hit < 0)
        {
            throw new InvalidDataException("原神解析器中找不到解压调用，网络压缩实现可能已经改变");
        }

        var site = (byte*)parser.Address + hit;
        var tcpStatePtr = ReadRipRelative(site, 3);
        var sharedInfoPtr = ReadRipRelative(site + 7, 3);
        var call = site + CallOffset;
        var decompress = (nint)(call + 5 + *(int*)(call + 1));
        var image = (byte*)moduleBase;
        var imageSize = (nuint)pe.ImageSize;
        var pointerSize = (nuint)sizeof(nint);
        if (
            tcpStatePtr < (nint)image
            || sharedInfoPtr < (nint)image
            || decompress < (nint)image
            || (nuint)(tcpStatePtr - (nint)image) > imageSize - pointerSize
            || (nuint)(sharedInfoPtr - (nint)image) > imageSize - pointerSize
            || (nuint)(decompress - (nint)image) >= imageSize
        )
        {
            throw new InvalidDataException("原神解压函数或上下文指针超出 YuanShen.exe 映像");
        }

        return new GenshinPacketDecompress(
            (delegate* unmanaged<nint, nint, byte*, uint, void*, uint, byte>)decompress,
            tcpStatePtr,
            sharedInfoPtr
        );
    }

    public bool TryDecompress(ReadOnlySpan<byte> source, uint unzipLength, out byte[] destination)
    {
        destination = [];
        if (
            _decompress == null
            || unzipLength == 0
            || unzipLength > HookProtocol.MaximumPacketBodyLength
            || source.Length == 0
        )
        {
            return false;
        }

        var tcpState = *(nint*)_tcpStatePtr;
        var sharedInfo = *(nint*)_sharedInfoPtr;
        if (tcpState == 0 || sharedInfo == 0)
        {
            return false;
        }

        var output = GC.AllocateUninitializedArray<byte>(checked((int)unzipLength));
        fixed (byte* sourcePointer = source)
        fixed (byte* destinationPointer = output)
        {
            if (
                _decompress(tcpState, sharedInfo, sourcePointer, (uint)source.Length, destinationPointer, unzipLength)
                == 0
            )
            {
                return false;
            }
        }

        destination = output;
        return true;
    }

    private static bool IsCallSite(ReadOnlySpan<byte> window)
    {
        // 两个长度的源寄存器从 7.2 的 esi/rdi 变为 7.3 的 r15d/rbp。
        // 只忽略 REX 和 ModR/M 中的源寄存器位，仍要求长度传给 r9 和 [rsp+28h]。
        return window[..3] is [0x48, 0x8B, 0x0D] // mov rcx, [rip+disp32]
            && window[7..10] is [0x48, 0x8B, 0x15] // mov rdx, [rip+disp32]
            && window[14..17] is [0x4C or 0x4D, 0x63, var input] // movsxd r9, r32
            && (input & 0xF8) == 0xC8
            && window[17..22] is [0x48 or 0x4C, 0x89, var output, 0x24, 0x28] // mov [rsp+28h], r64
            && (output & 0xC7) == 0x44
            && window[22..CallOffset] is [0x48, 0x89, 0x44, 0x24, 0x20] // mov [rsp+20h], rax
            && window[CallOffset] == 0xE8 // call rel32
            && window[32..] is [0x85, 0xC0]; // test eax, eax
    }

    private static nint ReadRipRelative(byte* instruction, int displacementOffset)
    {
        var displacement = *(int*)(instruction + displacementOffset);
        return (nint)(instruction + 7 + displacement);
    }

    private static uint FindFunctionEnd(PeImage pe, uint parserRva)
    {
        return pe.TryFindRuntimeFunction(parserRva, out _, out var end, out _)
            ? end
            : throw new InvalidDataException("异常目录中找不到原神解析器边界");
    }
}
