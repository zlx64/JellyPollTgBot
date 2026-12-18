using JellyPollTgBot.Bot;
using JellyPollTgBot.Telegram;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace JellyPollTgBot.Tests;

public class BotWorkerTests
{
    private const long Chat = -100;

    private static TelegramUpdate Update(long id, string text)
        => new(id, new TelegramMessage(id * 10, new TelegramChat(Chat, "group"), text));

    private static BotWorker Worker(FakeTelegramApi api, FakeJellyPoll jellyfin)
    {
        var options = new BotOptions { TelegramBotToken = "123:abc", Language = "en" };
        return new BotWorker(api, new CommandHandler(jellyfin, options), options, NullLogger<BotWorker>.Instance, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task AnswersCommands_InReplyThread_AndAdvancesOffset()
    {
        var jellyfin = new FakeJellyPoll();
        jellyfin.Add("Friday", "2026-12-01T10:00:00Z", true, "A", "B", "C");
        var api = new FakeTelegramApi();
        api.Batches.Enqueue(new[] { Update(5, "/top3"), Update(6, "just chatting"), new TelegramUpdate(7, null) });
        var worker = Worker(api, jellyfin);

        await worker.RunOnceAsync(CancellationToken.None);
        await worker.RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, api.GetMeCalls);
        var sent = Assert.Single(api.Sent);
        Assert.Equal(Chat, sent.ChatId);
        Assert.Equal(50, sent.ReplyTo);
        Assert.Contains("🥇 A", sent.Html);
        Assert.Equal(new long[] { 0, 8 }, api.Offsets);
    }

    [Fact]
    public async Task SendFailure_DoesNotReplayTheUpdate()
    {
        var api = new FakeTelegramApi { FailSend = true };
        api.Batches.Enqueue(new[] { Update(1, "/help") });
        var worker = Worker(api, new FakeJellyPoll());

        await worker.RunOnceAsync(CancellationToken.None);
        await worker.RunOnceAsync(CancellationToken.None);

        Assert.Equal(new long[] { 0, 2 }, api.Offsets);
    }
}
