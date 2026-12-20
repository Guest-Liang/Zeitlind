using System.Runtime.InteropServices;

namespace Zeitlind.Runtime.Infrastructure;

internal static partial class NativeMethods
{
    // Windows SDK 的 SoftPub.h 定义了 WINTRUST_ACTION_GENERIC_VERIFY_V2，指定 WinVerifyTrust 按 Authenticode 策略验签。
    internal static readonly Guid WinTrustActionGenericVerifyV2 = new("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
    internal const uint WtdUiNone = 2;
    internal const uint WtdChoiceFile = 1;
    internal const uint WtdStateActionVerify = 1;
    internal const uint WtdStateActionClose = 2;

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct WinTrustFileInfo
    {
        internal uint Size;
        internal char* FilePath;
        internal nint FileHandle;
        private nint _knownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct WinTrustData
    {
        internal uint Size;
        private nint _policyCallbackData;
        private nint _sipClientData;
        internal uint UiChoice;
        private uint _revocationChecks;
        internal uint UnionChoice;
        internal WinTrustFileInfo* File;
        internal uint StateAction;
        internal nint StateData;
        private nint _urlReference;
        private uint _providerFlags;
        private uint _uiContext;
        private nint _signatureSettings;
    }

    // Only the first two fields of the provider-owned CRYPT_PROVIDER_CERT are needed.
    [StructLayout(LayoutKind.Sequential)]
    internal struct CryptProviderCert
    {
        private uint _size;
        internal nint Certificate;
    }

    [LibraryImport("wintrust.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static partial int WinVerifyTrust(nint window, in Guid action, ref WinTrustData data);

    [LibraryImport("wintrust.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static partial nint WTHelperProvDataFromStateData(nint stateData);

    [LibraryImport("wintrust.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static partial nint WTHelperGetProvSignerFromChain(
        nint provider,
        uint signerIndex,
        int counterSigner,
        uint counterSignerIndex
    );

    [LibraryImport("wintrust.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static unsafe partial CryptProviderCert* WTHelperGetProvCertFromChain(nint signer, uint certIndex);
}
