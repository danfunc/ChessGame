using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ChessGame.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ChessGame.WebTests;

public sealed class MutableTimeProvider : TimeProvider
{
    private readonly object _timersLock = new();
    private readonly List<ManualTimer> _timers = new();
    private DateTimeOffset _utcNow;

    public MutableTimeProvider(DateTimeOffset? initialUtcNow = null)
    {
        _utcNow = initialUtcNow ?? new DateTimeOffset(2026, 12, 18, 0, 0, 0, TimeSpan.Zero);
    }

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, callback, state, dueTime);
        lock (_timersLock)
        {
            _timers.Add(timer);
        }

        return timer;
    }

    public int TriggerTimers()
    {
        List<ManualTimer> snapshot;
        lock (_timersLock)
        {
            snapshot = _timers.Where(t => t.IsEnabledLocked).ToList();
        }

        foreach (ManualTimer timer in snapshot)
        {
            timer.Invoke();
        }

        return snapshot.Count;
    }

    private sealed class ManualTimer : ITimer
    {
        private readonly MutableTimeProvider _owner;
        private readonly TimerCallback _callback;
        private readonly object? _state;
        private bool _enabled;
        private bool _disposed;

        public ManualTimer(MutableTimeProvider owner, TimerCallback callback, object? state, TimeSpan dueTime)
        {
            _owner = owner;
            _callback = callback;
            _state = state;
            _enabled = dueTime != Timeout.InfiniteTimeSpan;
        }

        public bool IsEnabledLocked => !_disposed && _enabled;

        public void Invoke() => _callback(_state);

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (_owner._timersLock)
            {
                if (_disposed)
                {
                    return false;
                }

                _enabled = dueTime != Timeout.InfiniteTimeSpan;
                return true;
            }
        }

        public void Dispose()
        {
            lock (_owner._timersLock)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                _enabled = false;
                _owner._timers.Remove(this);
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

public sealed class ChessWebApiServerFixture : IAsyncLifetime
{
    private WebApplication? _app;
    private string _tempDir = null!;

    public HttpClient Client { get; private set; } = null!;
    public string DbPath { get; private set; } = null!;
    public MutableTimeProvider TimeProvider { get; } = new();
    public MoveStatsStore StatsStore => _app!.Services.GetRequiredService<MoveStatsStore>();

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"chess-webtests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        DbPath = Path.Combine(_tempDir, "chess-test.db");

        string webRoot = ResolveWebDirectory();
        _app = ChessGameWebApp.BuildApp(
            args: new[] { "--urls", "http://127.0.0.1:0" },
            contentRootPath: webRoot,
            dbPath: DbPath,
            timeProvider: TimeProvider,
            randomSource: new SeededRandomSource(12345),
            seedGames: 0);

        await _app.StartAsync();

        string address = _app.Urls.First();
        Client = new HttpClient { BaseAddress = new Uri(address) };
    }

    public async Task DisposeAsync()
    {
        Client?.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        if (Directory.Exists(_tempDir))
        {
            try
            {
                Directory.Delete(_tempDir, recursive: true);
            }
            catch
            {
                // Ignore temp cleanup races
            }
        }
    }

    internal static string ResolveWebDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string candidate = Path.Combine(dir.FullName, "Web");
            if (Directory.Exists(Path.Combine(candidate, "wwwroot")))
            {
                return candidate;
            }
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate Web/wwwroot directory from test output path.");
    }
}

public sealed class ChessWebApiTests : IClassFixture<ChessWebApiServerFixture>
{
    private readonly HttpClient _client;

    public ChessWebApiTests(ChessWebApiServerFixture fixture)
    {
        _client = fixture.Client;
    }

