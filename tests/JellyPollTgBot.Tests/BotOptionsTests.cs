using Microsoft.Extensions.Configuration;
using Xunit;

namespace JellyPollTgBot.Tests;

public class BotOptionsTests
{
    private static BotOptions From(Dictionary<string, string?> values)
        => BotOptions.FromConfiguration(new ConfigurationBuilder().AddInMemoryCollection(values).Build());

    [Fact]
    public void ReadsAllSettings()
    {
        var options = From(new()
        {
            ["TELEGRAM_BOT_TOKEN"] = " 123:abc ",
            ["JELLYFIN_URL"] = "http://jellyfin:8096",
            ["JELLYPOLL_API_KEY"] = "jp_key",
            ["POLL_ID"] = "p1",
            ["ALLOWED_CHAT_IDS"] = "1, -2",
            ["BOT_LANGUAGE"] = "uk"
        });

        Assert.Equal("123:abc", options.TelegramBotToken);
        Assert.Equal("p1", options.PollId);
        Assert.Equal(new long[] { -2, 1 }, options.AllowedChatIds.Order());
        Assert.Equal("uk", options.Language);
        Assert.Empty(options.Validate());
    }

    [Fact]
    public void Validate_ReportsMissingSettings()
    {
        var problems = From(new() { ["JELLYFIN_URL"] = "jellyfin:8096" }).Validate();

        Assert.Equal(3, problems.Count);
        Assert.Contains(problems, p => p.StartsWith("TELEGRAM_BOT_TOKEN"));
        Assert.Contains(problems, p => p.StartsWith("JELLYFIN_URL"));
        Assert.Contains(problems, p => p.StartsWith("JELLYPOLL_API_KEY"));
    }

    [Theory]
    [InlineData("", new long[0])]
    [InlineData("1,2;3 4\n5", new long[] { 1, 2, 3, 4, 5 })]
    [InlineData("junk, -100500", new long[] { -100500 })]
    public void ParseChatIds(string input, long[] expected)
        => Assert.Equal(expected, BotOptions.ParseChatIds(input).Order());

    [Theory]
    [InlineData("", true)]
    [InlineData("https://jelly.example.com", true)]
    [InlineData("jelly.example.com", false)]
    [InlineData("ftp://jelly.example.com", false)]
    public void PublicUrl_IsOptionalButMustBeHttp(string url, bool valid)
    {
        var options = new BotOptions { TelegramBotToken = "t", JellyfinUrl = "http://jellyfin:8096", JellyPollApiKey = "k", JellyfinPublicUrl = url };

        Assert.Equal(valid, options.Validate().Count == 0);
    }
}
