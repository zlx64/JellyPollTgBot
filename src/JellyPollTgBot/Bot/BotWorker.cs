using JellyPollTgBot.Telegram;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace JellyPollTgBot.Bot;

/// <summary>
/// Long-polls Telegram (getUpdates) and answers commands, so the bot needs only
/// outgoing access to api.telegram.org and to Jellyfin: no public URL or webhook.
/// </summary>
public sealed class BotWorker : BackgroundService
{
    internal const int LongPollSeconds = 25;

    private readonly ITelegramApi _api;
    private readonly CommandHandler _handler;
    private readonly BotOptions _options;
    private readonly ILogger<BotWorker> _logger;
    private readonly TimeSpan _errorDelay;

    private string? _botUsername;
    private long _botId;
    private bool _started;
    private long _offset;

    public BotWorker(ITelegramApi api, CommandHandler handler, BotOptions options, ILogger<BotWorker> logger)
        : this(api, handler, options, logger, TimeSpan.FromSeconds(15))
    {
    }

    internal BotWorker(ITelegramApi api, CommandHandler handler, BotOptions options, ILogger<BotWorker> logger, TimeSpan errorDelay)
    {
        _api = api;
        _handler = handler;
        _options = options;
        _logger = logger;
        _errorDelay = errorDelay;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = TimeSpan.Zero;
            try
            {
                await RunOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Messages only: Telegram errors are redacted, and the token is part of request URLs.
                _logger.LogWarning("Telegram: {Error}", ex.Message);
                delay = ex is TelegramApiException { ErrorCode: 401 or 404 } ? TimeSpan.FromMinutes(1) : _errorDelay;
                if (ex is TelegramApiException { ErrorCode: 409 })
                {
                    _logger.LogWarning("Another program is reading this bot's updates, or a webhook is set. Give JellyPollTgBot a bot of its own.");
                }
            }

            if (delay > TimeSpan.Zero)
            {
                try
                {
                    await Task.Delay(delay, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    /// <summary>One cycle: connect on first use, fetch updates, answer them.</summary>
    internal async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        var token = _options.TelegramBotToken;
        if (!_started)
        {
            var me = await _api.GetMeAsync(token, cancellationToken).ConfigureAwait(false);
            _botUsername = me.Username;
            _botId = me.Id;
            _started = true;
            _logger.LogInformation("Telegram bot started as @{Username}", me.Username);
            try
            {
                var lang = Texts.ResolveLanguage(_options.Language, null);
                await _api.SetMyCommandsAsync(token, CommandHandler.MenuCommands(lang), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug("Could not set the command menu: {Error}", ex.Message);
            }
        }

        var updates = await _api.GetUpdatesAsync(token, _offset, LongPollSeconds, cancellationToken).ConfigureAwait(false);
        foreach (var update in updates)
        {
            // Advance first: a message that fails is not retried forever.
            _offset = Math.Max(_offset, update.UpdateId + 1);
            var message = update.Message;
            if (message is null)
            {
                continue;
            }

            string? reply;
            try
            {
                reply = await _handler.HandleAsync(message.Chat.Id, message.Text, _botUsername, message.From?.LanguageCode, cancellationToken, IsTalkingToBot(message)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "Failed to handle a command");
                continue;
            }

            if (reply is null)
            {
                continue;
            }

            try
            {
                await _api.SendMessageAsync(token, message.Chat.Id, reply, message.MessageId, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning("Could not reply in chat {ChatId}: {Error}", message.Chat.Id, ex.Message);
            }
        }
    }

    /// <summary>
    /// True when the message is meant for the bot: any private chat, a mention of @bot,
    /// a reply to one of the bot's messages, or the bot being added to a group.
    /// </summary>
    internal bool IsTalkingToBot(TelegramMessage message)
    {
        if (string.Equals(message.Chat.Type, "private", StringComparison.Ordinal))
        {
            return true;
        }

        if (_botId != 0 && (message.ReplyToMessage?.From?.Id == _botId || message.NewChatMembers?.Any(u => u.Id == _botId) == true))
        {
            return true;
        }

        return !string.IsNullOrEmpty(_botUsername)
            && message.Text?.Contains("@" + _botUsername, StringComparison.OrdinalIgnoreCase) == true;
    }
}
