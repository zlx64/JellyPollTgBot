using JellyPollTgBot.Jellyfin;
using JellyPollTgBot.Telegram;

namespace JellyPollTgBot.Tests;

/// <summary>In-memory stand-in for the plugin's integration API.</summary>
public sealed class FakeJellyPoll : IJellyPollClient
{
    public List<PollInfo> Polls { get; } = new();
    public Dictionary<string, PollStandings> Standings { get; } = new();
    public bool ShowLiveStandings { get; set; } = true;
    public bool Down { get; set; }

    /// <summary>Adds a poll whose items are ranked in the given order (one voter).</summary>
    /// <summary>A stable fake library id per title.</summary>
    public static Guid ItemGuid(string name) => new(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(name)));

    public PollInfo Add(string title, string createdAt, bool open, params string[] items)
    {
        var poll = new PollInfo(Guid.NewGuid().ToString(), title, open ? "open" : "closed", createdAt, open ? null : createdAt, items.Length, items.Length > 0 ? 1 : 0);
        Polls.Add(poll);
        var rows = items.Select((name, i) => new StandingRow(i + 1, name, 2000 + i, "Movie", items.Length - 1 - i, i == 0 ? 1 : 0, ItemGuid(name).ToString())).ToList();
        Standings[poll.Id] = new PollStandings(poll, false, rows);
        return poll;
    }

    public Task<PollList> GetPollsAsync(CancellationToken cancellationToken)
    {
        ThrowIfDown();
        return Task.FromResult(new PollList(Polls.OrderByDescending(p => p.CreatedAt).ToList(), ShowLiveStandings));
    }

    public Task<PollStandings?> GetStandingsAsync(string pollId, CancellationToken cancellationToken)
    {
        ThrowIfDown();
        if (!Standings.TryGetValue(pollId, out var s))
        {
            return Task.FromResult<PollStandings?>(null);
        }

        // Mirrors the plugin: open poll + live standings off = hidden.
        return Task.FromResult<PollStandings?>(s.Poll.IsOpen && !ShowLiveStandings
            ? s with { StandingsHidden = true, Standings = Array.Empty<StandingRow>() }
            : s);
    }

    private void ThrowIfDown()
    {
        if (Down)
        {
            throw new JellyfinUnavailableException("down");
        }
    }
}

public sealed class FakeTelegramApi : ITelegramApi
{
    public Queue<IReadOnlyList<TelegramUpdate>> Batches { get; } = new();
    public List<(long ChatId, string Html, long? ReplyTo)> Sent { get; } = new();
    public List<long> Offsets { get; } = new();
    public int GetMeCalls { get; private set; }
    public bool FailSend { get; set; }

    public Task<TelegramUser> GetMeAsync(string token, CancellationToken cancellationToken)
    {
        GetMeCalls++;
        return Task.FromResult(new TelegramUser(1, "JellyPollBot"));
    }

    public Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(string token, long offset, int timeoutSeconds, CancellationToken cancellationToken)
    {
        Offsets.Add(offset);
        return Task.FromResult(Batches.Count > 0 ? Batches.Dequeue() : (IReadOnlyList<TelegramUpdate>)Array.Empty<TelegramUpdate>());
    }

    public Task SendMessageAsync(string token, long chatId, string html, long? replyToMessageId, CancellationToken cancellationToken)
    {
        if (FailSend)
        {
            throw new TelegramApiException(403, "bot was kicked");
        }

        Sent.Add((chatId, html, replyToMessageId));
        return Task.CompletedTask;
    }

    public Task SetMyCommandsAsync(string token, IReadOnlyList<(string Command, string Description)> commands, CancellationToken cancellationToken)
        => Task.CompletedTask;
}
