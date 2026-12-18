using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace JellyPollTgBot.Telegram;

/// <summary>The few Bot API types the bot reads (https://core.telegram.org/bots/api).</summary>
public sealed record TelegramUpdate(
    [property: JsonPropertyName("update_id")] long UpdateId,
    [property: JsonPropertyName("message")] TelegramMessage? Message);

public sealed record TelegramMessage(
    [property: JsonPropertyName("message_id")] long MessageId,
    [property: JsonPropertyName("chat")] TelegramChat Chat,
    [property: JsonPropertyName("text")] string? Text,
    [property: JsonPropertyName("from")] TelegramUser? From = null,
    [property: JsonPropertyName("reply_to_message")] TelegramMessage? ReplyToMessage = null,
    [property: JsonPropertyName("new_chat_members")] IReadOnlyList<TelegramUser>? NewChatMembers = null);

public sealed record TelegramChat(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("type")] string? Type);

public sealed record TelegramUser(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("username")] string? Username,
    [property: JsonPropertyName("language_code")] string? LanguageCode = null);

/// <summary>A Bot API call failed (ok=false or a non-success HTTP status).</summary>
public sealed class TelegramApiException : Exception
{
    public TelegramApiException(int errorCode, string description)
        : base($"Telegram API error {errorCode}: {description}")
    {
        ErrorCode = errorCode;
    }

    /// <summary>Bot API error_code (HTTP-like: 401 bad token, 409 webhook/second poller, 429 flood).</summary>
    public int ErrorCode { get; }
}

/// <summary>Bot API transport, extracted so the bot loop and handler are unit-testable.</summary>
public interface ITelegramApi
{
    Task<TelegramUser> GetMeAsync(string token, CancellationToken cancellationToken);

    Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(string token, long offset, int timeoutSeconds, CancellationToken cancellationToken);

    Task SendMessageAsync(string token, long chatId, string html, long? replyToMessageId, CancellationToken cancellationToken);

    Task SetMyCommandsAsync(string token, IReadOnlyList<(string Command, string Description)> commands, CancellationToken cancellationToken);
}

/// <summary>Plain HttpClient implementation: no third-party Telegram library.</summary>
public sealed class TelegramApi : ITelegramApi
{
    private const string BaseUrl = "https://api.telegram.org/bot";

    private static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly IHttpClientFactory _httpClientFactory;

    public TelegramApi(IHttpClientFactory httpClientFactory)
    {
        _httpClientFactory = httpClientFactory;
    }

    public Task<TelegramUser> GetMeAsync(string token, CancellationToken cancellationToken)
        => CallAsync<TelegramUser>(token, "getMe", new { }, TimeSpan.FromSeconds(15), cancellationToken);

    public async Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(string token, long offset, int timeoutSeconds, CancellationToken cancellationToken)
        => await CallAsync<List<TelegramUpdate>>(
            token,
            "getUpdates",
            new { offset, timeout = timeoutSeconds, allowed_updates = new[] { "message" } },
            TimeSpan.FromSeconds(timeoutSeconds + 15),
            cancellationToken).ConfigureAwait(false);

    public Task SendMessageAsync(string token, long chatId, string html, long? replyToMessageId, CancellationToken cancellationToken)
        => CallAsync<JsonElement>(
            token,
            "sendMessage",
            new
            {
                chat_id = chatId,
                text = html,
                parse_mode = "HTML",
                link_preview_options = new { is_disabled = true },
                reply_parameters = replyToMessageId is { } id ? new { message_id = id, allow_sending_without_reply = true } : null
            },
            TimeSpan.FromSeconds(20),
            cancellationToken);

    public Task SetMyCommandsAsync(string token, IReadOnlyList<(string Command, string Description)> commands, CancellationToken cancellationToken)
        => CallAsync<JsonElement>(
            token,
            "setMyCommands",
            new { commands = commands.Select(c => new { command = c.Command, description = c.Description }).ToArray() },
            TimeSpan.FromSeconds(20),
            cancellationToken);

    private async Task<T> CallAsync<T>(string token, string method, object body, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        var client = _httpClientFactory.CreateClient(nameof(TelegramApi));
        client.Timeout = Timeout.InfiniteTimeSpan; // governed by timeoutCts (long polling)

        // The token is part of the URL: never let the URL reach exceptions or logs.
        HttpResponseMessage response;
        try
        {
            response = await client.PostAsJsonAsync(BaseUrl + token + "/" + method, body, Json, timeoutCts.Token).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new HttpRequestException($"Telegram {method} request failed: {Redact(ex.Message, token)}", null, ex.StatusCode);
        }

        using (response)
        {
            var envelope = await response.Content.ReadFromJsonAsync<Envelope<T>>(Json, timeoutCts.Token).ConfigureAwait(false);
            if (envelope is null || !envelope.Ok || envelope.Result is null)
            {
                throw new TelegramApiException(
                    envelope?.ErrorCode ?? (int)response.StatusCode,
                    Redact(envelope?.Description ?? response.ReasonPhrase ?? "unknown error", token));
            }

            return envelope.Result;
        }
    }

    private static string Redact(string text, string token)
        => string.IsNullOrEmpty(token) ? text : text.Replace(token, "***", StringComparison.Ordinal);

    private sealed record Envelope<T>(
        [property: JsonPropertyName("ok")] bool Ok,
        [property: JsonPropertyName("result")] T? Result,
        [property: JsonPropertyName("error_code")] int? ErrorCode,
        [property: JsonPropertyName("description")] string? Description);
}