    [Fact]
    public async Task HealthzAndIndexPage_ReturnOk()
    {
        HttpResponseMessage healthRes = await _client.GetAsync("/healthz");
        Assert.Equal(HttpStatusCode.OK, healthRes.StatusCode);

        using JsonDocument healthDoc = JsonDocument.Parse(await healthRes.Content.ReadAsStringAsync());
        Assert.Equal("ok", healthDoc.RootElement.GetProperty("status").GetString());

        HttpResponseMessage indexRes = await _client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, indexRes.StatusCode);
        string html = await indexRes.Content.ReadAsStringAsync();
        Assert.Contains("ChessGame", html);
        Assert.Contains("chess-board", html);
        Assert.Contains("opponent-select", html);
    }

    [Fact]
    public async Task CreateGame_ReturnsInitialBoardAndWhiteTurn()
    {
        HttpResponseMessage createRes = await _client.PostAsJsonAsync(
            "/api/games",
            new CreateGameRequest("human"));
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);

        CreateGameResponse? game = await createRes.Content.ReadFromJsonAsync<CreateGameResponse>();
        Assert.NotNull(game);
        Assert.False(string.IsNullOrWhiteSpace(game.GameId));
        Assert.Equal("human", game.Opponent);
        Assert.Equal("WaitingForOpponent", game.Status);
        Assert.Equal("White", game.CurrentTurn);
        Assert.Equal("White", game.YourColor);
        Assert.False(game.BlackJoined);
        Assert.Null(game.Winner);
        Assert.False(game.IsGameOver);
        Assert.False(string.IsNullOrWhiteSpace(game.SeatToken));
        Assert.False(string.IsNullOrWhiteSpace(game.InviteCode));
        Assert.NotEqual(game.SeatToken, game.InviteCode);
        Assert.Equal("Rook", game.Board[0][0]?.Kind);
        Assert.Equal("White", game.Board[0][0]?.Color);
        Assert.Equal("Pawn", game.Board[1][4]?.Kind);
        Assert.Equal("White", game.Board[1][4]?.Color);
        Assert.Equal("Pawn", game.Board[6][4]?.Kind);
        Assert.Equal("Black", game.Board[6][4]?.Color);
        Assert.Equal("King", game.Board[7][4]?.Kind);
        Assert.Equal("Black", game.Board[7][4]?.Color);
        Assert.Null(game.Board[3][4]);

        HttpResponseMessage getRes = await _client.GetAsync($"/api/games/{game.GameId}");
        Assert.Equal(HttpStatusCode.OK, getRes.StatusCode);
        GameStateDto? fetched = await getRes.Content.ReadFromJsonAsync<GameStateDto>();
        Assert.NotNull(fetched);
        Assert.Equal(game.GameId, fetched.GameId);
        Assert.Null(fetched.YourColor);
    }

    [Fact]
    public async Task GetGame_NeverExposesSecrets_AndIdentifiesSeatFromToken()
    {
        CreateGameResponse created = await CreateHumanGameAsync();
        JoinGameResponse joined = await JoinHumanGameAsync(created.GameId, created.InviteCode!);

        HttpResponseMessage anonRes = await _client.GetAsync($"/api/games/{created.GameId}");
        Assert.Equal(HttpStatusCode.OK, anonRes.StatusCode);
        string anonJson = await anonRes.Content.ReadAsStringAsync();
        AssertDoesNotContainSecrets(anonJson, created.SeatToken, joined.SeatToken, created.InviteCode!);
        GameStateDto? anonState = JsonSerializer.Deserialize<GameStateDto>(anonJson, JsonWebDefaults());
        Assert.NotNull(anonState);
        Assert.Null(anonState.YourColor);

        CreateGameResponse otherGame = await CreateHumanGameAsync();
        using var otherReq = new HttpRequestMessage(HttpMethod.Get, $"/api/games/{created.GameId}");
        otherReq.Headers.Add(ChessGameWebApp.SeatTokenHeader, otherGame.SeatToken);
        HttpResponseMessage otherRes = await _client.SendAsync(otherReq);
        Assert.Equal(HttpStatusCode.OK, otherRes.StatusCode);
        GameStateDto? otherState = await otherRes.Content.ReadFromJsonAsync<GameStateDto>();
        Assert.NotNull(otherState);
        Assert.Null(otherState.YourColor);

        using var whiteReq = new HttpRequestMessage(HttpMethod.Get, $"/api/games/{created.GameId}");
        whiteReq.Headers.Add(ChessGameWebApp.SeatTokenHeader, created.SeatToken);
        HttpResponseMessage whiteRes = await _client.SendAsync(whiteReq);
        Assert.Equal(HttpStatusCode.OK, whiteRes.StatusCode);
        string whiteJson = await whiteRes.Content.ReadAsStringAsync();
        AssertDoesNotContainSecrets(whiteJson, created.SeatToken, joined.SeatToken, created.InviteCode!);
        GameStateDto? whiteState = JsonSerializer.Deserialize<GameStateDto>(whiteJson, JsonWebDefaults());
        Assert.Equal("White", whiteState?.YourColor);

        using var blackReq = new HttpRequestMessage(HttpMethod.Get, $"/api/games/{created.GameId}");
        blackReq.Headers.Add(ChessGameWebApp.SeatTokenHeader, joined.SeatToken);
        HttpResponseMessage blackRes = await _client.SendAsync(blackReq);
        Assert.Equal(HttpStatusCode.OK, blackRes.StatusCode);
        string blackJson = await blackRes.Content.ReadAsStringAsync();
        AssertDoesNotContainSecrets(blackJson, created.SeatToken, joined.SeatToken, created.InviteCode!);
        GameStateDto? blackState = JsonSerializer.Deserialize<GameStateDto>(blackJson, JsonWebDefaults());
        Assert.Equal("Black", blackState?.YourColor);
    }

    [Fact]
    public async Task InviteJoin_AndWaitingStateValidation()
    {
        CreateGameResponse created = await CreateHumanGameAsync();

        // Moving before Black joins is rejected
        HttpResponseMessage waitingMoveRes = await PostMoveAsync(created.GameId, created.SeatToken, new MoveRequest(4, 1, 4, 3));
        Assert.Equal(HttpStatusCode.Conflict, waitingMoveRes.StatusCode);
        GameStateDto? stillWaiting = await _client.GetFromJsonAsync<GameStateDto>($"/api/games/{created.GameId}");
        Assert.NotNull(stillWaiting);
        Assert.Equal("WaitingForOpponent", stillWaiting.Status);
        Assert.Equal("Pawn", stillWaiting.Board[1][4]?.Kind);
        Assert.Null(stillWaiting.Board[3][4]);

        // Wrong invite code is rejected
        HttpResponseMessage wrongCodeRes = await _client.PostAsJsonAsync(
            $"/api/games/{created.GameId}/join",
            new JoinGameRequest("wrong-invite-code"));
        Assert.Equal(HttpStatusCode.Forbidden, wrongCodeRes.StatusCode);

        // Empty invite code is rejected
        HttpResponseMessage emptyCodeRes = await _client.PostAsJsonAsync(
            $"/api/games/{created.GameId}/join",
            new JoinGameRequest(""));
        Assert.Equal(HttpStatusCode.Forbidden, emptyCodeRes.StatusCode);

        // Valid invite code seats Black
        HttpResponseMessage joinRes = await _client.PostAsJsonAsync(
            $"/api/games/{created.GameId}/join",
            new JoinGameRequest(created.InviteCode));
        Assert.Equal(HttpStatusCode.OK, joinRes.StatusCode);
        JoinGameResponse? joined = await joinRes.Content.ReadFromJsonAsync<JoinGameResponse>();
        Assert.NotNull(joined);
        Assert.Equal("Black", joined.YourColor);
        Assert.Equal("InProgress", joined.Status);
        Assert.True(joined.BlackJoined);
        Assert.False(string.IsNullOrWhiteSpace(joined.SeatToken));
        Assert.NotEqual(created.SeatToken, joined.SeatToken);

        // Second join attempt is rejected
        HttpResponseMessage secondJoinRes = await _client.PostAsJsonAsync(
            $"/api/games/{created.GameId}/join",
            new JoinGameRequest(created.InviteCode));
        Assert.Equal(HttpStatusCode.Conflict, secondJoinRes.StatusCode);

        // Joining an AI game is rejected
        HttpResponseMessage aiCreateRes = await _client.PostAsJsonAsync("/api/games", new CreateGameRequest("random"));
        CreateGameResponse? aiGame = await aiCreateRes.Content.ReadFromJsonAsync<CreateGameResponse>();
        Assert.NotNull(aiGame);
        HttpResponseMessage aiJoinRes = await _client.PostAsJsonAsync(
            $"/api/games/{aiGame.GameId}/join",
            new JoinGameRequest("anything"));
        Assert.Equal(HttpStatusCode.BadRequest, aiJoinRes.StatusCode);
    }

    [Fact]
    public async Task LegalMove_UpdatesBoardAndAlternatesTurn()
    {
        (CreateGameResponse white, JoinGameResponse black) = await CreateAndJoinHumanGameAsync();

        // White: e2 (4,1) -> e4 (4,3)
        HttpResponseMessage whiteMoveRes = await PostMoveAsync(white.GameId, white.SeatToken, new MoveRequest(4, 1, 4, 3));
        Assert.Equal(HttpStatusCode.OK, whiteMoveRes.StatusCode);

        GameStateDto? afterWhite = await whiteMoveRes.Content.ReadFromJsonAsync<GameStateDto>();
        Assert.NotNull(afterWhite);
        Assert.Null(afterWhite.Board[1][4]);
        Assert.Equal("Pawn", afterWhite.Board[3][4]?.Kind);
        Assert.Equal("White", afterWhite.Board[3][4]?.Color);
        Assert.Equal("Black", afterWhite.CurrentTurn);
        Assert.Null(afterWhite.Winner);
        Assert.False(afterWhite.IsGameOver);

        // Black: e7 (4,6) -> e5 (4,4)
        HttpResponseMessage blackMoveRes = await PostMoveAsync(white.GameId, black.SeatToken, new MoveRequest(4, 6, 4, 4));
        Assert.Equal(HttpStatusCode.OK, blackMoveRes.StatusCode);

        GameStateDto? afterBlack = await blackMoveRes.Content.ReadFromJsonAsync<GameStateDto>();
        Assert.NotNull(afterBlack);
        Assert.Null(afterBlack.Board[6][4]);
        Assert.Equal("Pawn", afterBlack.Board[4][4]?.Kind);
        Assert.Equal("Black", afterBlack.Board[4][4]?.Color);
        Assert.Equal("White", afterBlack.CurrentTurn);
    }

    [Fact]
    public async Task AuthAndTurnValidation_RejectsInvalidRequestsWithoutMutatingBoard()
    {
        (CreateGameResponse white, JoinGameResponse black) = await CreateAndJoinHumanGameAsync();
        CreateGameResponse otherGame = await CreateHumanGameAsync();

        // 1. Missing X-Seat-Token -> 401
        HttpResponseMessage noTokenMove = await _client.PostAsJsonAsync(
            $"/api/games/{white.GameId}/move",
            new MoveRequest(4, 1, 4, 3));
        Assert.Equal(HttpStatusCode.Unauthorized, noTokenMove.StatusCode);

        HttpResponseMessage noTokenResign = await _client.PostAsync(
            $"/api/games/{white.GameId}/resign",
            content: null);
        Assert.Equal(HttpStatusCode.Unauthorized, noTokenResign.StatusCode);

        // 2. Token from another game -> 403
        HttpResponseMessage otherGameMove = await PostMoveAsync(white.GameId, otherGame.SeatToken, new MoveRequest(4, 1, 4, 3));
        Assert.Equal(HttpStatusCode.Forbidden, otherGameMove.StatusCode);

        HttpResponseMessage otherGameResign = await PostResignAsync(white.GameId, otherGame.SeatToken);
        Assert.Equal(HttpStatusCode.Forbidden, otherGameResign.StatusCode);

        // 3. Unknown token -> 403
        HttpResponseMessage unknownTokenMove = await PostMoveAsync(white.GameId, "nonexistent-token", new MoveRequest(4, 1, 4, 3));
        Assert.Equal(HttpStatusCode.Forbidden, unknownTokenMove.StatusCode);

        // 4. Black tries to move on White's turn -> 409
        HttpResponseMessage wrongTurnMove = await PostMoveAsync(white.GameId, black.SeatToken, new MoveRequest(4, 6, 4, 4));
        Assert.Equal(HttpStatusCode.Conflict, wrongTurnMove.StatusCode);

        // Board & turn must still be at initial state
        GameStateDto? beforeMove = await _client.GetFromJsonAsync<GameStateDto>($"/api/games/{white.GameId}");
        Assert.NotNull(beforeMove);
        Assert.Equal("White", beforeMove.CurrentTurn);
        Assert.Equal(0, beforeMove.MoveCount);
        Assert.Equal("Pawn", beforeMove.Board[1][4]?.Kind);
        Assert.Null(beforeMove.Board[3][4]);

        // White plays e2->e4; then White tries to move again on Black's turn -> 409
        HttpResponseMessage legalWhite = await PostMoveAsync(white.GameId, white.SeatToken, new MoveRequest(4, 1, 4, 3));
        Assert.Equal(HttpStatusCode.OK, legalWhite.StatusCode);

        HttpResponseMessage whiteAgain = await PostMoveAsync(white.GameId, white.SeatToken, new MoveRequest(3, 1, 3, 3));
        Assert.Equal(HttpStatusCode.Conflict, whiteAgain.StatusCode);

        GameStateDto? afterCheck = await _client.GetFromJsonAsync<GameStateDto>($"/api/games/{white.GameId}");
        Assert.NotNull(afterCheck);
        Assert.Equal("Black", afterCheck.CurrentTurn);
        Assert.Equal(1, afterCheck.MoveCount);
        Assert.Equal("Pawn", afterCheck.Board[1][3]?.Kind);
        Assert.Null(afterCheck.Board[3][3]);
    }

    [Fact]
    public async Task IllegalMoves_AreRejectedWith400AndLeaveBoardUnchanged()
    {
        (CreateGameResponse white, _) = await CreateAndJoinHumanGameAsync();

        // 1. Empty source square
        HttpResponseMessage emptyRes = await PostMoveAsync(white.GameId, white.SeatToken, new MoveRequest(4, 3, 4, 4));
        Assert.Equal(HttpStatusCode.BadRequest, emptyRes.StatusCode);
        ErrorResponse? emptyErr = await emptyRes.Content.ReadFromJsonAsync<ErrorResponse>();
        Assert.False(string.IsNullOrWhiteSpace(emptyErr?.Error));

        // 2. Opponent piece on White's turn
        HttpResponseMessage opponentRes = await PostMoveAsync(white.GameId, white.SeatToken, new MoveRequest(4, 6, 4, 5));
        Assert.Equal(HttpStatusCode.BadRequest, opponentRes.StatusCode);
        ErrorResponse? opponentErr = await opponentRes.Content.ReadFromJsonAsync<ErrorResponse>();
        Assert.False(string.IsNullOrWhiteSpace(opponentErr?.Error));

        // 3. Illegal pawn jump (3 squares)
        HttpResponseMessage illegalRes = await PostMoveAsync(white.GameId, white.SeatToken, new MoveRequest(4, 1, 4, 4));
        Assert.Equal(HttpStatusCode.BadRequest, illegalRes.StatusCode);
        ErrorResponse? illegalErr = await illegalRes.Content.ReadFromJsonAsync<ErrorResponse>();
        Assert.False(string.IsNullOrWhiteSpace(illegalErr?.Error));

        // 4. Out of range coordinate
        HttpResponseMessage rangeRes = await PostMoveAsync(white.GameId, white.SeatToken, new MoveRequest(-1, 0, 0, 0));
        Assert.Equal(HttpStatusCode.BadRequest, rangeRes.StatusCode);

        // Board & turn must remain unchanged
        GameStateDto? current = await _client.GetFromJsonAsync<GameStateDto>($"/api/games/{white.GameId}");
        Assert.NotNull(current);
        Assert.Equal("White", current.CurrentTurn);
        Assert.Equal("Pawn", current.Board[1][4]?.Kind);
        Assert.Null(current.Board[4][4]);
    }

    [Fact]
    public async Task Resign_DeterminesWinner_AllowsOutOfTurn_IgnoresBodyColor_AndBlocksFurtherActions()
    {
        (CreateGameResponse white, JoinGameResponse black) = await CreateAndJoinHumanGameAsync();

        // White moves first, then Black resigns -> White wins
        HttpResponseMessage moveRes = await PostMoveAsync(white.GameId, white.SeatToken, new MoveRequest(4, 1, 4, 3));
        Assert.Equal(HttpStatusCode.OK, moveRes.StatusCode);

        HttpResponseMessage resignRes = await PostResignAsync(white.GameId, black.SeatToken);
        Assert.Equal(HttpStatusCode.OK, resignRes.StatusCode);

        GameStateDto? resignedState = await resignRes.Content.ReadFromJsonAsync<GameStateDto>();
        Assert.NotNull(resignedState);
        Assert.True(resignedState.IsGameOver);
        Assert.Equal("Black", resignedState.ResignedBy);
        Assert.Equal("White", resignedState.Winner);

        // Further move after game over is rejected
        HttpResponseMessage afterEndMove = await PostMoveAsync(white.GameId, black.SeatToken, new MoveRequest(4, 6, 4, 5));
        Assert.Equal(HttpStatusCode.BadRequest, afterEndMove.StatusCode);

        // Further resign after game over is rejected
        HttpResponseMessage afterEndResign = await PostResignAsync(white.GameId, white.SeatToken);
        Assert.Equal(HttpStatusCode.BadRequest, afterEndResign.StatusCode);

        // Out-of-turn resign: on White's turn, Black sends a spoofed body claiming White resigns;
        // server must ignore the body and resign Black (token owner).
        (CreateGameResponse white2, JoinGameResponse black2) = await CreateAndJoinHumanGameAsync();
        using var spoofedResignReq = new HttpRequestMessage(HttpMethod.Post, $"/api/games/{white2.GameId}/resign");
        spoofedResignReq.Headers.Add(ChessGameWebApp.SeatTokenHeader, black2.SeatToken);
        spoofedResignReq.Content = JsonContent.Create(new { color = "White" });
        HttpResponseMessage spoofedRes = await _client.SendAsync(spoofedResignReq);
        Assert.Equal(HttpStatusCode.OK, spoofedRes.StatusCode);

        GameStateDto? spoofedState = await spoofedRes.Content.ReadFromJsonAsync<GameStateDto>();
        Assert.NotNull(spoofedState);
        Assert.True(spoofedState.IsGameOver);
        Assert.Equal("Black", spoofedState.ResignedBy);
        Assert.Equal("White", spoofedState.Winner);
    }

    [Fact]
    public async Task UnknownGameId_Returns404()
    {
        HttpResponseMessage getRes = await _client.GetAsync("/api/games/does-not-exist");
        Assert.Equal(HttpStatusCode.NotFound, getRes.StatusCode);

        HttpResponseMessage joinRes = await _client.PostAsJsonAsync(
            "/api/games/does-not-exist/join",
            new JoinGameRequest("abc"));
        Assert.Equal(HttpStatusCode.NotFound, joinRes.StatusCode);

        HttpResponseMessage moveRes = await PostMoveAsync("does-not-exist", "some-token", new MoveRequest(4, 1, 4, 3));
        Assert.Equal(HttpStatusCode.NotFound, moveRes.StatusCode);

        HttpResponseMessage resignRes = await PostResignAsync("does-not-exist", "some-token");
        Assert.Equal(HttpStatusCode.NotFound, resignRes.StatusCode);
    }

    [Fact]
    public async Task GetLegalMoves_ReturnsSideToMoveMoves_EmptyAfterGameOver_AndNotFoundForMissingGame()
    {
        HttpResponseMessage missingRes = await _client.GetAsync("/api/games/nonexistent-game-id/legal-moves");
        Assert.Equal(HttpStatusCode.NotFound, missingRes.StatusCode);

        (CreateGameResponse white, JoinGameResponse black) = await CreateAndJoinHumanGameAsync();

        // White's initial legal moves: 16 pawn moves + 4 knight moves = 20, no token required.
        HttpResponseMessage whiteMovesRes = await _client.GetAsync($"/api/games/{white.GameId}/legal-moves");
        Assert.Equal(HttpStatusCode.OK, whiteMovesRes.StatusCode);
        List<MoveRecord>? whiteMoves = await whiteMovesRes.Content.ReadFromJsonAsync<List<MoveRecord>>();
        Assert.NotNull(whiteMoves);
        Assert.Equal(20, whiteMoves.Count);
        Assert.Contains(new MoveRecord(4, 1, 4, 3), whiteMoves); // e2 -> e4
        Assert.Contains(new MoveRecord(6, 0, 5, 2), whiteMoves); // g1 -> f3
        Assert.DoesNotContain(new MoveRecord(4, 6, 4, 4), whiteMoves); // Black's e7 -> e5 is not White's move

        // Play White e2 -> e4; now it's Black's turn.
        HttpResponseMessage moveRes = await PostMoveAsync(white.GameId, white.SeatToken, new MoveRequest(4, 1, 4, 3));
        Assert.Equal(HttpStatusCode.OK, moveRes.StatusCode);

        HttpResponseMessage blackMovesRes = await _client.GetAsync($"/api/games/{white.GameId}/legal-moves");
        Assert.Equal(HttpStatusCode.OK, blackMovesRes.StatusCode);
        List<MoveRecord>? blackMoves = await blackMovesRes.Content.ReadFromJsonAsync<List<MoveRecord>>();
        Assert.NotNull(blackMoves);
        Assert.Equal(20, blackMoves.Count);
        Assert.Contains(new MoveRecord(4, 6, 4, 4), blackMoves); // e7 -> e5
        Assert.DoesNotContain(new MoveRecord(4, 1, 4, 3), blackMoves); // White's e2 -> e4 is not Black's move

        // After resign (game over), legal-moves returns an empty list.
        HttpResponseMessage resignRes = await PostResignAsync(white.GameId, black.SeatToken);
        Assert.Equal(HttpStatusCode.OK, resignRes.StatusCode);

        HttpResponseMessage afterGameOverRes = await _client.GetAsync($"/api/games/{white.GameId}/legal-moves");
        Assert.Equal(HttpStatusCode.OK, afterGameOverRes.StatusCode);
        List<MoveRecord>? afterGameOverMoves = await afterGameOverRes.Content.ReadFromJsonAsync<List<MoveRecord>>();
        Assert.NotNull(afterGameOverMoves);
        Assert.Empty(afterGameOverMoves);
    }

    private async Task<CreateGameResponse> CreateHumanGameAsync()
    {
        HttpResponseMessage res = await _client.PostAsJsonAsync("/api/games", new CreateGameRequest("human"));
        res.EnsureSuccessStatusCode();
        CreateGameResponse? dto = await res.Content.ReadFromJsonAsync<CreateGameResponse>();
        Assert.NotNull(dto);
        return dto;
    }

    private async Task<JoinGameResponse> JoinHumanGameAsync(string gameId, string inviteCode)
    {
        HttpResponseMessage res = await _client.PostAsJsonAsync(
            $"/api/games/{gameId}/join",
            new JoinGameRequest(inviteCode));
        res.EnsureSuccessStatusCode();
        JoinGameResponse? dto = await res.Content.ReadFromJsonAsync<JoinGameResponse>();
        Assert.NotNull(dto);
        return dto;
    }

    private async Task<(CreateGameResponse White, JoinGameResponse Black)> CreateAndJoinHumanGameAsync()
    {
        CreateGameResponse white = await CreateHumanGameAsync();
        JoinGameResponse black = await JoinHumanGameAsync(white.GameId, white.InviteCode!);
        return (white, black);
    }

    private Task<HttpResponseMessage> PostMoveAsync(string gameId, string seatToken, MoveRequest move)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, $"/api/games/{gameId}/move");
        req.Headers.Add(ChessGameWebApp.SeatTokenHeader, seatToken);
        req.Content = JsonContent.Create(move);
        return _client.SendAsync(req);
    }

    private Task<HttpResponseMessage> PostResignAsync(string gameId, string seatToken)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, $"/api/games/{gameId}/resign");
        req.Headers.Add(ChessGameWebApp.SeatTokenHeader, seatToken);
        return _client.SendAsync(req);
    }

    private static void AssertDoesNotContainSecrets(string json, string whiteToken, string blackToken, string inviteCode)
    {
        Assert.DoesNotContain("seatToken", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("inviteCode", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(whiteToken, json, StringComparison.Ordinal);
        Assert.DoesNotContain(blackToken, json, StringComparison.Ordinal);
        Assert.DoesNotContain(inviteCode, json, StringComparison.Ordinal);
    }

    private static JsonSerializerOptions JsonWebDefaults() => new(JsonSerializerDefaults.Web);
}

public sealed class ChessAiAndDbTests
{
    [Fact]
    public async Task RandomAi_PlaysLegalBlackMoveAndReturnsTurnToWhite()
    {
        using var env = await IsolatedAppScope.StartAsync(randomSeed: 42);

        HttpResponseMessage createRes = await env.Client.PostAsJsonAsync(
            "/api/games",
            new CreateGameRequest("random"));
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
        CreateGameResponse? created = await createRes.Content.ReadFromJsonAsync<CreateGameResponse>();
        Assert.NotNull(created);
        Assert.Equal("random", created.Opponent);
        Assert.Equal("InProgress", created.Status);
        Assert.True(created.BlackJoined);
        Assert.Null(created.InviteCode);

        // Build expected board after White plays e2->e4 to verify AI chose a legal Black move.
        var referenceBoard = new Board(ChessRulesHelper.CreatePiece);
        referenceBoard.Initialize();
        referenceBoard.CommitMove(new Square(4, 1), new Square(4, 3));
        List<MoveRecord> legalBlackMoves = ChessRulesHelper.EnumerateLegalMoves(referenceBoard, PlayerColor.Black);

        using var moveReq = new HttpRequestMessage(HttpMethod.Post, $"/api/games/{created.GameId}/move");
        moveReq.Headers.Add(ChessGameWebApp.SeatTokenHeader, created.SeatToken);
        moveReq.Content = JsonContent.Create(new MoveRequest(4, 1, 4, 3));
        HttpResponseMessage moveRes = await env.Client.SendAsync(moveReq);
        Assert.Equal(HttpStatusCode.OK, moveRes.StatusCode);

        GameStateDto? afterMove = await moveRes.Content.ReadFromJsonAsync<GameStateDto>();
        Assert.NotNull(afterMove);
        Assert.Equal("White", afterMove.CurrentTurn);
        Assert.Equal(2, afterMove.MoveCount);
        Assert.NotNull(afterMove.LastMove);
        Assert.Contains(afterMove.LastMove, legalBlackMoves);
        Assert.Equal("Black", afterMove.Board[afterMove.LastMove.ToY][afterMove.LastMove.ToX]?.Color);
        Assert.Null(afterMove.Board[afterMove.LastMove.FromY][afterMove.LastMove.FromX]);
    }

    [Fact]
    public async Task DbStats_UpdatedOnceOnGameOver_AndNotRecordedWhenExpired()
    {
        using var env = await IsolatedAppScope.StartAsync(randomSeed: 7);
        MoveStatsStore statsStore = env.App.Services.GetRequiredService<MoveStatsStore>();

        // 1. Play a full game ending in White capturing Black's King
        CreateGameResponse white = await CreateGameAsync(env.Client, "human");
        JoinGameResponse black = await JoinGameAsync(env.Client, white.GameId, white.InviteCode!);

        var initialBoard = new Board(ChessRulesHelper.CreatePiece);
        initialBoard.Initialize();
        string whiteStartPosKey = ChessRulesHelper.BuildPositionKey(initialBoard, PlayerColor.White);

        initialBoard.CommitMove(new Square(4, 1), new Square(4, 3));
        string blackReplyPosKey = ChessRulesHelper.BuildPositionKey(initialBoard, PlayerColor.Black);

        // 1. W e2->e4, 2. B e7->e5, 3. W Qd1->h5, 4. B a7->a6, 5. W Qh5->f7, 6. B b7->b6, 7. W Qf7->e8 (captures King)
        Assert.Equal(HttpStatusCode.OK, (await MoveAsync(env.Client, white.GameId, white.SeatToken, 4, 1, 4, 3)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await MoveAsync(env.Client, white.GameId, black.SeatToken, 4, 6, 4, 4)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await MoveAsync(env.Client, white.GameId, white.SeatToken, 3, 0, 7, 4)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await MoveAsync(env.Client, white.GameId, black.SeatToken, 0, 6, 0, 5)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await MoveAsync(env.Client, white.GameId, white.SeatToken, 7, 4, 5, 6)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await MoveAsync(env.Client, white.GameId, black.SeatToken, 1, 6, 1, 5)).StatusCode);

        HttpResponseMessage mateRes = await MoveAsync(env.Client, white.GameId, white.SeatToken, 5, 6, 4, 7);
        Assert.Equal(HttpStatusCode.OK, mateRes.StatusCode);
        GameStateDto? endState = await mateRes.Content.ReadFromJsonAsync<GameStateDto>();
        Assert.NotNull(endState);
        Assert.True(endState.IsGameOver);
        Assert.Equal("White", endState.Winner);

        MoveStatEntry? whiteOpeningStat = statsStore.GetMoveStat(whiteStartPosKey, "e2e4");
        Assert.NotNull(whiteOpeningStat);
        Assert.Equal(1, whiteOpeningStat.Wins);
        Assert.Equal(0, whiteOpeningStat.Draws);
        Assert.Equal(0, whiteOpeningStat.Losses);
        Assert.Equal(1, whiteOpeningStat.Count);

        MoveStatEntry? blackReplyStat = statsStore.GetMoveStat(blackReplyPosKey, "e7e5");
        Assert.NotNull(blackReplyStat);
        Assert.Equal(0, blackReplyStat.Wins);
        Assert.Equal(0, blackReplyStat.Draws);
        Assert.Equal(1, blackReplyStat.Losses);
        Assert.Equal(1, blackReplyStat.Count);

        // Purging after GameOver TTL must NOT double-record stats
        env.TimeProvider.Advance(TimeSpan.FromHours(2));
        GameManager manager = env.App.Services.GetRequiredService<GameManager>();
        Assert.Equal(1, manager.PurgeExpiredGames());

        MoveStatEntry? afterPurge = statsStore.GetMoveStat(whiteStartPosKey, "e2e4");
        Assert.NotNull(afterPurge);
        Assert.Equal(1, afterPurge.Count);

        // 2. Unfinished game that expires via TTL must NOT be recorded in DB
        CreateGameResponse expiredGame = await CreateGameAsync(env.Client, "human");
        await JoinGameAsync(env.Client, expiredGame.GameId, expiredGame.InviteCode!);
        Assert.Equal(HttpStatusCode.OK, (await MoveAsync(env.Client, expiredGame.GameId, expiredGame.SeatToken, 3, 1, 3, 3)).StatusCode);

        env.TimeProvider.Advance(TimeSpan.FromHours(25));
        Assert.Equal(1, manager.PurgeExpiredGames());
        Assert.Null(statsStore.GetMoveStat(whiteStartPosKey, "d2d4"));

        // 3. Resignation also records the game's move history once
        CreateGameResponse resignGame = await CreateGameAsync(env.Client, "human");
        JoinGameResponse resignBlack = await JoinGameAsync(env.Client, resignGame.GameId, resignGame.InviteCode!);
        Assert.Equal(HttpStatusCode.OK, (await MoveAsync(env.Client, resignGame.GameId, resignGame.SeatToken, 3, 1, 3, 3)).StatusCode);
        using var resignReq = new HttpRequestMessage(HttpMethod.Post, $"/api/games/{resignGame.GameId}/resign");
        resignReq.Headers.Add(ChessGameWebApp.SeatTokenHeader, resignBlack.SeatToken);
        Assert.Equal(HttpStatusCode.OK, (await env.Client.SendAsync(resignReq)).StatusCode);

        MoveStatEntry? d2d4Stat = statsStore.GetMoveStat(whiteStartPosKey, "d2d4");
        Assert.NotNull(d2d4Stat);
        Assert.Equal(1, d2d4Stat.Wins);
        Assert.Equal(0, d2d4Stat.Losses);
        Assert.Equal(1, d2d4Stat.Count);
    }

    [Fact]
    public async Task DbAi_SelectsHighestWinRateMove()
    {
        using var env = await IsolatedAppScope.StartAsync(randomSeed: 99);
        MoveStatsStore statsStore = env.App.Services.GetRequiredService<MoveStatsStore>();

        // Position right after White plays e2->e4
        var boardAfterE4 = new Board(ChessRulesHelper.CreatePiece);
        boardAfterE4.Initialize();
        boardAfterE4.CommitMove(new Square(4, 1), new Square(4, 3));
        string blackPosKey = ChessRulesHelper.BuildPositionKey(boardAfterE4, PlayerColor.Black);

        // Give c7c5 a 10/10 win rate for Black (score = 11/12 = 0.9167) and e7e5 a 0/10 win rate (score = 1/12)
        for (int i = 0; i < 10; i++)
        {
            statsStore.RecordGame(
                new[] { new RecordedGameMove(blackPosKey, "c7c5", PlayerColor.Black) },
                PlayerColor.Black);
            statsStore.RecordGame(
                new[] { new RecordedGameMove(blackPosKey, "e7e5", PlayerColor.Black) },
                PlayerColor.White);
        }

        CreateGameResponse dbGame = await CreateGameAsync(env.Client, "db");
        HttpResponseMessage moveRes = await MoveAsync(env.Client, dbGame.GameId, dbGame.SeatToken, 4, 1, 4, 3);
        Assert.Equal(HttpStatusCode.OK, moveRes.StatusCode);

        GameStateDto? state = await moveRes.Content.ReadFromJsonAsync<GameStateDto>();
        Assert.NotNull(state);
        Assert.Equal("White", state.CurrentTurn);
        Assert.Equal(2, state.MoveCount);
        Assert.Equal(new MoveRecord(2, 6, 2, 4), state.LastMove); // c7 (2,6) -> c5 (2,4)
        Assert.Null(state.Board[6][2]);
        Assert.Equal("Pawn", state.Board[4][2]?.Kind);
        Assert.Equal("Black", state.Board[4][2]?.Color);
    }

    [Fact]
    public async Task DbWriteFailure_DoesNotBreakGameApi()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"chess-bad-db-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string blockerFile = Path.Combine(tempDir, "not-a-dir");
        await File.WriteAllTextAsync(blockerFile, "occupied");
        string impossibleDbPath = Path.Combine(blockerFile, "chess.db");

        try
        {
            using var env = await IsolatedAppScope.StartAsync(randomSeed: 5, explicitDbPath: impossibleDbPath);
            CreateGameResponse dbGame = await CreateGameAsync(env.Client, "db");

            HttpResponseMessage moveRes = await MoveAsync(env.Client, dbGame.GameId, dbGame.SeatToken, 4, 1, 4, 3);
            Assert.Equal(HttpStatusCode.OK, moveRes.StatusCode);

            using var resignReq = new HttpRequestMessage(HttpMethod.Post, $"/api/games/{dbGame.GameId}/resign");
            resignReq.Headers.Add(ChessGameWebApp.SeatTokenHeader, dbGame.SeatToken);
            HttpResponseMessage resignRes = await env.Client.SendAsync(resignReq);
            Assert.Equal(HttpStatusCode.OK, resignRes.StatusCode);
            GameStateDto? ended = await resignRes.Content.ReadFromJsonAsync<GameStateDto>();
            Assert.NotNull(ended);
            Assert.True(ended.IsGameOver);
            Assert.Equal("Black", ended.Winner);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static async Task<CreateGameResponse> CreateGameAsync(HttpClient client, string opponent)
    {
        HttpResponseMessage res = await client.PostAsJsonAsync("/api/games", new CreateGameRequest(opponent));
        res.EnsureSuccessStatusCode();
        CreateGameResponse? dto = await res.Content.ReadFromJsonAsync<CreateGameResponse>();
        Assert.NotNull(dto);
        return dto;
    }

    private static async Task<JoinGameResponse> JoinGameAsync(HttpClient client, string gameId, string inviteCode)
    {
        HttpResponseMessage res = await client.PostAsJsonAsync($"/api/games/{gameId}/join", new JoinGameRequest(inviteCode));
        res.EnsureSuccessStatusCode();
        JoinGameResponse? dto = await res.Content.ReadFromJsonAsync<JoinGameResponse>();
        Assert.NotNull(dto);
        return dto;
    }

    private static Task<HttpResponseMessage> MoveAsync(
        HttpClient client,
        string gameId,
        string seatToken,
        int fromX,
        int fromY,
        int toX,
        int toY)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, $"/api/games/{gameId}/move");
        req.Headers.Add(ChessGameWebApp.SeatTokenHeader, seatToken);
        req.Content = JsonContent.Create(new MoveRequest(fromX, fromY, toX, toY));
        return client.SendAsync(req);
    }

    private sealed class IsolatedAppScope : IDisposable
    {
        private readonly string _tempDir;
        public WebApplication App { get; }
        public HttpClient Client { get; }
        public MutableTimeProvider TimeProvider { get; }

        private IsolatedAppScope(WebApplication app, HttpClient client, MutableTimeProvider timeProvider, string tempDir)
        {
            App = app;
            Client = client;
            TimeProvider = timeProvider;
            _tempDir = tempDir;
        }

        public static async Task<IsolatedAppScope> StartAsync(int randomSeed, string? explicitDbPath = null)
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"chess-isolated-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            string dbPath = explicitDbPath ?? Path.Combine(tempDir, "chess.db");
            var timeProvider = new MutableTimeProvider();

            WebApplication app = ChessGameWebApp.BuildApp(
                args: new[] { "--urls", "http://127.0.0.1:0" },
                contentRootPath: ChessWebApiServerFixture.ResolveWebDirectory(),
                dbPath: dbPath,
                timeProvider: timeProvider,
                randomSource: new SeededRandomSource(randomSeed),
                seedGames: 0);

            await app.StartAsync();
            var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            return new IsolatedAppScope(app, client, timeProvider, tempDir);
        }

        public void Dispose()
        {
            Client.Dispose();
            App.StopAsync().GetAwaiter().GetResult();
            App.DisposeAsync().AsTask().GetAwaiter().GetResult();
            if (Directory.Exists(_tempDir))
            {
                try
                {
                    Directory.Delete(_tempDir, recursive: true);
                }
                catch
                {
                    // Ignore
                }
            }
        }
    }
}

