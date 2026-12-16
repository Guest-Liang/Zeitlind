using System.Buffers.Binary;
using System.Text;

namespace Zeitlind.Hook.Common;

/// <summary>
/// 明文包解析器在目标模块中的位置，以及可以安全覆盖的入口字节数。
/// </summary>
public readonly record struct ParserLocation(nint Address, uint Rva, int PatchSize);

/// <summary>
/// 定位明文包解析器。
///
/// 这里不锚定入口机器码。函数序言里的寄存器搬运指令由编译器的寄存器分配决定，
/// 游戏重新编译一次就可能改变，固定字节特征会随版本失效。改为锚定两个更稳定的事实：
///
/// 1. 调用方传入的包头与包尾魔数是网络协议常量，由服务端和客户端共同约定，
///    不随客户端重新编译而改变；
/// 2. x64 PE 的异常目录（<c>.pdata</c>）由编译器为每个函数生成，可以把任意函数内
///    地址精确还原成函数入口，无需猜测函数边界。
///
/// 于是流程为：在可执行节里找出两个魔数的全部出现位置，用异常目录把它们归属到各自
/// 的函数，取同时包含两个魔数的函数；若不止一个，再要求魔数出现在比较指令的立即数
/// 上（解析器校验魔数，构造器只写入魔数）。最后用 <c>UNWIND_INFO</c> 证明入口序言
/// 只由 push 和栈分配构成，因而可以整段搬进 trampoline。
/// </summary>
public static unsafe class ParserLocator
{
    private const int JumpSize = 14;
    private const int MaxPatchSize = 32;
    private const int MaxMagicHits = 256;

    private const byte UwopPushNonvol = 0;
    private const byte UwopAllocLarge = 1;
    private const byte UwopAllocSmall = 2;
    private const byte UwopSetFpreg = 3;
    private const byte UwopSaveNonvol = 4;
    private const byte UwopSaveNonvolFar = 5;
    private const byte UwopSaveXmm128 = 8;
    private const byte UwopSaveXmm128Far = 9;
    private const byte UwopPushMachframe = 10;

    private const byte UnwFlagChainInfo = 0x4;

    private sealed class Candidate
    {
        public uint Begin;
        public uint End;
        public uint UnwindInfo;
        public bool HasHead;
        public bool HasTail;
        public bool ComparesMagic;
    }

