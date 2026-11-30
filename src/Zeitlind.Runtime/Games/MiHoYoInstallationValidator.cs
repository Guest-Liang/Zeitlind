using Zeitlind.Runtime.Infrastructure;

namespace Zeitlind.Runtime.Games;

internal static class MiHoYoInstallationValidator
{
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