public sealed class GameManagerEvictionTests
{
    [Fact]
    public void CreateGame_EvictsLeastRecentlyUsedGame_WhenMaxGamesExceeded()
    {
        string tempDb = Path.Combine(Path.GetTempPath(), $"chess-evict-{Guid.NewGuid():N}.db");
        try
        {
            var manager = new GameManager(
                maxGames: 2,
                timeProvider: TimeProvider.System,
                statsStore: new MoveStatsStore(tempDb),
                randomSource: new SeededRandomSource(1));

            CreateGameResponse game1 = manager.CreateGame(OpponentKind.Human);
            JoinResult join1 = manager.JoinGame(game1.GameId, game1.InviteCode);
            Assert.True(join1.Succeeded);

            CreateGameResponse game2 = manager.CreateGame(OpponentKind.Human);
            Assert.Equal(2, manager.ActiveGameCount);

            // Touch game1 via GetGame so game2 becomes the least recently used.
            Assert.NotNull(manager.GetGame(game1.GameId));

            CreateGameResponse game3 = manager.CreateGame(OpponentKind.Human);
            Assert.Equal(2, manager.ActiveGameCount);
            Assert.Null(manager.GetGame(game2.GameId));
            Assert.NotNull(manager.GetGame(game1.GameId));
            Assert.NotNull(manager.GetGame(game3.GameId));

            // Touch game1 via MakeMove so game3 becomes the least recently used.
            OperationResult moveResult = manager.MakeMove(game1.GameId, game1.SeatToken, new MoveRequest(4, 1, 4, 3));
            Assert.True(moveResult.Succeeded);

            CreateGameResponse game4 = manager.CreateGame(OpponentKind.Human);
            Assert.Equal(2, manager.ActiveGameCount);
            Assert.Null(manager.GetGame(game3.GameId));
            Assert.NotNull(manager.GetGame(game1.GameId));
            Assert.NotNull(manager.GetGame(game4.GameId));
        }
        finally
        {
            CleanupSqliteFiles(tempDb);
        }
    }

