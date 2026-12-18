using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace JellyPollTgBot.Bot;

/// <summary>Reply strings from the embedded Localization/*.json files, with {name} placeholders.</summary>
public static partial class Texts
{
    public static readonly string[] Supported = ["en", "uk"];

    private static readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> Cache = new();

    /// <summary>BOT_LANGUAGE when set and supported, else the sender's Telegram language, else English.</summary>
    public static string ResolveLanguage(string? configured, string? senderLanguage)
    {
        foreach (var candidate in new[] { configured, senderLanguage })
        {
            var normalized = (candidate ?? string.Empty).Replace('_', '-').Split('-')[0].ToLowerInvariant();
            if (Supported.Contains(normalized))
            {
                return normalized;
            }
        }

        return "en";
    }

    public static IReadOnlyCollection<string> Keys(string lang) => Load(lang).Keys.ToList();

    public static string Get(string lang, string key, params (string Name, object Value)[] args)
    {
        var text = Load(lang).TryGetValue(key, out var value) ? value
            : Load("en").TryGetValue(key, out var fallback) ? fallback
            : key;
        if (args.Length == 0)
        {
            return text;
        }

        return Placeholder().Replace(text, m =>
        {
            foreach (var (name, val) in args)
            {
                if (name == m.Groups[1].Value)
                {
                    return Convert.ToString(val, CultureInfo.InvariantCulture) ?? string.Empty;
                }
            }

            return m.Value;
        });
    }

    private static IReadOnlyDictionary<string, string> Load(string lang) => Cache.GetOrAdd(lang, static l =>
    {
        var result = new Dictionary<string, string>();
        using var stream = typeof(Texts).Assembly.GetManifestResourceStream($"JellyPollTgBot.Localization.{l}.json");
        if (stream is null)
        {
            return result;
        }

        using var doc = JsonDocument.Parse(stream);
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.String)
            {
                result[prop.Name] = prop.Value.GetString()!;
            }
        }

        return result;
    });

    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex Placeholder();
}
