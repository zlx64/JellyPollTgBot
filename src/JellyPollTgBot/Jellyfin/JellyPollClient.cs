using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace JellyPollTgBot.Jellyfin;

/// <summary>Poll row from GET /JellyPoll/Integration/Polls.</summary>
public sealed record PollInfo(
    string Id,
    string Title,
    string Status,
    string CreatedAt,
    string? ClosedAt,
    int SuggestionCount,
    int VoterCount)
{
    public bool IsOpen => string.Equals(Status, "open", StringComparison.OrdinalIgnoreCase);
}

public sealed record PollList(IReadOnlyList<PollInfo> Polls, bool ShowLiveStandings);

/// <summary>ItemId is the Jellyfin library item id; older plugin versions don't send it.</summary>
public sealed record StandingRow(int Position, string Name, int? Year, string ItemType, long Points, int FirstPlaceCount, string? ItemId = null);

/// <summary>
/// Standings from GET /JellyPoll/Integration/Polls/{id}/Standings. The plugin enforces
/// ShowLiveStandings: StandingsHidden is true while the poll is open and live standings are off.
/// </summary>
public sealed record PollStandings(PollInfo Poll, bool StandingsHidden, IReadOnlyList<StandingRow> Standings);

/// <summary>The JellyPoll plugin's read-only integration API.</summary>
public interface IJellyPollClient
{
    Task<PollList> GetPollsAsync(CancellationToken cancellationToken);

    /// <summary>Returns null when the poll no longer exists.</summary>
    Task<PollStandings?> GetStandingsAsync(string pollId, CancellationToken cancellationToken);
}

/// <summary>A Jellyfin request failed (unreachable, bad JellyPoll API key, plugin missing or too old).</summary>
public sealed class JellyfinUnavailableException : Exception
{
    public JellyfinUnavailableException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

public sealed class JellyPollClient : IJellyPollClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web); // case-insensitive: Jellyfin answers in PascalCase

    /// <summary>Header that carries the JellyPoll API key (see the plugin's ApiKeyService).</summary>
    public const string ApiKeyHeader = "X-JellyPoll-Key";

    private readonly HttpClient _http;

    public JellyPollClient(HttpClient http, BotOptions options)
    {
        _http = http;
        _http.BaseAddress = new Uri(options.JellyfinUrl.TrimEnd('/') + "/");
        _http.Timeout = TimeSpan.FromSeconds(20);
        _http.DefaultRequestHeaders.TryAddWithoutValidation(ApiKeyHeader, options.JellyPollApiKey);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("JellyPollTgBot/" + typeof(JellyPollClient).Assembly.GetName().Version);
    }

    public async Task<PollList> GetPollsAsync(CancellationToken cancellationToken)
        => await GetAsync<PollList>("JellyPoll/Integration/Polls", cancellationToken).ConfigureAwait(false)
           ?? throw new JellyfinUnavailableException("The poll list was not found. Is the JellyPoll plugin installed and up to date?");

    public Task<PollStandings?> GetStandingsAsync(string pollId, CancellationToken cancellationToken)
        => GetAsync<PollStandings>("JellyPoll/Integration/Polls/" + Uri.EscapeDataString(pollId) + "/Standings", cancellationToken);

    private async Task<T?> GetAsync<T>(string path, CancellationToken cancellationToken)
        where T : class
    {
        HttpResponseMessage response;
        try
        {
            response = await _http.GetAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new JellyfinUnavailableException("Jellyfin did not answer: " + ex.Message, ex);
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                throw new JellyfinUnavailableException("JellyPoll refused the API key (HTTP " + (int)response.StatusCode + "). Was it revoked?");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new JellyfinUnavailableException("Jellyfin answered HTTP " + (int)response.StatusCode + ".");
            }

            try
            {
                return await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken).ConfigureAwait(false);
            }
            catch (JsonException ex)
            {
                throw new JellyfinUnavailableException("Jellyfin sent an unexpected answer: " + ex.Message, ex);
            }
        }
    }
}
