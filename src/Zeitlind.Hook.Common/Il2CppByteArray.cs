namespace Zeitlind.Hook.Common;

/// <summary>
/// 读取 64 位 IL2CPP 托管 <c>byte[]</c> 对象头的长度与数据指针。
/// </summary>
public static unsafe class Il2CppByteArray
{
    // 64 位 IL2CPP Il2CppArray 头布局：klass (8) + monitor (8) + bounds (8) + max_length (8) = 0x20。
    private const int LengthOffset = 0x18;
    private const int DataOffset = 0x20;

    public static bool TryGetData(nint managedArray, out byte* data, out nuint length)
    {
        if (managedArray == 0)
        {
            data = null;
            length = 0;
            return false;
        }

        length = *(nuint*)(managedArray + LengthOffset);
        data = (byte*)managedArray + DataOffset;
        return true;
    }
}
