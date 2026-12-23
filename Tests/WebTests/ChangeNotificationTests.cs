using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using ChessGame.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ChessGame.WebTests;

/// <summary>変更番号の通知 (SSE) と、番号が同じときの 304 を確かめる。</summary>
public sealed class ChangeNotificationTests : IAsyncLifetime
{
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(10);

    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"chess-events-{Guid.NewGuid():N}");
    private readonly MutableTimeProvider _time = new();
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_tempDir);
        _app = ChessGameWebApp.BuildApp(
            args: new[] { "--urls", "http://127.0.0.1:0" },
            contentRootPath: ChessWebApiServerFixture.ResolveWebDirectory(),
            dbPath: Path.Combine(_tempDir, "chess.db"),
            timeProvider: _time,
            seedGames: 0);
        await _app.StartAsync();
        _client = new HttpClient { BaseAddress = new Uri(_app.Urls.First()) };
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
        Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public async Task Events_SendOnlyVersion_OnJoinMoveAndResign()
    {
        CreateGameResponse white = await CreateAsync();
        using EventReader events = await OpenEventsAsync(white.GameId);
        Assert.Equal(white.Version, await events.NextAsync());

        JoinGameResponse black = await JoinAsync(white);
        Assert.Equal(black.Version, await events.NextAsync());
        Assert.True(black.Version > white.Version);

        GameStateDto moved = await MoveAsync(white.GameId, white.SeatToken, new MoveRequest(4, 1, 4, 3));
        Assert.Equal(moved.Version, await events.NextAsync());

        GameStateDto resigned = await PostAsync(white.GameId, "resign", black.SeatToken, null);
        Assert.Equal(resigned.Version, await events.NextAsync());
    }

    [Fact]
    public async Task RejectedMove_DoesNotChangeVersion()
    {
        CreateGameResponse white = await CreateAsync();
        JoinGameResponse black = await JoinAsync(white);
        using HttpResponseMessage rejected = await SendAsync(
            HttpMethod.Post, $"/api/games/{white.GameId}/move", white.SeatToken, new MoveRequest(4, 1, 4, 5));
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        using HttpResponseMessage same = await GetStateAsync(white.GameId, white.SeatToken, black.Version);
        Assert.Equal(HttpStatusCode.NotModified, same.StatusCode);
    }

    [Fact]
    public async Task ClockTimeout_IsNotifiedByTheSweep()
    {
        CreateGameResponse white = await CreateAsync();
        JoinGameResponse black = await JoinAsync(white);
        using EventReader events = await OpenEventsAsync(white.GameId);
        Assert.Equal(black.Version, await events.NextAsync());

        _time.Advance(GameManager.FirstMoveTimeout);
        _app.Services.GetRequiredService<GameManager>().SweepTimeouts();
        Assert.True(await events.NextAsync() > black.Version);
    }

    [Fact]
    public async Task ConditionalGet_Returns304UntilStateChanges()
    {
        CreateGameResponse white = await CreateAsync();
        JoinGameResponse black = await JoinAsync(white);

        using HttpResponseMessage first = await GetStateAsync(white.GameId, white.SeatToken, null);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal($"W/\"{black.Version}\"", first.Headers.ETag?.ToString());
        Assert.True(first.Headers.CacheControl?.NoStore);

        using HttpResponseMessage unchanged = await GetStateAsync(white.GameId, white.SeatToken, black.Version);
        Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
        Assert.Empty(await unchanged.Content.ReadAsByteArrayAsync());

        await MoveAsync(white.GameId, white.SeatToken, new MoveRequest(4, 1, 4, 3));
        using HttpResponseMessage changed = await GetStateAsync(white.GameId, white.SeatToken, black.Version);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        GameStateDto? state = await changed.Content.ReadFromJsonAsync<GameStateDto>();
        Assert.Equal(1, state!.MoveCount);
        Assert.True(state.Version > black.Version);
    }

    [Fact]
    public async Task ConditionalGet_DetectsTimeout()
    {
        CreateGameResponse white = await CreateAsync();
        JoinGameResponse black = await JoinAsync(white);
        _time.Advance(GameManager.FirstMoveTimeout);
        using HttpResponseMessage res = await GetStateAsync(white.GameId, white.SeatToken, black.Version);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.True((await res.Content.ReadFromJsonAsync<GameStateDto>())!.IsGameOver);
    }

    [Fact]
    public async Task ConditionalGet_KeepsWaitingPlayerInLobby()
    {
        HttpResponseMessage created = await _client.PostAsJsonAsync("/api/matchmaking/quick", new QuickMatchRequest("Host"));
        QuickMatchResponse? host = await created.Content.ReadFromJsonAsync<QuickMatchResponse>();

        for (int i = 0; i < 2; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(60));
            using HttpResponseMessage res = await GetStateAsync(host!.GameId, host.SeatToken, host.Version);
            Assert.Equal(HttpStatusCode.NotModified, res.StatusCode);
        }

        LobbyGameDto[]? lobby = await _client.GetFromJsonAsync<LobbyGameDto[]>("/api/lobby");
        Assert.Contains(lobby!, g => g.GameId == host!.GameId);
    }

    [Fact]
    public async Task Events_EndWhenGameIsCanceled_AndUnknownGameIs404()
    {
        CreateGameResponse white = await CreateAsync();
        using EventReader events = await OpenEventsAsync(white.GameId);
        await events.NextAsync();

        using HttpResponseMessage canceled = await SendAsync(
            HttpMethod.Post, $"/api/games/{white.GameId}/cancel", white.SeatToken, null);
        Assert.Equal(HttpStatusCode.OK, canceled.StatusCode);
        Assert.Null(await events.NextAsync());

        using HttpResponseMessage missing = await _client.GetAsync($"/api/games/{white.GameId}/events");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task AppStop_DoesNotWaitForOpenEventStreams()
    {
        CreateGameResponse white = await CreateAsync();
        using EventReader events = await OpenEventsAsync(white.GameId);
        await events.NextAsync();
        await _app.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Feed_KeepsOnlyLatestVersion_AndForgetsDisposedSubscribers()
    {
        var feed = new GameChangeFeed();
        using (GameChangeFeed.Subscription subscription = feed.Subscribe(1))
        {
            feed.Publish(2);
            feed.Publish(3);
            Assert.True(subscription.Reader.TryRead(out long version));
            Assert.Equal(3, version);
            Assert.False(subscription.Reader.TryRead(out _));
        }

        Assert.Equal(0, feed.SubscriberCount);
        feed.Close();
        using GameChangeFeed.Subscription late = feed.Subscribe(4);
        Assert.True(late.Reader.TryRead(out _));
        Assert.True(late.Reader.Completion.IsCompleted);
    }

    private async Task<CreateGameResponse> CreateAsync()
    {
        HttpResponseMessage res = await _client.PostAsJsonAsync("/api/games", new CreateGameRequest("human"));
        return (await res.Content.ReadFromJsonAsync<CreateGameResponse>())!;
    }

    private async Task<JoinGameResponse> JoinAsync(CreateGameResponse game)
    {
        HttpResponseMessage res = await _client.PostAsJsonAsync(
            $"/api/games/{game.GameId}/join", new JoinGameRequest(game.InviteCode));
        return (await res.Content.ReadFromJsonAsync<JoinGameResponse>())!;
    }

    private Task<GameStateDto> MoveAsync(string gameId, string seat, MoveRequest move) =>
        PostAsync(gameId, "move", seat, move);

    private async Task<GameStateDto> PostAsync(string gameId, string action, string seat, object? body)
    {
        using HttpResponseMessage res = await SendAsync(HttpMethod.Post, $"/api/games/{gameId}/{action}", seat, body);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<GameStateDto>())!;
    }

    private Task<HttpResponseMessage> GetStateAsync(string gameId, string seat, long? knownVersion) =>
        SendAsync(HttpMethod.Get, $"/api/games/{gameId}", seat, null, knownVersion);

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, string seat, object? body, long? knownVersion = null)
    {
        using var req = new HttpRequestMessage(method, path);
        req.Headers.Add(ChessGameWebApp.SeatTokenHeader, seat);
        if (body is not null)
        {
            req.Content = JsonContent.Create(body, body.GetType());
        }

        if (knownVersion is not null)
        {
            req.Headers.IfNoneMatch.Add(new EntityTagHeaderValue($"\"{knownVersion}\"", isWeak: true));
        }

        return await _client.SendAsync(req);
    }

    private async Task<EventReader> OpenEventsAsync(string gameId)
    {
        HttpResponseMessage res = await _client.GetAsync(
            $"/api/games/{gameId}/events", HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("text/event-stream", res.Content.Headers.ContentType?.MediaType);
        return new EventReader(res, new StreamReader(await res.Content.ReadAsStreamAsync()));
    }

    private sealed class EventReader(HttpResponseMessage response, StreamReader reader) : IDisposable
    {
        /// <summary>次の番号。接続が終わったら <c>null</c>。番号以外が流れたら失敗する。</summary>
        public async Task<long?> NextAsync()
        {
            while (await reader.ReadLineAsync().WaitAsync(ReadTimeout) is string line)
            {
                if (line.Length == 0 || line.StartsWith(':'))
                {
                    continue;
                }

                Assert.StartsWith("data: ", line);
                return long.Parse(line["data: ".Length..]);
            }

            return null;
        }

        public void Dispose()
        {
            reader.Dispose();
            response.Dispose();
        }
    }
}
