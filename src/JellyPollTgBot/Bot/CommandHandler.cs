using System.Globalization;
using System.Text;
using JellyPollTgBot.Jellyfin;

namespace JellyPollTgBot.Bot;

/// <summary>
/// Turns a chat command into a reply (Telegram HTML). The chat allowlist and poll choice
/// live here; the live-standings rule is enforced by the plugin and only reported here.
/// </summary>
public sealed class CommandHandler
{
    /// <summary>Largest N accepted by /top N.</summary>
    public const int MaxTop = 25;

    /// <summary>Most polls listed by /polls.</summary>
    public const int MaxPollsListed = 15;

    private readonly IJellyPollClient _jellyfin;
    private readonly BotOptions _options;

    public CommandHandler(IJellyPollClient jellyfin, BotOptions options)
    {
        _jellyfin = jellyfin;
        _options = options;
    }

    /// <summary>The commands shown in Telegram's command menu.</summary>
    public static IReadOnlyList<(string Command, string Description)> MenuCommands(string lang) =>
    [
        ("top3", Texts.Get(lang, "cmdTop3")),
        ("top10", Texts.Get(lang, "cmdTop10")),
        ("polls", Texts.Get(lang, "cmdPolls")),
        ("help", Texts.Get(lang, "cmdHelp"))
    ];

    /// <summary>
    /// Returns the reply for a message, or null when the bot should stay silent.
    /// A message that talks to the bot (<paramref name="talkingToBot"/>: a private chat, a mention,
    /// a reply to the bot, or the bot joining a group) but holds no known command gets the command list.
    /// Other plain messages, and unknown commands in a group, are left alone: they may be meant for people or other bots.
    /// </summary>
    public async Task<string?> HandleAsync(long chatId, string? text, string? botUsername, string? senderLanguage, CancellationToken cancellationToken, bool talkingToBot = false)
    {
        var lang = Texts.ResolveLanguage(_options.Language, senderLanguage);
        if (string.IsNullOrWhiteSpace(text) || text.TrimStart()[0] != '/')
        {
            return talkingToBot ? Help(lang, chatId) : null;
        }

        var trimmed = text.Trim();
        var space = trimmed.IndexOfAny([' ', '\n', '\t']);
        var head = space < 0 ? trimmed[1..] : trimmed[1..space];
        var args = space < 0 ? string.Empty : trimmed[(space + 1)..].Trim();

        // In groups commands look like /top3@JellyPollBot; ignore ones meant for another bot.
        var at = head.IndexOf('@', StringComparison.Ordinal);
        if (at >= 0)
        {
            var target = head[(at + 1)..];
            head = head[..at];
            if (!string.IsNullOrEmpty(botUsername) && !target.Equals(botUsername, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            talkingToBot = true;
        }

        var command = head.ToLowerInvariant();
        int? top = command switch
        {
            "top3" => 3,
            "top10" => 10,
            "top" => 0, // the number comes from the arguments
            _ => null
        };

        if (top is null && command is not ("start" or "help" or "polls" or "chatid"))
        {
            // An unknown command meant for this bot gets the command list.
            return talkingToBot ? Help(lang, chatId) : null;
        }

        // /chatid always answers: it is how you find the id to allow.
        if (command == "chatid")
        {
            return Escape(Texts.Get(lang, "chatId", ("chatId", chatId)));
        }

        if (command is "start" or "help")
        {
            return Help(lang, chatId);
        }

        if (!IsAllowed(chatId))
        {
            return Escape(Texts.Get(lang, "chatNotAllowed", ("chatId", chatId)));
        }

        try
        {
            if (command == "polls")
            {
                return await ListPollsAsync(lang, cancellationToken).ConfigureAwait(false);
            }

            var count = top!.Value;
            if (count == 0)
            {
                count = 3;
                var parts = args.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (parts.Length > 0 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var n))
                {
                    count = Math.Clamp(n, 1, MaxTop);
                    args = parts.Length > 1 ? parts[1] : string.Empty;
                }
            }

            return await TopAsync(lang, count, args, cancellationToken).ConfigureAwait(false);
        }
        catch (JellyfinUnavailableException)
        {
            return Escape(Texts.Get(lang, "unavailable"));
        }
    }

    private async Task<string> TopAsync(string lang, int count, string query, CancellationToken cancellationToken)
    {
        var list = await _jellyfin.GetPollsAsync(cancellationToken).ConfigureAwait(false);
        if (list.Polls.Count == 0)
        {
            return Escape(Texts.Get(lang, "noPolls"));
        }

        var poll = string.IsNullOrWhiteSpace(query) ? DefaultPoll(list.Polls) : FindPoll(list.Polls, query);
        if (poll is null)
        {
            return Escape(Texts.Get(lang, "pollNotFound", ("query", query)));
        }

        var result = await _jellyfin.GetStandingsAsync(poll.Id, cancellationToken).ConfigureAwait(false);
        if (result is null)
        {
            return Escape(Texts.Get(lang, "pollNotFound", ("query", poll.Title)));
        }

        if (result.StandingsHidden)
        {
            return Escape(Texts.Get(lang, "hidden", ("title", result.Poll.Title)));
        }

        var rows = result.Standings.Take(count).ToList();
        if (result.Poll.VoterCount == 0 || rows.Count == 0)
        {
            return Escape(Texts.Get(lang, "noVotes", ("title", result.Poll.Title)));
        }

        var sb = new StringBuilder();
        sb.Append("<b>").Append(Escape(Texts.Get(lang, "header", ("count", count), ("title", result.Poll.Title)))).Append("</b>\n");
        sb.Append("<i>").Append(Escape(StatusText(lang, result.Poll))).Append(" · ")
          .Append(Escape(Texts.Get(lang, "voters", ("count", result.Poll.VoterCount)))).Append("</i>\n\n");
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var place = i switch { 0 => "🥇", 1 => "🥈", 2 => "🥉", _ => (i + 1).ToString(CultureInfo.InvariantCulture) + "." };
            sb.Append(place).Append(' ');
            var link = ItemLink(row.ItemId);
            if (link is null)
            {
                sb.Append(Escape(row.Name));
            }
            else
            {
                sb.Append("<a href=\"").Append(EscapeAttribute(link)).Append("\">").Append(Escape(row.Name)).Append("</a>");
            }

            if (row.Year is { } year)
            {
                sb.Append(" (").Append(year.ToString(CultureInfo.InvariantCulture)).Append(')');
            }

            sb.Append(" · ").Append(Escape(Texts.Get(lang, "points", ("points", row.Points)))).Append('\n');
        }

        return sb.ToString().TrimEnd();
    }

