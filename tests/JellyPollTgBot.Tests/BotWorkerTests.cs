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

    public static TheoryData<string, TelegramMessage> TalkingToBot => new()
    {
        { "private chat", new TelegramMessage(1, new TelegramChat(42, "private"), "hello") },
        { "mention", new TelegramMessage(1, new TelegramChat(Chat, "group"), "hey @jellypollbot") },
        { "reply to the bot", new TelegramMessage(1, new TelegramChat(Chat, "group"), "and now?", ReplyToMessage: new TelegramMessage(0, new TelegramChat(Chat, "group"), "...", new TelegramUser(1, "JellyPollBot"))) },
        { "added to a group", new TelegramMessage(1, new TelegramChat(Chat, "supergroup"), null, NewChatMembers: [new TelegramUser(1, "JellyPollBot")]) },
    };

    [Theory]
    [MemberData(nameof(TalkingToBot))]
    public async Task MessagesMeantForTheBot_GetTheCommandList(string why, TelegramMessage message)
    {
        var api = new FakeTelegramApi();
        api.Batches.Enqueue(new[] { new TelegramUpdate(1, message) });

        await Worker(api, new FakeJellyPoll()).RunOnceAsync(CancellationToken.None);

        var sent = Assert.Single(api.Sent);
        Assert.True(sent.Html.Contains("/top10", StringComparison.Ordinal), why);
    }

    [Fact]
    public async Task GroupChatter_AndRepliesToOtherPeople_AreIgnored()
    {
        var api = new FakeTelegramApi();
        api.Batches.Enqueue(new[]
        {
            Update(1, "just chatting"),
            new TelegramUpdate(2, new TelegramMessage(20, new TelegramChat(Chat, "group"), "lol", ReplyToMessage: new TelegramMessage(0, new TelegramChat(Chat, "group"), "x", new TelegramUser(99, "someone")))),
            new TelegramUpdate(3, new TelegramMessage(30, new TelegramChat(Chat, "group"), null, NewChatMembers: [new TelegramUser(99, "someone")])),
        });

        await Worker(api, new FakeJellyPoll()).RunOnceAsync(CancellationToken.None);

        Assert.Empty(api.Sent);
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
