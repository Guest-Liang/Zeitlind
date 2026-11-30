using System.Runtime.InteropServices;
using Zeitlind.Hook.Common;

namespace Zeitlind.Hook.Genshin;

public static class HookExports
{
    private static readonly HookHost Host = new(
        PacketHook.Transport,
        PacketHook.LocatorVersion,
        PacketHook.WaitForModuleAndInstall,
        PacketHook.Uninstall
    );

    [UnmanagedCallersOnly(EntryPoint = "ZeitlindGiHookMain")]
    public static int Start(nint bootstrapContext)
    {
        return Host.Start(bootstrapContext);
    }
}
