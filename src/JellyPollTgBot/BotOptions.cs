using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace JellyPollTgBot;

/// <summary>
/// Settings, read from environment variables (or appsettings.json / command line with the same keys).
/// </summary>
public sealed class BotOptions
{
    /// <summary>TELEGRAM_BOT_TOKEN: token from @BotFather.</summary>
    public string TelegramBotToken { get; init; } = "";

    /// <summary>JELLYFIN_URL: base URL of the Jellyfin server, e.g. http://jellyfin:8096.</summary>
    public string JellyfinUrl { get; init; } = "";

    /// <summary>
    /// JELLYFIN_PUBLIC_URL: the address people open Jellyfin at, e.g. https://jelly.example.com.
    /// When set, every movie in /top links to its page there; empty = plain titles.
    /// </summary>
    public string JellyfinPublicUrl { get; init; } = "";

    /// <summary>JELLYPOLL_API_KEY: a key generated on the JellyPoll plugin's settings page (API key).</summary>
    public string JellyPollApiKey { get; init; } = "";

    /// <summary>POLL_ID: poll to report on by default; empty = newest open poll, else the latest closed one.</summary>
    public string PollId { get; init; } = "";

    /// <summary>ALLOWED_CHAT_IDS: chats that may use the bot; empty = any chat.</summary>
    public IReadOnlySet<long> AllowedChatIds { get; init; } = new HashSet<long>();

    /// <summary>BOT_LANGUAGE: "en" or "uk"; empty = each sender's Telegram language, else English.</summary>
    public string Language { get; init; } = "";

    public static BotOptions FromConfiguration(IConfiguration config) => new()
    {
        TelegramBotToken = (config["TELEGRAM_BOT_TOKEN"] ?? "").Trim(),
        JellyfinUrl = (config["JELLYFIN_URL"] ?? "").Trim(),
        JellyfinPublicUrl = (config["JELLYFIN_PUBLIC_URL"] ?? "").Trim().TrimEnd('/'),
        JellyPollApiKey = (config["JELLYPOLL_API_KEY"] ?? "").Trim(),
        PollId = (config["POLL_ID"] ?? "").Trim(),
        AllowedChatIds = ParseChatIds(config["ALLOWED_CHAT_IDS"]),
        Language = (config["BOT_LANGUAGE"] ?? "").Trim()
    };

    /// <summary>Names of required settings that are missing or invalid.</summary>
    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();
        if (TelegramBotToken.Length == 0)
        {
            problems.Add("TELEGRAM_BOT_TOKEN is not set");
        }

        if (!Uri.TryCreate(JellyfinUrl, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            problems.Add("JELLYFIN_URL must be an http(s) URL, e.g. http://jellyfin:8096");
        }

        if (JellyfinPublicUrl.Length > 0
            && (!Uri.TryCreate(JellyfinPublicUrl, UriKind.Absolute, out var publicUri) || (publicUri.Scheme != Uri.UriSchemeHttp && publicUri.Scheme != Uri.UriSchemeHttps)))
        {
            problems.Add("JELLYFIN_PUBLIC_URL must be an http(s) URL, e.g. https://jelly.example.com, or empty");
        }

        if (JellyPollApiKey.Length == 0)
        {
            problems.Add("JELLYPOLL_API_KEY is not set (generate one under Dashboard → Plugins → Jelly Polls → API key)");
        }

        return problems;
    }

    /// <summary>Ids separated by commas, semicolons or whitespace; anything else is ignored.</summary>
    public static IReadOnlySet<long> ParseChatIds(string? list)
    {
        var result = new HashSet<long>();
        foreach (var part in (list ?? "").Split([',', ';', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (long.TryParse(part, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var id))
            {
                result.Add(id);
            }
        }

        return result;
    }
}
