using System.Security.Cryptography.X509Certificates;
using Microsoft.Win32.SafeHandles;
using Zeitlind.Runtime.Infrastructure;

namespace Zeitlind.Runtime.Games;

internal static class MiHoYoInstallationValidator
{
    public static unsafe void ValidateExecutableSignature(string executablePath, SafeFileHandle executable)
    {
        const string expectedPublisher = "miHoYo Co.,Ltd.";
        // X.509 证书主体中组织名称（O，organizationName）的标准 OID，用于核对签名发布者（RFC 4519 §2.19）。
        const string organizationNameOid = "2.5.4.10";
        fixed (char* path = executablePath)
        {
            var file = new NativeMethods.WinTrustFileInfo
            {
                Size = (uint)sizeof(NativeMethods.WinTrustFileInfo),
                FilePath = path,
                FileHandle = executable.DangerousGetHandle(),
            };
            var trust = new NativeMethods.WinTrustData
            {
                Size = (uint)sizeof(NativeMethods.WinTrustData),
                UiChoice = NativeMethods.WtdUiNone,
                UnionChoice = NativeMethods.WtdChoiceFile,
                File = &file,
                StateAction = NativeMethods.WtdStateActionVerify,
            };
            var policy = NativeMethods.WinTrustActionGenericVerifyV2;
            try
            {
                var status = NativeMethods.WinVerifyTrust(NativeMethods.InvalidHandleValue, in policy, ref trust);
                if (status != 0)
                {
                    throw new InvalidDataException(
                        $"游戏 EXE 数字签名验证失败（0x{status:X8}），请使用米哈游启动器修复游戏文件后重试。"
                    );
                }

                // Read the signer of the signature Windows verified, not a separate certificate from the file.
                var provider = NativeMethods.WTHelperProvDataFromStateData(trust.StateData);
                var signer = provider == 0 ? 0 : NativeMethods.WTHelperGetProvSignerFromChain(provider, 0, 0, 0);
                var leaf = signer == 0 ? null : NativeMethods.WTHelperGetProvCertFromChain(signer, 0);
                if (leaf == null || leaf->Certificate == 0)
                {
                    throw new InvalidDataException("无法读取游戏 EXE 的签名证书，已取消启动。");
                }

                using var certificate = new X509Certificate2(leaf->Certificate);
                var publisher = certificate
                    .SubjectName.EnumerateRelativeDistinguishedNames()
                    .FirstOrDefault(static name =>
                        !name.HasMultipleElements && name.GetSingleElementType().Value == organizationNameOid
                    )
                    ?.GetSingleElementValue();
                if (!string.Equals(publisher, expectedPublisher, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        $"游戏 EXE 的签名发布者与米哈游不符（{publisher ?? "缺少组织名称"}），请检查游戏路径。"
                    );
                }
            }
            finally
            {
                trust.StateAction = NativeMethods.WtdStateActionClose;
                _ = NativeMethods.WinVerifyTrust(NativeMethods.InvalidHandleValue, in policy, ref trust);
            }
        }
    }

    public static void ValidateAppInfo(
        string appInfoPath,
        string expectedPublisher,
        string expectedProduct,
        string missingMessage,
        string mismatchMessage,
        bool required
    )
    {
        if (!File.Exists(appInfoPath))
        {
            if (required)
            {
                throw new FileNotFoundException(missingMessage, appInfoPath);
            }

            return;
        }

        using var reader = new StringReader(BoundedTextFile.ReadAllText(appInfoPath, "app.info"));
        var publisher = reader.ReadLine();
        var product = reader.ReadLine();
        if (
            publisher is null
            || product is null
            || !publisher.Trim().Equals(expectedPublisher, StringComparison.Ordinal)
            || !product.Trim().Equals(expectedProduct, StringComparison.Ordinal)
        )
        {
            throw new InvalidDataException(mismatchMessage);
        }
    }

    public static string ValidateCnOfficialConfig(string directory, string gameName)
    {
        var path = Path.Combine(directory, "config.ini");
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"{gameName}目录缺少 config.ini", path);
        }

        var general = ReadIniSection(path, "General");
        if (
            !general.TryGetValue("channel", out var channel)
            || channel != "1"
            || !general.TryGetValue("sub_channel", out var subChannel)
            || subChannel != "1"
        )
        {
            throw new InvalidDataException("config.ini 的 channel/sub_channel 不是国服正式渠道");
        }

        if (!general.TryGetValue("game_version", out var version) || string.IsNullOrWhiteSpace(version))
        {
            throw new InvalidDataException("config.ini 缺少有效的 game_version");
        }

        return version.Trim();
    }

    private static Dictionary<string, string> ReadIniSection(string path, string expectedSection)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var inSection = false;
        using var reader = new StringReader(BoundedTextFile.ReadAllText(path, "config.ini"));
        while (reader.ReadLine() is { } rawLine)
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] is ';' or '#')
            {
                continue;
            }

            if (line[0] == '[' && line[^1] == ']')
            {
                inSection = line[1..^1].Trim().Equals(expectedSection, StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (!inSection)
            {
                continue;
            }

            var separator = line.IndexOf('=');
            if (separator > 0)
            {
                values[line[..separator].Trim()] = line[(separator + 1)..].Trim();
            }
        }

        return values;
    }
}
