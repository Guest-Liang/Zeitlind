using System.Runtime.InteropServices;

namespace Zeitlind.Hook.Common;

/// <summary>
/// 读取 64 位 IL2CPP 托管 <c>byte[]</c> 对象头的长度与数据指针。
/// </summary>
public static unsafe class Il2CppByteArray
{
    [StructLayout(LayoutKind.Sequential)]
    private readonly struct ArrayHeader
    {
        public readonly nint Klass;
        public readonly nint Monitor;
        public readonly nint Bounds;
        public readonly nuint MaxLength;
    }

    public static bool TryGetData(nint managedArray, out byte* data, out nuint length)
    {
        if (managedArray == 0)
        {
            data = null;
            length = 0;
            return false;
        }

        var header = (ArrayHeader*)managedArray;
        length = header->MaxLength;
        data = (byte*)(header + 1);
        return true;
    }
}
