using JellyPollTgBot;
using JellyPollTgBot.Bot;
using JellyPollTgBot.Jellyfin;
using JellyPollTgBot.Telegram;

var builder = Host.CreateApplicationBuilder(args);

var options = BotOptions.FromConfiguration(builder.Configuration);
var problems = options.Validate();
if (problems.Count > 0)
{
    Console.Error.WriteLine("JellyPollTgBot cannot start:");
    foreach (var problem in problems)
    {
        Console.Error.WriteLine("  - " + problem);
    }

    return 1;
}

// Keep HttpClient's own request logging quiet: Telegram request URLs contain the bot token.
builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);

builder.Services.AddSingleton(options);
builder.Services.AddHttpClient(nameof(TelegramApi));
builder.Services.AddSingleton<ITelegramApi, TelegramApi>();
// The client lives as long as the singleton handler, so let the pool refresh connections (DNS changes).
builder.Services.AddHttpClient<IJellyPollClient, JellyPollClient>()
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    .SetHandlerLifetime(Timeout.InfiniteTimeSpan);
builder.Services.AddSingleton<CommandHandler>();
builder.Services.AddHostedService<BotWorker>();

await builder.Build().RunAsync();
return 0;
