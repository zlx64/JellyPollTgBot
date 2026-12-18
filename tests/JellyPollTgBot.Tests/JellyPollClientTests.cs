using System.Net;
using System.Text;
using JellyPollTgBot.Jellyfin;
using Xunit;

namespace JellyPollTgBot.Tests;

public class JellyPollClientTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly string _body;

        public StubHandler(HttpStatusCode status, string body = "")
        {
            _status = status;
            _body = body;
        }

        public HttpRequestMessage? Last { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Last = request;
            return Task.FromResult(new HttpResponseMessage(_status) { Content = new StringContent(_body, Encoding.UTF8, "application/json") });
        }
    }

    private static (JellyPollClient Client, StubHandler Handler) Build(HttpStatusCode status, string body = "")
    {
        var handler = new StubHandler(status, body);
        var options = new BotOptions { JellyfinUrl = "http://jellyfin:8096/base/", JellyPollApiKey = "jp_secret" };
        return (new JellyPollClient(new HttpClient(handler), options), handler);
    }

    [Fact]
    public async Task GetPolls_ReadsPascalCaseJson_AndSendsJellyPollKey()
    {
        var (client, handler) = Build(HttpStatusCode.OK, """
            {"Polls":[{"Id":"p1","Title":"Friday","Status":"open","CreatedAt":"2026-12-01T10:00:00Z","ClosedAt":null,"SuggestionCount":3,"VoterCount":2}],"ShowLiveStandings":false}
            """);

        var list = await client.GetPollsAsync(CancellationToken.None);

        var poll = Assert.Single(list.Polls);
        Assert.Equal("Friday", poll.Title);
        Assert.True(poll.IsOpen);
        Assert.Equal(2, poll.VoterCount);
        Assert.False(list.ShowLiveStandings);
        Assert.Equal("http://jellyfin:8096/base/JellyPoll/Integration/Polls", handler.Last!.RequestUri!.ToString());
        Assert.Equal("jp_secret", handler.Last.Headers.GetValues("X-JellyPoll-Key").Single());
        Assert.False(handler.Last.Headers.Contains("Authorization"));
    }

    [Fact]
    public async Task GetStandings_ReadsRows()
    {
        var (client, handler) = Build(HttpStatusCode.OK, """
            {"Poll":{"Id":"p1","Title":"Friday","Status":"closed","CreatedAt":"x","ClosedAt":"y","SuggestionCount":2,"VoterCount":1},
             "StandingsHidden":false,
             "Standings":[{"Position":1,"Name":"Arrival","Year":2016,"ItemType":"Movie","Points":1,"FirstPlaceCount":1}]}
            """);

        var result = (await client.GetStandingsAsync("p1", CancellationToken.None))!;

        Assert.Equal("Arrival", result.Standings[0].Name);
        Assert.Equal(2016, result.Standings[0].Year);
        Assert.EndsWith("/JellyPoll/Integration/Polls/p1/Standings", handler.Last!.RequestUri!.ToString());
    }

    [Fact]
    public async Task NotFound_IsNullForStandings()
        => Assert.Null(await Build(HttpStatusCode.NotFound).Client.GetStandingsAsync("gone", CancellationToken.None));

    [Fact]
    public async Task NotFound_ForPollList_MeansPluginMissing()
    {
        var ex = await Assert.ThrowsAsync<JellyfinUnavailableException>(() => Build(HttpStatusCode.NotFound).Client.GetPollsAsync(CancellationToken.None));
        Assert.Contains("plugin", ex.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Errors_BecomeUnavailable(HttpStatusCode status)
        => await Assert.ThrowsAsync<JellyfinUnavailableException>(() => Build(status).Client.GetPollsAsync(CancellationToken.None));

    [Fact]
    public async Task BadJson_BecomesUnavailable()
        => await Assert.ThrowsAsync<JellyfinUnavailableException>(() => Build(HttpStatusCode.OK, "<html>").Client.GetPollsAsync(CancellationToken.None));
}
