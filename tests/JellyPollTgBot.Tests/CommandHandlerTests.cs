using Microsoft.Extensions.Configuration;
using JellyPollTgBot.Bot;
using Xunit;

namespace JellyPollTgBot.Tests;

public class CommandHandlerTests
{
    private const long Chat = -1001234567890;

    private readonly FakeJellyPoll _jellyfin = new();

    private static string[] Items(int n) => Enumerable.Range(1, n).Select(i => "Movie " + i).ToArray();

    private Task<string?> Send(string? text, BotOptions? options = null, long chat = Chat, string? lang = null, string? bot = "JellyPollBot", bool talking = false)
        => new CommandHandler(_jellyfin, options ?? new BotOptions { Language = "en" })
            .HandleAsync(chat, text, bot, lang, CancellationToken.None, talking);

    [Theory]
    [InlineData("hi there")]
    [InlineData("@JellyPollBot what can you do?")]
    [InlineData(null)]
    [InlineData("/whatever")]
    public async Task TalkingToTheBot_WithoutAKnownCommand_ShowsTheCommandList(string? text)
    {
        var reply = (await Send(text, talking: true))!;

        Assert.Contains("/top3", reply);
        Assert.Contains("/top10", reply);
        Assert.Contains("/polls", reply);
    }

    [Fact]
    public async Task UnknownCommand_AddressedToThisBot_ShowsTheCommandList()
    {
        var reply = (await Send("/whatever@JellyPollBot"))!;

        Assert.Contains("/top10", reply);
    }

    [Theory]
    [InlineData("just chatting")]
    [InlineData("/whatever")]
    [InlineData("/whatever@OtherBot")]
    public async Task GroupMessages_NotMeantForTheBot_StaySilent(string text)
    {
        Assert.Null(await Send(text));
    }

    [Fact]
    public async Task TalkingToTheBot_InAChatThatIsNotAllowed_SaysSo()
    {
        var reply = (await Send("hello", new BotOptions { Language = "en", AllowedChatIds = BotOptions.ParseChatIds("42") }, talking: true))!;

        Assert.Contains("ALLOWED_CHAT_IDS", reply);
    }

    [Fact]
    public async Task Top3_ListsFirstThreeWithMedals()
    {
        _jellyfin.Add("Friday", "2026-12-01T10:00:00Z", true, Items(5));

        var reply = (await Send("/top3"))!;

        Assert.Contains("<b>Top 3 of Friday</b>", reply);
        Assert.Contains("🥇 Movie 1 (2000) · 4 pts", reply);
        Assert.Contains("🥈 Movie 2", reply);
        Assert.Contains("🥉 Movie 3", reply);
        Assert.DoesNotContain("Movie 4", reply);
        Assert.Contains("open · voters: 1", reply);
    }