    private async Task<string> ListPollsAsync(string lang, CancellationToken cancellationToken)
    {
        var list = await _jellyfin.GetPollsAsync(cancellationToken).ConfigureAwait(false);
        if (list.Polls.Count == 0)
        {
            return Escape(Texts.Get(lang, "noPolls"));
        }

        var defaultId = DefaultPoll(list.Polls)?.Id;
        var sb = new StringBuilder();
        sb.Append("<b>").Append(Escape(Texts.Get(lang, "pollsHeader"))).Append("</b>\n");
        foreach (var poll in list.Polls
            .OrderBy(p => p.IsOpen ? 0 : 1)
            .ThenByDescending(p => p.CreatedAt, StringComparer.Ordinal)
            .Take(MaxPollsListed))
        {
            sb.Append("• ").Append(Escape(poll.Title)).Append(" (")
              .Append(Escape(StatusText(lang, poll))).Append(", ")
              .Append(Escape(Texts.Get(lang, "voters", ("count", poll.VoterCount)))).Append(')');
            if (poll.Id == defaultId)
            {
                sb.Append(" · <i>").Append(Escape(Texts.Get(lang, "defaultMark"))).Append("</i>");
            }

            sb.Append('\n');
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>The item's page in the public Jellyfin web client, or null without JELLYFIN_PUBLIC_URL or an item id.</summary>
    internal string? ItemLink(string? itemId)
    {
        if (_options.JellyfinPublicUrl.Length == 0 || !Guid.TryParse(itemId, out var id))
        {
            return null;
        }

        return _options.JellyfinPublicUrl.TrimEnd('/') + "/web/#/details?id=" + id.ToString("N", CultureInfo.InvariantCulture);
    }

    private static string EscapeAttribute(string text) => Escape(text).Replace("\"", "&quot;", StringComparison.Ordinal);

    private bool IsAllowed(long chatId)
        => _options.AllowedChatIds.Count == 0 || _options.AllowedChatIds.Contains(chatId);

    private string Help(string lang, long chatId)
        => IsAllowed(chatId)
            ? Escape(Texts.Get(lang, "help", ("max", MaxTop)))
            : Escape(Texts.Get(lang, "chatNotAllowed", ("chatId", chatId)));

    private static string StatusText(string lang, PollInfo poll)
        => Texts.Get(lang, poll.IsOpen ? "statusOpen" : "statusClosed");

    /// <summary>POLL_ID when that poll still exists; otherwise the newest open poll, or the most recently closed one.</summary>
    internal PollInfo? DefaultPoll(IReadOnlyList<PollInfo> polls)
    {
        if (_options.PollId.Length > 0)
        {
            var configured = polls.FirstOrDefault(p => string.Equals(p.Id, _options.PollId, StringComparison.OrdinalIgnoreCase));
            if (configured is not null)
            {
                return configured;
            }
        }

        return polls.Where(p => p.IsOpen).OrderByDescending(p => p.CreatedAt, StringComparer.Ordinal).FirstOrDefault()
            ?? polls.OrderByDescending(p => p.ClosedAt ?? p.CreatedAt, StringComparer.Ordinal).FirstOrDefault();
    }

    /// <summary>Case-insensitive title match; open polls first, then the newest.</summary>
    private static PollInfo? FindPoll(IReadOnlyList<PollInfo> polls, string query)
    {
        var q = query.Trim();
        return polls
            .Where(p => p.Title.Contains(q, StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p.IsOpen ? 0 : 1)
            .ThenByDescending(p => p.CreatedAt, StringComparer.Ordinal)
            .FirstOrDefault();
    }

    /// <summary>Escapes the three characters Telegram's HTML parse mode requires.</summary>
    public static string Escape(string text)
        => text.Replace("&", "&amp;", StringComparison.Ordinal)
               .Replace("<", "&lt;", StringComparison.Ordinal)
               .Replace(">", "&gt;", StringComparison.Ordinal);
}