    [Fact]
    public void CreateGame_DefaultCapacity_EvictsOldestBeyond1000()
    {
        string tempDb = Path.Combine(Path.GetTempPath(), $"chess-evict1000-{Guid.NewGuid():N}.db");
        try
        {
            var manager = new GameManager(
                GameManager.DefaultMaxGames,
                TimeProvider.System,
                new MoveStatsStore(tempDb),
                new SeededRandomSource(1));
            Assert.Equal(1000, manager.MaxGames);

            CreateGameResponse first = manager.CreateGame(OpponentKind.Human);
            CreateGameResponse second = manager.CreateGame(OpponentKind.Human);
            for (int i = 2; i < 1000; i++)
            {
                manager.CreateGame(OpponentKind.Human);
            }

            Assert.Equal(1000, manager.ActiveGameCount);

            CreateGameResponse overflow = manager.CreateGame(OpponentKind.Human);
            Assert.Equal(1000, manager.ActiveGameCount);
            Assert.Null(manager.GetGame(first.GameId));
            Assert.NotNull(manager.GetGame(second.GameId));
            Assert.NotNull(manager.GetGame(overflow.GameId));
        }
        finally
        {
            CleanupSqliteFiles(tempDb);
        }
    }

    [Fact]
    public void TtlExpiration_EvictsWaitingInProgressAndFinishedGames_WithoutExtendingOnPolling()
    {
        string tempDb = Path.Combine(Path.GetTempPath(), $"chess-ttl-{Guid.NewGuid():N}.db");
        try
        {
            var time = new MutableTimeProvider();
            var manager = new GameManager(
                maxGames: 100,
                timeProvider: time,
                statsStore: new MoveStatsStore(tempDb),
                randomSource: new SeededRandomSource(1));

            // 1. WaitingForOpponent TTL = 1 hour, polling must NOT extend it
            CreateGameResponse waitingGame = manager.CreateGame(OpponentKind.Human);
            time.Advance(TimeSpan.FromMinutes(50));
            Assert.NotNull(manager.GetGame(waitingGame.GameId));
            time.Advance(TimeSpan.FromMinutes(9));
            Assert.NotNull(manager.GetGame(waitingGame.GameId));
            time.Advance(TimeSpan.FromMinutes(2)); // 61 minutes since creation, polled at 50m & 59m
            Assert.Null(manager.GetGame(waitingGame.GameId));

            // 2. InProgress TTL = 24 hours (clockless AI game), polling does NOT extend, MakeMove DOES extend
            CreateGameResponse activeGame = manager.CreateGame(OpponentKind.Random);

            time.Advance(TimeSpan.FromHours(23));
            Assert.NotNull(manager.GetGame(activeGame.GameId));
            time.Advance(TimeSpan.FromMinutes(59));
            Assert.NotNull(manager.GetGame(activeGame.GameId));

            // MakeMove resets LastStateChangedAt so game stays alive past original 24h
            Assert.True(manager.MakeMove(activeGame.GameId, activeGame.SeatToken, new MoveRequest(4, 1, 4, 3)).Succeeded);
            time.Advance(TimeSpan.FromHours(2));
            Assert.NotNull(manager.GetGame(activeGame.GameId));

            // Advance to 23h since MakeMove (2h + 21h) -> still alive; then +1h -> expires
            time.Advance(TimeSpan.FromHours(21));
            Assert.NotNull(manager.GetGame(activeGame.GameId));
            time.Advance(TimeSpan.FromHours(1));
            Assert.Null(manager.GetGame(activeGame.GameId));

            // 3. GameOver TTL = 1 hour
            CreateGameResponse finishedGame = manager.CreateGame(OpponentKind.Random);
            Assert.True(manager.Resign(finishedGame.GameId, finishedGame.SeatToken).Succeeded);
            time.Advance(TimeSpan.FromMinutes(59));
            Assert.NotNull(manager.GetGame(finishedGame.GameId));
            time.Advance(TimeSpan.FromMinutes(2));
            Assert.Null(manager.GetGame(finishedGame.GameId));
            Assert.Equal(0, manager.ActiveGameCount);
        }
        finally
        {
            CleanupSqliteFiles(tempDb);
        }
    }