    [Fact]
    public async Task Top3_WithPublicUrl_LinksEachMovieToJellyfin()
    {
        _jellyfin.Add("Friday", "2026-12-01T10:00:00Z", true, Items(5));
        var options = new BotOptions { Language = "en", JellyfinPublicUrl = "https://jelly.example.com/" };

        var reply = (await Send("/top3", options))!;

        var id = FakeJellyPoll.ItemGuid("Movie 1").ToString("N");
        Assert.Contains($"🥇 <a href=\"https://jelly.example.com/web/#/details?id={id}\">Movie 1</a> (2000)", reply);
        Assert.Contains("details?id=" + FakeJellyPoll.ItemGuid("Movie 3").ToString("N"), reply);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Top3_WithoutPublicUrl_PlainTitles(string? publicUrl)
    {
        _jellyfin.Add("Friday", "2026-12-01T10:00:00Z", true, Items(3));
        var values = new Dictionary<string, string?> { ["BOT_LANGUAGE"] = "en" };
        if (publicUrl is not null)
        {
            values["JELLYFIN_PUBLIC_URL"] = publicUrl;
        }

        var options = BotOptions.FromConfiguration(new ConfigurationBuilder().AddInMemoryCollection(values).Build());
        var reply = (await Send("/top3", options))!;

        Assert.DoesNotContain("<a ", reply);
        Assert.Contains("🥇 Movie 1 (2000)", reply);
    }

    [Fact]
    public async Task Top10_NumbersAfterTheMedals()
    {
        _jellyfin.Add("Friday", "2026-12-01T10:00:00Z", true, Items(12));

        var reply = (await Send("/top10"))!;

        Assert.Contains("4. Movie 4", reply);
        Assert.Contains("10. Movie 10", reply);
        Assert.DoesNotContain("Movie 11", reply);
    }

    [Fact]
    public async Task TopN_ParsesNumberAndClamps()
    {
        _jellyfin.Add("Friday", "2026-12-01T10:00:00Z", true, Items(30));

        Assert.Contains("Top 5 of Friday", (await Send("/top 5"))!);
        Assert.Contains($"Top {CommandHandler.MaxTop} of Friday", (await Send("/top 999"))!);
        Assert.Contains("Top 3 of Friday", (await Send("/top"))!);
    }

    [Fact]
    public async Task CommandForThisBot_Answered_OtherBot_Ignored()
    {
        _jellyfin.Add("Friday", "2026-12-01T10:00:00Z", true, Items(3));

        Assert.NotNull(await Send("/top3@JellyPollBot"));
        Assert.NotNull(await Send("/TOP3@jellypollbot"));
        Assert.Null(await Send("/top3@SomeOtherBot"));
    }

    [Theory]
    [InlineData("hello")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("/unknown")]
    public async Task NonCommands_AndUnknownCommands_AreIgnored(string? text)
        => Assert.Null(await Send(text));

    [Fact]
    public async Task Help_ListsCommands()
    {
        var reply = (await Send("/help"))!;
        Assert.Contains("/top3", reply);
        Assert.Contains("/top10", reply);
        Assert.Contains("/polls", reply);
    }

    [Fact]
    public async Task NoPolls_SaysSo()
        => Assert.Equal("There are no polls yet.", await Send("/top3"));

    [Fact]
    public async Task NoVotes_SaysNobodyVoted()
    {
        _jellyfin.Add("Empty", "2026-12-01T10:00:00Z", true);
        Assert.Contains("Nobody has voted in \"Empty\"", (await Send("/top3"))!);
    }

    [Fact]
    public async Task TitlesAreHtmlEscaped()
    {
        _jellyfin.Add("<Tom & Jerry>", "2026-12-01T10:00:00Z", true, "Fast & <Furious>");

        var reply = (await Send("/top3"))!;

        Assert.Contains("&lt;Tom &amp; Jerry&gt;", reply);
        Assert.Contains("Fast &amp; &lt;Furious&gt;", reply);
        Assert.DoesNotContain("<Furious>", reply);
    }

    [Fact]
    public async Task HiddenStandings_AreNotShown()
    {
        _jellyfin.ShowLiveStandings = false;
        _jellyfin.Add("Friday", "2026-12-01T10:00:00Z", true, Items(3));

        var reply = (await Send("/top3"))!;

        Assert.Contains("hidden until the poll closes", reply);
        Assert.DoesNotContain("Movie", reply);
    }

    [Fact]
    public async Task HiddenStandings_ClosedPollStillShown()
    {
        _jellyfin.ShowLiveStandings = false;
        _jellyfin.Add("Friday", "2026-12-01T10:00:00Z", false, Items(3));

        Assert.Contains("🥇 Movie 1", (await Send("/top3"))!);
    }

    [Fact]
    public async Task Default_IsNewestOpenPoll_EvenIfAClosedOneIsNewer()
    {
        _jellyfin.Add("Old open", "2026-11-01T10:00:00Z", true, "A");
        _jellyfin.Add("New open", "2026-12-01T10:00:00Z", true, "B");
        _jellyfin.Add("Newest closed", "2026-12-10T10:00:00Z", false, "C");

        Assert.Contains("Top 3 of New open", (await Send("/top3"))!);
    }

    [Fact]
    public async Task Default_WithoutOpenPolls_IsLatestClosed()
    {
        _jellyfin.Add("Older", "2026-11-01T10:00:00Z", false, "A");
        _jellyfin.Add("Newer", "2026-12-01T10:00:00Z", false, "B");

        Assert.Contains("Top 3 of Newer", (await Send("/top3"))!);
    }

    [Fact]
    public async Task PollId_WinsOverAutomatic_AndFallsBackWhenGone()
    {
        var pinned = _jellyfin.Add("Pinned", "2026-11-01T10:00:00Z", false, "A");
        _jellyfin.Add("Newest open", "2026-12-01T10:00:00Z", true, "B");
        var options = new BotOptions { Language = "en", PollId = pinned.Id.ToUpperInvariant() };

        Assert.Contains("Top 3 of Pinned", (await Send("/top3", options))!);

        _jellyfin.Polls.Remove(pinned);
        Assert.Contains("Top 3 of Newest open", (await Send("/top3", options))!);
    }

    [Fact]
    public async Task PollNameArgument_PicksMatchingPoll()
    {
        _jellyfin.Add("Friday movie night", "2026-11-01T10:00:00Z", false, "A");
        _jellyfin.Add("Kids weekend", "2026-12-01T10:00:00Z", true, "B");

        Assert.Contains("Top 3 of Friday movie night", (await Send("/top3 friday"))!);
        Assert.Contains("Top 5 of Friday movie night", (await Send("/top 5 FRIDAY"))!);
        Assert.Contains("No poll matches \"zzz\"", (await Send("/top3 zzz"))!);
    }

    [Fact]
    public async Task PollNameArgument_MatchesCyrillicCaseInsensitively()
    {
        _jellyfin.Add("Пʼятниця", "2026-12-01T10:00:00Z", true, "A");
        Assert.Contains("Пʼятниця", (await Send("/top3 пʼятниця"))!);
    }

    [Fact]
    public async Task Polls_ListsOpenFirstAndMarksDefault()
    {
        _jellyfin.Add("Closed one", "2026-12-05T10:00:00Z", false, "A");
        _jellyfin.Add("Open one", "2026-12-01T10:00:00Z", true, "B");

        var reply = (await Send("/polls"))!;

        Assert.True(reply.IndexOf("Open one", StringComparison.Ordinal) < reply.IndexOf("Closed one", StringComparison.Ordinal));
        Assert.Contains("Open one (open, voters: 1) · <i>default</i>", reply);
        Assert.EndsWith("Closed one (closed, voters: 1)", reply);
    }

    [Fact]
    public async Task AllowList_BlocksOtherChats_ButChatIdAlwaysAnswers()
    {
        _jellyfin.Add("Friday", "2026-12-01T10:00:00Z", true, Items(3));
        var options = new BotOptions { Language = "en", AllowedChatIds = BotOptions.ParseChatIds("42, -1001234567890") };

        Assert.Contains("🥇", (await Send("/top3", options, Chat))!);
        Assert.Contains("🥇", (await Send("/top3", options, 42))!);

        var blocked = (await Send("/top3", options, 7))!;
        Assert.Contains("can't use the bot", blocked);
        Assert.DoesNotContain("Movie", blocked);
        Assert.Equal("This chat's id is 7.", await Send("/chatid", options, 7));
    }

    [Fact]
    public async Task JellyfinDown_SaysSoInsteadOfFailing()
    {
        _jellyfin.Down = true;
        Assert.Contains("can't reach the Jellyfin server", (await Send("/top3"))!);
        Assert.Contains("can't reach the Jellyfin server", (await Send("/polls"))!);
    }

    [Fact]
    public async Task Language_FollowsSettingThenSender()
    {
        Assert.Equal("Опитувань ще немає.", await Send("/top3", new BotOptions(), lang: "uk"));
        Assert.Equal("There are no polls yet.", await Send("/top3", new BotOptions(), lang: "de"));
        Assert.Equal("There are no polls yet.", await Send("/top3", new BotOptions { Language = "en" }, lang: "uk"));
    }

    [Fact]
    public void BothLanguages_HaveTheSameKeys_AndAreTranslated()
    {
        var en = Texts.Keys("en").OrderBy(k => k).ToList();
        Assert.NotEmpty(en);
        Assert.Equal(en, Texts.Keys("uk").OrderBy(k => k).ToList());
        foreach (var key in en)
        {
            Assert.NotEqual(Texts.Get("en", key), Texts.Get("uk", key));
        }
    }
}