    public static ParserLocation Locate(nint moduleBase, string moduleName, uint headMagic, uint tailMagic)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleName);
        var pe = PeImage.Open(moduleBase, moduleName);
        var image = pe.Image;
        pe.GetExceptionTable(out var functionTable, out var functionCount);

        var headPattern = ToLittleEndianBytes(headMagic);
        var tailPattern = ToLittleEndianBytes(tailMagic);

        var headHits = new List<uint>();
        var tailHits = new List<uint>();
        ScanExecutableSections(pe, headPattern, tailPattern, headHits, tailHits);

        if (headHits.Count == 0 || tailHits.Count == 0)
        {
            throw new InvalidDataException(
                $"可执行节中找不到成对的包头/包尾魔数（包头 {headHits.Count} 处，包尾 {tailHits.Count} 处），网络协议可能已经改变"
            );
        }

        var candidates = new List<Candidate>();
        CollectCandidates(pe, functionTable, functionCount, headHits, isHead: true, candidates);
        CollectCandidates(pe, functionTable, functionCount, tailHits, isHead: false, candidates);

        var matched = new List<Candidate>();
        foreach (var candidate in candidates)
        {
            if (candidate.HasHead && candidate.HasTail)
            {
                matched.Add(candidate);
            }
        }

        if (matched.Count == 0)
        {
            throw new InvalidDataException("没有任何函数同时引用包头和包尾魔数，无法确定明文包解析器");
        }

        var target = SelectParser(matched);
        var patchSize = ComputeRelocatablePatchSize(pe, target.Begin, target.End, target.UnwindInfo);

        return new ParserLocation((nint)(image + target.Begin), target.Begin, patchSize);
    }

    private static Candidate SelectParser(List<Candidate> matched)
    {
        if (matched.Count == 1)
        {
            return matched[0];
        }

        // 解析器校验魔数，编解码器构造函数只把魔数写进对象字段。只有前者会把魔数
        // 当成比较指令的立即数。
        Candidate? comparing = null;
        var comparingCount = 0;
        foreach (var candidate in matched)
        {
            if (candidate.ComparesMagic)
            {
                comparing = candidate;
                comparingCount++;
            }
        }

        if (comparingCount == 1 && comparing is not null)
        {
            return comparing;
        }

        var described = new StringBuilder();
        foreach (var candidate in matched)
        {
            if (described.Length != 0)
            {
                described.Append('、');
            }

            described.Append($"RVA 0x{candidate.Begin:X}（大小 0x{candidate.End - candidate.Begin:X}");
            described.Append(candidate.ComparesMagic ? "，含魔数比较）" : "）");
        }

        throw new InvalidDataException(
            $"有 {matched.Count} 个函数同时引用包头和包尾魔数，无法区分明文包解析器：{described}，需要重新分析当前游戏版本"
        );
    }

    private static void CollectCandidates(
        PeImage pe,
        byte* functionTable,
        int functionCount,
        List<uint> hits,
        bool isHead,
        List<Candidate> candidates
    )
    {
        foreach (var hit in hits)
        {
            if (
                !PeImage.TryFindRuntimeFunction(
                    functionTable,
                    functionCount,
                    hit,
                    out var begin,
                    out var end,
                    out var unwind
                )
            )
            {
                // 落在任何函数之外的命中只是恰好相同的数据，忽略
                continue;
            }

            ValidateRuntimeFunction(pe, begin, end, unwind);
            if (end - hit < sizeof(uint))
            {
                continue;
            }

            // 先在命中所在的函数片段内检查指令，再沿展开信息归并到主函数。
            var prefix = new ReadOnlySpan<byte>(pe.Image + begin, checked((int)(hit - begin)));
            var comparesMagic = IsCompareImmediate(prefix);
            FollowChainedUnwindInfo(pe, ref begin, ref end, ref unwind);

            Candidate? candidate = null;
            foreach (var item in candidates)
            {
                if (item.Begin == begin)
                {
                    candidate = item;
                    break;
                }
            }

            if (candidate is null)
            {
                candidate = new Candidate
                {
                    Begin = begin,
                    End = end,
                    UnwindInfo = unwind,
                };
                candidates.Add(candidate);
            }

            if (isHead)
            {
                candidate.HasHead = true;
            }
            else
            {
                candidate.HasTail = true;
            }

            candidate.ComparesMagic |= comparesMagic;
        }
    }

    private static void ScanExecutableSections(
        PeImage pe,
        ReadOnlySpan<byte> headPattern,
        ReadOnlySpan<byte> tailPattern,
        List<uint> headHits,
        List<uint> tailHits
    )
    {
        for (var sectionIndex = 0; sectionIndex < pe.SectionCount; sectionIndex++)
        {
            var section = pe.GetSection(sectionIndex);

            if (
                (section.Characteristics & NativeMethods.ImageScnMemExecute) == 0
                || section.VirtualSize < sizeof(uint)
                || section.VirtualAddress >= pe.ImageSize
            )
            {
                continue;
            }

            var safeSize = pe.GetMappedSize(section);
            var span = new ReadOnlySpan<byte>(pe.Image + section.VirtualAddress, (int)Math.Min(safeSize, int.MaxValue));

            CollectOccurrences(span, section.VirtualAddress, headPattern, headHits);
            CollectOccurrences(span, section.VirtualAddress, tailPattern, tailHits);
        }
    }

    private static void CollectOccurrences(
        ReadOnlySpan<byte> haystack,
        uint baseRva,
        ReadOnlySpan<byte> needle,
        List<uint> hits
    )
    {
        var offset = 0;
        while (offset <= haystack.Length - needle.Length)
        {
            var found = haystack[offset..].IndexOf(needle);
            if (found < 0)
            {
                return;
            }

            offset += found;
            hits.Add(baseRva + (uint)offset);
            if (hits.Count > MaxMagicHits)
            {
                throw new InvalidDataException("魔数在可执行节中出现次数异常，拒绝继续定位解析器");
            }

            offset++;
        }
    }

    /// <summary>
    /// 大函数可能被拆成多个 RUNTIME_FUNCTION 片段，片段的 UNWIND_INFO 用
    /// UNW_FLAG_CHAININFO 指回主体。沿链回到真正的函数入口。
    /// </summary>
    private static void FollowChainedUnwindInfo(PeImage pe, ref uint begin, ref uint end, ref uint unwind)
    {
        for (var depth = 0; depth < 8; depth++)
        {
            var info = pe.GetPointer(unwind, 4, "UNWIND_INFO 头");
            if (((info[0] >> 3) & UnwFlagChainInfo) == 0)
            {
                return;
            }

            var codeCount = info[2];
            var chainOffset = checked(4U + checked((uint)((codeCount + 1) & ~1) * 2U));
            var chainRva = checked(unwind + chainOffset);
            var chain = pe.GetPointer(chainRva, 12, "链式 RUNTIME_FUNCTION");
            begin = *(uint*)chain;
            end = *(uint*)(chain + 4);
            unwind = *(uint*)(chain + 8);
            ValidateRuntimeFunction(pe, begin, end, unwind);
        }

        throw new InvalidDataException("UNWIND_INFO 链超过 8 层，拒绝继续解析");
    }

    private static void ValidateRuntimeFunction(PeImage pe, uint begin, uint end, uint unwind)
    {
        if (begin >= end || !pe.ContainsRange(begin, end - begin) || !pe.ContainsRange(unwind, 4))
        {
            throw new InvalidDataException("异常目录包含越界的 RUNTIME_FUNCTION");
        }
    }

    /// <summary>
    /// 判断魔数是否紧跟在 cmp eax 或 cmp r/m32 的操作数编码之后。
    /// REX 扩展寄存器编号，不影响从操作码到立即数的距离。
    /// </summary>
    private static bool IsCompareImmediate(ReadOnlySpan<byte> prefix)
    {
        if (prefix is [.., 0x3D]) // cmp eax, imm32
        {
            return true;
        }

        // 81 /7 后可能有 SIB 和位移，立即数必须恰好从魔数开始。
        const int maxLength = 2 + 1 + sizeof(int);
        for (var length = 2; length <= Math.Min(prefix.Length, maxLength); length++)
        {
            var code = prefix[^length..];
            var modrm = code[1];
            if (code[0] != 0x81 || (modrm & 0x38) != 0x38)
            {
                continue;
            }

            var mod = modrm >> 6;
            var baseRegister = modrm & 7;
            var index = 2;
            if (mod != 3 && baseRegister == 4)
            {
                if (index == length)
                {
                    continue;
                }

                baseRegister = code[index++] & 7;
            }

            var displacement = mod switch
            {
                0 when baseRegister == 5 => sizeof(int), // RIP 相对或无基址的 SIB
                1 => sizeof(sbyte),
                2 => sizeof(int),
                _ => 0,
            };
            if (index + displacement == length)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 用 UNWIND_INFO 求出可以安全覆盖的入口字节数。
    ///
    /// UNWIND_CODE 的 CodeOffset 是"该操作对应指令之后那条指令的偏移"，也就是一个
    /// 确定的指令边界。逐条核对每个操作的实际机器码长度是否与它的 CodeOffset 连续
    /// 衔接，可以证明从函数入口到该边界之间只有 push 和栈分配指令——它们都不含
    /// RIP 相对寻址和相对跳转，可以原样搬进 trampoline。取第一个不小于 14 字节
    /// 的边界作为补丁长度。
    /// </summary>
    private static int ComputeRelocatablePatchSize(PeImage pe, uint functionRva, uint functionEndRva, uint unwindRva)
    {
        var info = pe.GetPointer(unwindRva, 4, "UNWIND_INFO 头");
        var version = (byte)(info[0] & 0x07);
        if (version != 1)
        {
            throw new InvalidDataException($"解析器的 UNWIND_INFO 版本为 {version}，当前只支持版本 1");
        }

        if ((info[3] & 0x0F) != 0)
        {
            throw new InvalidDataException("解析器使用帧指针序言，无法确认入口字节可以安全搬迁");
        }

        var codeCount = info[2];
        var codesRva = checked(unwindRva + 4U);
        var codeBytes = checked((uint)codeCount * 2U);
        var codes = new ReadOnlySpan<byte>(pe.GetPointer(codesRva, codeBytes, "UNWIND_CODE"), (int)codeBytes);

        Span<int> operationSlots = stackalloc int[byte.MaxValue + 1];
        var operationCount = 0;
        var slot = 0;
        while (slot < codeCount)
        {
            var operation = (byte)(codes[(slot * 2) + 1] & 0x0F);
            var operationInfo = (byte)(codes[(slot * 2) + 1] >> 4);
            var slots = SlotsFor(operation, operationInfo);
            if (slots == 0 || slot > codeCount - slots)
            {
                throw new InvalidDataException($"解析器的 UNWIND_INFO 含有无效操作 {operation}");
            }

            operationSlots[operationCount++] = slot;
            slot += slots;
        }

        var consumed = 0;
        var prologLength = (int)Math.Min(info[1], functionEndRva - functionRva);
        var prolog = new ReadOnlySpan<byte>(pe.Image + functionRva, prologLength);

        // UNWIND_CODE 按执行顺序倒序存放，倒着遍历即为序言的执行顺序。
        for (var index = operationCount - 1; index >= 0; index--)
        {
            var unwind = codes[(operationSlots[index] * 2)..];
            var endOffset = unwind[0];
            if (
                endOffset <= consumed
                || endOffset > prolog.Length
                || !MatchesUnwindOperation(prolog[consumed..endOffset], unwind)
            )
            {
                // 两个边界之间必须恰好是一条匹配的指令，不能夹有其他操作。
                break;
            }

            consumed = endOffset;
            if (consumed >= JumpSize)
            {
                return consumed <= MaxPatchSize
                    ? consumed
                    : throw new InvalidDataException($"解析器序言的可搬迁长度为 {consumed} 字节，超出上限");
            }
        }

        throw new InvalidDataException($"解析器入口只有 {consumed} 字节可以安全搬迁，放不下 {JumpSize} 字节绝对跳转");
    }

    private static int SlotsFor(byte operation, byte operationInfo) =>
        operation switch
        {
            UwopPushNonvol or UwopAllocSmall or UwopSetFpreg or UwopPushMachframe => 1,
            UwopAllocLarge when operationInfo == 0 => 2,
            UwopAllocLarge when operationInfo == 1 => 3,
            UwopSaveNonvol or UwopSaveXmm128 => 2,
            UwopSaveNonvolFar or UwopSaveXmm128Far => 3,
            _ => 0,
        };

    /// <summary>
    /// 只接受与展开信息记录的寄存器或栈大小一致的 push 和 sub rsp。
    /// </summary>
    private static bool MatchesUnwindOperation(ReadOnlySpan<byte> code, ReadOnlySpan<byte> unwind)
    {
        var operation = unwind[1] & 0x0F;
        var info = unwind[1] >> 4;
        if (operation == UwopPushNonvol)
        {
            // push 的寄存器编号由操作码低三位和可选前缀的 REX.B 组成。
            var register = code switch
            {
                [>= 0x50 and <= 0x57] => code[0] & 7,
                [>= 0x40 and <= 0x4F, >= 0x50 and <= 0x57] => ((code[0] & 1) << 3) | (code[1] & 7),
                _ => -1,
            };
            return register == info;
        }

        // 展开信息按分配大小分类，指令按有符号立即数宽度编码。例如 128 字节
        // 仍属于 ALLOC_SMALL，但 sub rsp 需要 imm32。
        var stackSize = operation switch
        {
            UwopAllocSmall => (info + 1) * 8,
            UwopAllocLarge when info == 0 => BinaryPrimitives.ReadUInt16LittleEndian(unwind[2..]) * 8,
            UwopAllocLarge => BinaryPrimitives.ReadInt32LittleEndian(unwind[2..]),
            _ => 0,
        };
        return stackSize > 0
            && code switch
            {
                [0x48, 0x83, 0xEC, var size] => (sbyte)size == stackSize,
                [0x48, 0x81, 0xEC, _, _, _, _] => BinaryPrimitives.ReadInt32LittleEndian(code[3..]) == stackSize,
                _ => false,
            };
    }

    private static byte[] ToLittleEndianBytes(uint value)
    {
        var bytes = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        return bytes;
    }
}