    private static void CleanupSqliteFiles(string dbPath)
    {
        foreach (string suffix in new[] { "", "-wal", "-shm" })
        {
            string target = dbPath + suffix;
            if (File.Exists(target))
            {
                try
                {
                    File.Delete(target);
                }
                catch
                {
                    // Ignore
                }
            }
        }
    }
}

public sealed class DbSeederTests
{
    [Fact]
    public void SeedIfEmpty_SeedsConfiguredGamesOnceAndSkipsWhenAlreadyPopulated()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"chess-seed-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "seed.db");

        try
        {
            var statsStore = new MoveStatsStore(dbPath);
            Assert.True(statsStore.IsEmpty());

            var seeder = new DbSeederHostedService(
                statsStore,
                new SeededRandomSource(101),
                new SeedOptions(3),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<DbSeederHostedService>.Instance);

            int firstRun = seeder.SeedIfEmpty(3, maxPlies: 20);
            Assert.Equal(3, firstRun);
            Assert.False(statsStore.IsEmpty());

            var board = new Board(ChessRulesHelper.CreatePiece);
            board.Initialize();
            string startKey = ChessRulesHelper.BuildPositionKey(board, PlayerColor.White);
            Dictionary<string, MoveStatEntry> startStats = statsStore.GetMoveStats(startKey);
            Assert.Equal(3, startStats.Values.Sum(s => s.Count));

            int secondRun = seeder.SeedIfEmpty(5, maxPlies: 20);
            Assert.Equal(0, secondRun);
            Dictionary<string, MoveStatEntry> afterSecond = statsStore.GetMoveStats(startKey);
            Assert.Equal(3, afterSecond.Values.Sum(s => s.Count));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task SeedIfEmpty_ConcurrentRecordGameAndGetMoveStats_RecordsAllGames()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"chess-seed-concurrent-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "concurrent.db");

        const int seedCount = 40;
        const int concurrentWriteCount = 20;

        try
        {
            var statsStore = new MoveStatsStore(dbPath);
            Assert.True(statsStore.EnsureInitialized());

            var board = new Board(ChessRulesHelper.CreatePiece);
            board.Initialize();
            string startKey = ChessRulesHelper.BuildPositionKey(board, PlayerColor.White);
            const string concurrentKey = "concurrent-marker-position:W";

            var seeder = new DbSeederHostedService(
                statsStore,
                new SeededRandomSource(2026),
                new SeedOptions(seedCount),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<DbSeederHostedService>.Instance);

            Task<int> seedTask = Task.Run(() => seeder.SeedIfEmpty(seedCount, maxPlies: 60));

            // Wait until seeding has passed IsEmpty() and committed at least one game before starting concurrent writers/readers.
            while (statsStore.IsEmpty() && !seedTask.IsCompleted)
            {
                await Task.Delay(5);
            }

            Task[] concurrentOps = Enumerable.Range(0, concurrentWriteCount).Select(i => Task.Run(() =>
            {
                var readerStore = new MoveStatsStore(dbPath);
                var writerStore = new MoveStatsStore(dbPath);

                _ = readerStore.GetMoveStats(startKey);
                writerStore.RecordGame(
                    new[]
                    {
                        new RecordedGameMove(startKey, "e2e4", PlayerColor.White),
                        new RecordedGameMove(concurrentKey, "e2e4", PlayerColor.White)
                    },
                    i % 2 == 0 ? PlayerColor.White : PlayerColor.Black);
                _ = readerStore.GetMoveStats(concurrentKey);
            })).ToArray();

            int seeded = await seedTask;
            await Task.WhenAll(concurrentOps);

            Assert.Equal(seedCount, seeded);

            Dictionary<string, MoveStatEntry> startStats = statsStore.GetMoveStats(startKey);
            Assert.Equal(seedCount + concurrentWriteCount, startStats.Values.Sum(s => s.Count));

            MoveStatEntry? concurrentStat = statsStore.GetMoveStat(concurrentKey, "e2e4");
            Assert.NotNull(concurrentStat);
            Assert.Equal(concurrentWriteCount, concurrentStat.Count);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
