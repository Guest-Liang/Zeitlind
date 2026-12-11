using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using Zeitlind.Core.Games;

namespace Zeitlind.Protocol.Metadata;

public sealed record AchievementCatalog
{
    private const string ZzzResourceName = "Zeitlind.Metadata.ZzzAchievementInfo.json.br";
    private const string HsrResourceName = "Zeitlind.Metadata.HsrAchievementInfo.json.br";
    private const string GenshinResourceName = "Zeitlind.Metadata.GenshinAchievementInfo.json.br";

    public required GameKind Game { get; init; }

    public required IReadOnlySet<uint> Ids { get; init; }

    public required string LatestVersion { get; init; }

    public int Count => Ids.Count;

    public static AchievementCatalog LoadBundled(GameKind game)
    {
        var resourceName = game switch
        {
            GameKind.ZZZ => ZzzResourceName,
            GameKind.HSR => HsrResourceName,
            GameKind.GI => GenshinResourceName,
            _ => throw new ArgumentOutOfRangeException(nameof(game), game, "未知游戏"),
        };
        var assembly = typeof(AchievementCatalog).Assembly;
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"缺少内嵌成就元数据资源：{resourceName}");
        using var decompressed = new BrotliStream(stream, CompressionMode.Decompress);
        using var document = JsonDocument.Parse(decompressed);
        var root = document.RootElement;

        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"{game} AchievementInfo.json 的根节点不是对象");
        }

        var entries = root;
        Version? latestVersion = null;
        var latestVersionText = "unknown";
        if (game == GameKind.GI)
        {
            if (!root.TryGetProperty("items", out entries) || entries.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException("原神元数据目录缺少 items 对象");
            }
            latestVersionText = ReadVersion(root, "version", game).Text;
        }

        HashSet<uint> ids = [with(capacity: entries.GetPropertyCount())];
        foreach (var property in entries.EnumerateObject())
        {
            if (!uint.TryParse(property.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            {
                throw new InvalidDataException($"{game} 元数据含非数字成就 ID：{property.Name}");
            }
            if (property.Value.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException($"{game} 元数据条目 {id} 不是对象");
            }

            if (game == GameKind.HSR)
            {
                ValidateHsrEntry(property, id, ids);
            }
            else if (game == GameKind.GI)
            {
                if (id is < 80_000 or > 89_999 || !ids.Add(id))
                {
                    throw new InvalidDataException($"原神元数据含无效或重复的成就 ID：{id}");
                }
                continue;
            }
            else if (!ids.Add(id))
            {
                throw new InvalidDataException($"ZZZ 元数据含重复成就 ID：{id}");
            }

            var (version, versionText) = ReadVersion(property.Value, "Version", game, id);
            if (latestVersion is null || version > latestVersion)
            {
                latestVersion = version;
                latestVersionText = versionText;
            }
        }

        var minimumCount = game is GameKind.HSR or GameKind.GI ? 1_000 : 100;
        if (ids.Count < minimumCount)
        {
            throw new InvalidDataException($"{game} 内嵌元数据仅有 {ids.Count} 个 ID，疑似不完整");
        }

        return new AchievementCatalog
        {
            Game = game,
            Ids = ids,
            LatestVersion = latestVersionText,
        };
    }

    private static void ValidateHsrEntry(JsonProperty property, uint id, ISet<uint> ids)
    {
        if (id is < 4_000_000 or > 4_999_999 || !ids.Add(id))
        {
            throw new InvalidDataException("HSR 元数据含无效或重复的成就 ID");
        }

        if (
            !property.Value.TryGetProperty("AchievementID", out var idElement)
            || !idElement.TryGetUInt32(out var embeddedId)
            || embeddedId != id
        )
        {
            throw new InvalidDataException($"HSR 元数据条目 {property.Name} 缺少匹配的 AchievementID");
        }
    }

    private static (Version Version, string Text) ReadVersion(
        JsonElement entry,
        string fieldName,
        GameKind game,
        uint? id = null
    )
    {
        if (
            entry.TryGetProperty(fieldName, out var element)
            && element.ValueKind == JsonValueKind.String
            && element.GetString()?.Trim() is { } text
            && Version.TryParse(text, out var version)
        )
        {
            return (version, text);
        }

        var location = id is null ? $"{game} 元数据目录" : $"{game} 元数据条目 {id}";
        throw new InvalidDataException($"{location} 缺少有效的 {fieldName}");
    }
}
