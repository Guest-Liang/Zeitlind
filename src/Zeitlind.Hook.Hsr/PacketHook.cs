using System.Runtime.InteropServices;
using Zeitlind.Hook.Common;

namespace Zeitlind.Hook.Hsr;

internal static unsafe class PacketHook
{
    /// <summary>
    /// 解析器定位方式和被 Hook 函数 ABI 的版本。语义改变时递增。
    /// </summary>
    public const int LocatorVersion = 2;

    private const uint HeadMagic = 0x9D74_C714;
    private const uint TailMagic = 0xD7A1_52C8;

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct BufferView
    {
        public readonly nint ManagedArray;
        public readonly uint Offset;
        public readonly int AvailableLength;
    }

    private static readonly PacketHookState HookState = new();
    internal static readonly HookFrameTransport Transport = new();
    private static readonly PlainPacketCapture CaptureTransport = new(Transport, HeadMagic, TailMagic);

    private static delegate* unmanaged<nint, nint, nint, int> _original;

    public static PacketHookInstallation WaitForModuleAndInstall(TimeSpan timeout)
    {
        return HookState.WaitForModuleAndInstall(
            timeout,
            HeadMagic,
            TailMagic,
            (nint)(delegate* unmanaged<nint, nint, nint, int>)&Detour,
            static trampoline => _original = (delegate* unmanaged<nint, nint, nint, int>)trampoline
        );
    }

    public static void Uninstall()
    {
        HookState.Uninstall();
    }

    [UnmanagedCallersOnly]
    private static int Detour(nint parser, nint bufferView, nint xorKey)
    {
        var result = _original(parser, bufferView, xorKey);

        if (result == 1 && bufferView != 0)
        {
            try
            {
                var view = (BufferView*)bufferView;
                _ = CaptureTransport.TryEnqueue(view->ManagedArray, view->Offset, view->AvailableLength);
            }
            catch
            {
                // 不能让导出器的异常影响到游戏
            }
        }

        return result;
    }
}
