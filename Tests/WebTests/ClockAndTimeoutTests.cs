using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ChessGame.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ChessGame.WebTests;

public sealed class ClockAndTimeoutTests
{
    [Fact]
    public async Task FirstMoveTimeout_WhiteNoMove_SucceedsAt29s_AbortsAt30sWithoutStats()
    {
        using var env = await IsolatedClockApp.StartAsync();

        // At 29s: still InProgress and White's move succeeds
        (CreateGameResponse w1, JoinGameResponse b1) = await CreateAndJoinHumanAsync(env.Client);
        env.TimeProvider.Advance(TimeSpan.FromSeconds(29));
        GameStateDto? at29 = await env.Client.GetFromJsonAsync<GameStateDto>($"/api/games/{w1.GameId}");
        Assert.NotNull(at29);
        Assert.Equal("InProgress", at29.Status);
        Assert.False(at29.IsGameOver);
        Assert.NotNull(at29.FirstMoveDeadline);
        Assert.Null(at29.ClockRunningFor);
        Assert.Equal(HttpStatusCode.OK, (await PostMoveAsync(env.Client, w1.GameId, w1.SeatToken, 4, 1, 4, 3)).StatusCode);

        // At 30s: Aborted, no winner, not draw, no stats recorded
        (CreateGameResponse w2, JoinGameResponse _) = await CreateAndJoinHumanAsync(env.Client);
        env.TimeProvider.Advance(TimeSpan.FromSeconds(30));
        GameStateDto? at30 = await env.Client.GetFromJsonAsync<GameStateDto>($"/api/games/{w2.GameId}");
        Assert.NotNull(at30);
        Assert.Equal("GameOver", at30.Status);
        Assert.True(at30.IsGameOver);
        Assert.Null(at30.Winner);
        Assert.False(at30.IsDraw);
        Assert.Null(at30.DrawReason);
        Assert.Equal("Aborted", at30.EndReason);
        Assert.Null(at30.FirstMoveDeadline);
        Assert.Null(at30.ClockRunningFor);
        Assert.True(env.StatsStore.IsEmpty());

        // Move attempt after abort returns 409 with Aborted state
        HttpResponseMessage lateMove = await PostMoveAsync(env.Client, w2.GameId, w2.SeatToken, 4, 1, 4, 3);
        Assert.Equal(HttpStatusCode.Conflict, lateMove.StatusCode);
        ErrorResponse? lateErr = await lateMove.Content.ReadFromJsonAsync<ErrorResponse>();
        Assert.NotNull(lateErr);
        Assert.False(string.IsNullOrWhiteSpace(lateErr.Error));
        Assert.NotNull(lateErr.State);
        Assert.True(lateErr.State.IsGameOver);
        Assert.Equal("Aborted", lateErr.State.EndReason);
    }

    [Fact]
    public async Task FirstMoveTimeout_BlackNoMove_SucceedsAt29s_AbortsAt30sWithoutStats()
    {
        using var env = await IsolatedClockApp.StartAsync();

        // At 29s after White's first move: Black still InProgress and can move
        (CreateGameResponse w1, JoinGameResponse b1) = await CreateAndJoinHumanAsync(env.Client);
        Assert.Equal(HttpStatusCode.OK, (await PostMoveAsync(env.Client, w1.GameId, w1.SeatToken, 4, 1, 4, 3)).StatusCode);
        env.TimeProvider.Advance(TimeSpan.FromSeconds(29));
        GameStateDto? bAt29 = await env.Client.GetFromJsonAsync<GameStateDto>($"/api/games/{w1.GameId}");
        Assert.NotNull(bAt29);
        Assert.Equal("InProgress", bAt29.Status);
        Assert.False(bAt29.IsGameOver);
        Assert.Equal(HttpStatusCode.OK, (await PostMoveAsync(env.Client, w1.GameId, b1.SeatToken, 4, 6, 4, 4)).StatusCode);

        // At 30s after White's first move: Aborted, NOT recorded in MoveStatsStore despite White playing 1 move
        (CreateGameResponse w2, JoinGameResponse _) = await CreateAndJoinHumanAsync(env.Client);
        Assert.Equal(HttpStatusCode.OK, (await PostMoveAsync(env.Client, w2.GameId, w2.SeatToken, 3, 1, 3, 3)).StatusCode);
        env.TimeProvider.Advance(TimeSpan.FromSeconds(30));
        GameStateDto? bAt30 = await env.Client.GetFromJsonAsync<GameStateDto>($"/api/games/{w2.GameId}");
        Assert.NotNull(bAt30);
        Assert.Equal("GameOver", bAt30.Status);
        Assert.True(bAt30.IsGameOver);
        Assert.Null(bAt30.Winner);
        Assert.False(bAt30.IsDraw);
        Assert.Equal("Aborted", bAt30.EndReason);
        Assert.True(env.StatsStore.IsEmpty());
    }

    [Fact]
    public async Task FirstMoveTimeout_QuickMatchAndLobbyJoin_AbortAt30sWithoutStats()
    {
        using var env = await IsolatedClockApp.StartAsync();

        // 1. Quick match pairing
        QuickMatchResponse qmWhite = await QuickMatchAsync(env.Client, "QmWhite", "10+0");
        QuickMatchResponse qmBlack = await QuickMatchAsync(env.Client, "QmBlack", "10+0");
        Assert.Equal(qmWhite.GameId, qmBlack.GameId);
        Assert.Equal("InProgress", qmBlack.Status);

        env.TimeProvider.Advance(TimeSpan.FromSeconds(30));
        GameStateDto? qmAt30 = await env.Client.GetFromJsonAsync<GameStateDto>($"/api/games/{qmWhite.GameId}");
        Assert.NotNull(qmAt30);
        Assert.Equal("GameOver", qmAt30.Status);
        Assert.True(qmAt30.IsGameOver);
        Assert.Null(qmAt30.Winner);
        Assert.False(qmAt30.IsDraw);
        Assert.Null(qmAt30.DrawReason);
        Assert.Equal("Aborted", qmAt30.EndReason);
        Assert.True(env.StatsStore.IsEmpty());

        // 2. Lobby join (POST /api/lobby/{id}/join)
        QuickMatchResponse lobbyHost = await QuickMatchAsync(env.Client, "LobbyHost", "5+0");
        HttpResponseMessage joinRes = await env.Client.PostAsJsonAsync(
            $"/api/lobby/{lobbyHost.GameId}/join",
            new { playerName = "LobbyGuest" });
        Assert.Equal(HttpStatusCode.OK, joinRes.StatusCode);
        JoinGameResponse? lobbyGuest = await joinRes.Content.ReadFromJsonAsync<JoinGameResponse>();
        Assert.NotNull(lobbyGuest);
        Assert.Equal("InProgress", lobbyGuest.Status);

        env.TimeProvider.Advance(TimeSpan.FromSeconds(30));
        GameStateDto? lobbyAt30 = await env.Client.GetFromJsonAsync<GameStateDto>($"/api/games/{lobbyHost.GameId}");
        Assert.NotNull(lobbyAt30);
        Assert.Equal("GameOver", lobbyAt30.Status);
        Assert.True(lobbyAt30.IsGameOver);
        Assert.Null(lobbyAt30.Winner);
        Assert.False(lobbyAt30.IsDraw);
        Assert.Null(lobbyAt30.DrawReason);
        Assert.Equal("Aborted", lobbyAt30.EndReason);
        Assert.True(env.StatsStore.IsEmpty());
    }

    [Fact]
    public async Task PeriodicTimer_TriggerTimers_AbortsFirstMoveAndRecordsClockTimeoutWithoutGet()
    {
        using var env = await IsolatedClockApp.StartAsync();
        GameManager manager = env.App.Services.GetRequiredService<GameManager>();

        var startBoard = new Board(ChessRulesHelper.CreatePiece);
        startBoard.Initialize();
        string whiteStartKey = ChessRulesHelper.BuildPositionKey(startBoard, PlayerColor.White);

        // Create a first-move timeout game and a clock timeout game
        (CreateGameResponse fmWhite, JoinGameResponse _) = await CreateAndJoinHumanAsync(env.Client);
        (CreateGameResponse clkWhite, JoinGameResponse clkBlack) = await CreateAndJoinHumanAsync(env.Client, "5+0");
        Assert.Equal(HttpStatusCode.OK, (await PostMoveAsync(env.Client, clkWhite.GameId, clkWhite.SeatToken, 4, 1, 4, 3)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostMoveAsync(env.Client, clkWhite.GameId, clkBlack.SeatToken, 4, 6, 4, 4)).StatusCode);

        // Advance so both first-move timeout (30s) and White's clock (5m) are overdue
        env.TimeProvider.Advance(TimeSpan.FromMinutes(5));
        Assert.Null(env.StatsStore.GetMoveStat(whiteStartKey, "e2e4"));

        // Drive GameCleanupHostedService's PeriodicTimer without calling GET or SweepTimeouts()
        MoveStatEntry? statBeforeGet = null;
        DateTime deadline = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < deadline)
        {
            env.TimeProvider.TriggerTimers();
            statBeforeGet = env.StatsStore.GetMoveStat(whiteStartKey, "e2e4");
            if (statBeforeGet is not null)
            {
                break;
            }

            await Task.Delay(25);
        }

        Assert.NotNull(statBeforeGet);
        Assert.Equal(1, statBeforeGet.Count);
        Assert.Equal(0, statBeforeGet.Wins);
        Assert.Equal(0, statBeforeGet.Draws);
        Assert.Equal(1, statBeforeGet.Losses);

        // Both games were swept in the same PeriodicTimer pass, so manual SweepTimeouts() finds 0 remaining
        Assert.Equal(0, manager.SweepTimeouts());

        GameStateDto? fmAfter = await env.Client.GetFromJsonAsync<GameStateDto>($"/api/games/{fmWhite.GameId}");
        Assert.NotNull(fmAfter);
        Assert.True(fmAfter.IsGameOver);
        Assert.Null(fmAfter.Winner);
        Assert.False(fmAfter.IsDraw);
        Assert.Equal("Aborted", fmAfter.EndReason);
    }

    [Fact]
    public async Task BackgroundSweep_AbortsFirstMove_TimesOutClockWithStats_AndCancelsQuickMatchWithoutGet()
    {
        using var env = await IsolatedClockApp.StartAsync();
        GameManager manager = env.App.Services.GetRequiredService<GameManager>();

        // 1. First-move timeout swept without any GET
        (CreateGameResponse fmWhite, JoinGameResponse _) = await CreateAndJoinHumanAsync(env.Client);
        env.TimeProvider.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(1, manager.SweepTimeouts());
        Assert.Equal(0, manager.SweepTimeouts());
        Assert.True(env.StatsStore.IsEmpty());
        GameStateDto? fmAfter = await env.Client.GetFromJsonAsync<GameStateDto>($"/api/games/{fmWhite.GameId}");
        Assert.NotNull(fmAfter);
        Assert.Equal("Aborted", fmAfter.EndReason);
        Assert.True(fmAfter.IsGameOver);

        // 2. Clock timeout swept without any GET, stats recorded BEFORE any GET
        var startBoard = new Board(ChessRulesHelper.CreatePiece);
        startBoard.Initialize();
        string whiteStartKey = ChessRulesHelper.BuildPositionKey(startBoard, PlayerColor.White);

        (CreateGameResponse clkWhite, JoinGameResponse clkBlack) = await CreateAndJoinHumanAsync(env.Client, "5+0");
        Assert.Equal(HttpStatusCode.OK, (await PostMoveAsync(env.Client, clkWhite.GameId, clkWhite.SeatToken, 4, 1, 4, 3)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostMoveAsync(env.Client, clkWhite.GameId, clkBlack.SeatToken, 4, 6, 4, 4)).StatusCode);

        env.TimeProvider.Advance(TimeSpan.FromMinutes(5));
        Assert.Null(env.StatsStore.GetMoveStat(whiteStartKey, "e2e4"));
        Assert.Equal(1, manager.SweepTimeouts());
        MoveStatEntry? statBeforeGet = env.StatsStore.GetMoveStat(whiteStartKey, "e2e4");
        Assert.NotNull(statBeforeGet);
        Assert.Equal(1, statBeforeGet.Losses);
        Assert.Equal(0, statBeforeGet.Wins);
        Assert.Equal(1, statBeforeGet.Count);

        GameStateDto? clkAfter = await env.Client.GetFromJsonAsync<GameStateDto>($"/api/games/{clkWhite.GameId}");
        Assert.NotNull(clkAfter);
        Assert.True(clkAfter.IsGameOver);
        Assert.Equal("Timeout", clkAfter.EndReason);
        Assert.Equal("Black", clkAfter.Winner);
        Assert.Equal(0L, clkAfter.WhiteRemainingMs);

        // Purge after GameOverTtl so ActiveGameCount is clean for subtest 3
        env.TimeProvider.Advance(TimeSpan.FromHours(2));
        Assert.Equal(2, manager.PurgeExpiredGames());
        Assert.Equal(0, manager.ActiveGameCount);

        // 3. Quick-match waiting timeout swept without any GET
        HttpResponseMessage qmRes = await env.Client.PostAsJsonAsync(
            "/api/matchmaking/quick",
            new QuickMatchRequest("Waiter", "10+0"));
        Assert.Equal(HttpStatusCode.OK, qmRes.StatusCode);
        env.TimeProvider.Advance(TimeSpan.FromMinutes(3));
        Assert.Equal(1, manager.SweepTimeouts());
        Assert.Equal(0, manager.ActiveGameCount);
    }

    [Fact]
    public async Task QuickMatchSearchTimeout_PairsAt2m59s_CancelsAt3m00s_PrivateInviteUnaffected()
    {
        using var env = await IsolatedClockApp.StartAsync();

        // Private invite game stays alive past 3m
        CreateGameResponse privateGame = await CreateHumanGameAsync(env.Client, "PrivateHost");

        // Quick match waiting game with heartbeats at 1m and 2m
        QuickMatchResponse qm1 = await QuickMatchAsync(env.Client, "Alice", "10+0");
        env.TimeProvider.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(HttpStatusCode.OK, (await GetGameWithTokenAsync(env.Client, qm1.GameId, qm1.SeatToken)).StatusCode);
        env.TimeProvider.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(HttpStatusCode.OK, (await GetGameWithTokenAsync(env.Client, qm1.GameId, qm1.SeatToken)).StatusCode);
        env.TimeProvider.Advance(TimeSpan.FromSeconds(59)); // 2m59s

        QuickMatchResponse qm1Join = await QuickMatchAsync(env.Client, "Bob", "10+0");
        Assert.Equal(qm1.GameId, qm1Join.GameId);
        Assert.Equal("InProgress", qm1Join.Status);
        Assert.Equal("Black", qm1Join.YourColor);

        // Second quick match waiting game: heartbeats at 1m and 2m do NOT extend 3m00s timeout
        QuickMatchResponse qm2 = await QuickMatchAsync(env.Client, "Carol", "10+0");
        env.TimeProvider.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(HttpStatusCode.OK, (await GetGameWithTokenAsync(env.Client, qm2.GameId, qm2.SeatToken)).StatusCode);
        env.TimeProvider.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(HttpStatusCode.OK, (await GetGameWithTokenAsync(env.Client, qm2.GameId, qm2.SeatToken)).StatusCode);
        env.TimeProvider.Advance(TimeSpan.FromMinutes(1)); // 3m00s

        Assert.Equal(HttpStatusCode.NotFound, (await env.Client.GetAsync($"/api/games/{qm2.GameId}")).StatusCode);
        List<LobbyGameDto>? lobby = await env.Client.GetFromJsonAsync<List<LobbyGameDto>>("/api/lobby");
        Assert.NotNull(lobby);
        Assert.DoesNotContain(lobby, g => g.GameId == qm2.GameId);

        // New quick match creates a new waiting game as White (different GameId)
        QuickMatchResponse qm3 = await QuickMatchAsync(env.Client, "Dave", "10+0");
        Assert.Equal("White", qm3.YourColor);
        Assert.Equal("WaitingForOpponent", qm3.Status);
        Assert.NotEqual(qm2.GameId, qm3.GameId);

        // Private invite game is NOT canceled at 3m+ (actually ~6m elapsed)
        HttpResponseMessage privGet = await env.Client.GetAsync($"/api/games/{privateGame.GameId}");
        Assert.Equal(HttpStatusCode.OK, privGet.StatusCode);
        GameStateDto? privState = await privGet.Content.ReadFromJsonAsync<GameStateDto>();
        Assert.NotNull(privState);
        Assert.Equal("WaitingForOpponent", privState.Status);
    }

    [Fact]
    public async Task TimeControl_MatchingDefaultAndValidation()
    {
        using var env = await IsolatedClockApp.StartAsync();

        // Invalid timeControl rejected with 400 on quick match and create game (including random AI)
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await env.Client.PostAsJsonAsync("/api/matchmaking/quick", new QuickMatchRequest("A", "3+0"))).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await env.Client.PostAsJsonAsync("/api/matchmaking/quick", new QuickMatchRequest("A", "invalid"))).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await env.Client.PostAsJsonAsync("/api/games", new CreateGameRequest("human", "A", "3+0"))).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await env.Client.PostAsJsonAsync("/api/games", new CreateGameRequest("random", "A", "invalid"))).StatusCode);

        // Default when omitted is "10+0"
        QuickMatchResponse defQm = await QuickMatchAsync(env.Client, "DefaultUser", null);
        Assert.Equal("10+0", defQm.TimeControl);
        Assert.Equal(600_000L, defQm.WhiteRemainingMs);
        Assert.Equal(600_000L, defQm.BlackRemainingMs);

        // 5+0 and 15+10 do NOT pair with each other or 10+0
        QuickMatchResponse fiveW = await QuickMatchAsync(env.Client, "FiveW", "5+0");
        Assert.Equal("White", fiveW.YourColor);
        Assert.Equal("5+0", fiveW.TimeControl);
        Assert.NotEqual(defQm.GameId, fiveW.GameId);

        QuickMatchResponse fifteenW = await QuickMatchAsync(env.Client, "FifteenW", "15+10");
        Assert.Equal("White", fifteenW.YourColor);
        Assert.Equal("15+10", fifteenW.TimeControl);
        Assert.NotEqual(fiveW.GameId, fifteenW.GameId);
        Assert.NotEqual(defQm.GameId, fifteenW.GameId);

        // /api/lobby exposes timeControl
        List<LobbyGameDto>? lobby = await env.Client.GetFromJsonAsync<List<LobbyGameDto>>("/api/lobby");
        Assert.NotNull(lobby);
        Assert.Equal(3, lobby.Count);
        Assert.Equal("10+0", lobby.Single(g => g.GameId == defQm.GameId).TimeControl);
        Assert.Equal("5+0", lobby.Single(g => g.GameId == fiveW.GameId).TimeControl);
        Assert.Equal("15+10", lobby.Single(g => g.GameId == fifteenW.GameId).TimeControl);

        // Second 5+0 pairs with fiveW
        QuickMatchResponse fiveB = await QuickMatchAsync(env.Client, "FiveB", "5+0");
        Assert.Equal(fiveW.GameId, fiveB.GameId);
        Assert.Equal("Black", fiveB.YourColor);
        Assert.Equal("5+0", fiveB.TimeControl);
        Assert.Equal(300_000L, fiveB.WhiteRemainingMs);
        Assert.Equal(300_000L, fiveB.BlackRemainingMs);
    }

    [Fact]
    public async Task ChessClock_FreezesDuringFirstMoves_AndAppliesIncrementAndDeduction()
    {
        using var env = await IsolatedClockApp.StartAsync();

        // 15+10 game
        (CreateGameResponse w, JoinGameResponse b) = await CreateAndJoinHumanAsync(env.Client, "15+10");
        Assert.Equal("15+10", w.TimeControl);
        Assert.Equal(900_000L, w.WhiteRemainingMs);
        Assert.Equal(900_000L, w.BlackRemainingMs);
        Assert.Null(w.ClockRunningFor);
        Assert.NotNull(b.FirstMoveDeadline);

        // W1 at +10s: no deduction, no increment, clock still stopped
        env.TimeProvider.Advance(TimeSpan.FromSeconds(10));
        HttpResponseMessage w1Res = await PostMoveAsync(env.Client, w.GameId, w.SeatToken, 4, 1, 4, 3);
        Assert.Equal(HttpStatusCode.OK, w1Res.StatusCode);
        GameStateDto? afterW1 = await w1Res.Content.ReadFromJsonAsync<GameStateDto>();
        Assert.NotNull(afterW1);
        Assert.Equal(900_000L, afterW1.WhiteRemainingMs);
        Assert.Equal(900_000L, afterW1.BlackRemainingMs);
        Assert.Null(afterW1.ClockRunningFor);
        Assert.NotNull(afterW1.FirstMoveDeadline);

        // B1 at +15s: no deduction, no increment, clock starts for White
        env.TimeProvider.Advance(TimeSpan.FromSeconds(15));
        HttpResponseMessage b1Res = await PostMoveAsync(env.Client, w.GameId, b.SeatToken, 4, 6, 4, 4);
        Assert.Equal(HttpStatusCode.OK, b1Res.StatusCode);
        GameStateDto? afterB1 = await b1Res.Content.ReadFromJsonAsync<GameStateDto>();
        Assert.NotNull(afterB1);
        Assert.Equal(900_000L, afterB1.WhiteRemainingMs);
        Assert.Equal(900_000L, afterB1.BlackRemainingMs);
        Assert.Equal("White", afterB1.ClockRunningFor);
        Assert.Null(afterB1.FirstMoveDeadline);

        // Advance 12s: live GET shows ONLY White decreased
        env.TimeProvider.Advance(TimeSpan.FromSeconds(12));
        GameStateDto? live = await env.Client.GetFromJsonAsync<GameStateDto>($"/api/games/{w.GameId}");
        Assert.NotNull(live);
        Assert.Equal(888_000L, live.WhiteRemainingMs);
        Assert.Equal(900_000L, live.BlackRemainingMs);
        Assert.Equal("White", live.ClockRunningFor);

        // White moves after 12s -> 900_000 - 12_000 + 10_000 = 898_000
        GameStateDto? afterW2 = await (await PostMoveAsync(env.Client, w.GameId, w.SeatToken, 6, 0, 5, 2))
            .Content.ReadFromJsonAsync<GameStateDto>();
        Assert.NotNull(afterW2);
        Assert.Equal(898_000L, afterW2.WhiteRemainingMs);
        Assert.Equal(900_000L, afterW2.BlackRemainingMs);
        Assert.Equal("Black", afterW2.ClockRunningFor);

        // Black moves after 20s -> 900_000 - 20_000 + 10_000 = 890_000
        env.TimeProvider.Advance(TimeSpan.FromSeconds(20));
        GameStateDto? afterB2 = await (await PostMoveAsync(env.Client, w.GameId, b.SeatToken, 1, 7, 2, 5))
            .Content.ReadFromJsonAsync<GameStateDto>();
        Assert.NotNull(afterB2);
        Assert.Equal(898_000L, afterB2.WhiteRemainingMs);
        Assert.Equal(890_000L, afterB2.BlackRemainingMs);
        Assert.Equal("White", afterB2.ClockRunningFor);

        // 5+0 game: zero increment
        (CreateGameResponse w5, JoinGameResponse b5) = await CreateAndJoinHumanAsync(env.Client, "5+0");
        Assert.Equal(HttpStatusCode.OK, (await PostMoveAsync(env.Client, w5.GameId, w5.SeatToken, 4, 1, 4, 3)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostMoveAsync(env.Client, w5.GameId, b5.SeatToken, 4, 6, 4, 4)).StatusCode);
        env.TimeProvider.Advance(TimeSpan.FromSeconds(7));
        GameStateDto? afterW5 = await (await PostMoveAsync(env.Client, w5.GameId, w5.SeatToken, 3, 1, 3, 3))
            .Content.ReadFromJsonAsync<GameStateDto>();
        Assert.NotNull(afterW5);
        Assert.Equal(293_000L, afterW5.WhiteRemainingMs);
        Assert.Equal(300_000L, afterW5.BlackRemainingMs);
    }

    [Fact]
    public async Task ClockTimeout_RejectsMoveWithTerminalState_RecordsStatsOnce_AndNoSecretLeak()
    {
        using var env = await IsolatedClockApp.StartAsync();
        GameManager manager = env.App.Services.GetRequiredService<GameManager>();

        var startBoard = new Board(ChessRulesHelper.CreatePiece);
        startBoard.Initialize();
        string whiteStartKey = ChessRulesHelper.BuildPositionKey(startBoard, PlayerColor.White);

        (CreateGameResponse w, JoinGameResponse b) = await CreateAndJoinHumanAsync(env.Client, "5+0");
        Assert.Equal(HttpStatusCode.OK, (await PostMoveAsync(env.Client, w.GameId, w.SeatToken, 4, 1, 4, 3)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostMoveAsync(env.Client, w.GameId, b.SeatToken, 4, 6, 4, 4)).StatusCode);

        // Advance past White's 5m clock and submit a move BEFORE any GET
        env.TimeProvider.Advance(TimeSpan.FromMinutes(5));
        HttpResponseMessage moveRes = await PostMoveAsync(env.Client, w.GameId, w.SeatToken, 3, 1, 3, 3);
        Assert.Equal(HttpStatusCode.Conflict, moveRes.StatusCode);
        string rawMoveJson = await moveRes.Content.ReadAsStringAsync();
        AssertDoesNotContainSecrets(rawMoveJson, w.SeatToken, b.SeatToken, w.InviteCode!);

        ErrorResponse? err = JsonSerializer.Deserialize<ErrorResponse>(rawMoveJson, JsonWebDefaults());
        Assert.NotNull(err);
        Assert.False(string.IsNullOrWhiteSpace(err.Error));
        Assert.NotNull(err.State);
        Assert.True(err.State.IsGameOver);
        Assert.Equal("Timeout", err.State.EndReason);
        Assert.Equal("Black", err.State.Winner);
        Assert.False(err.State.IsDraw);
        Assert.Equal(0L, err.State.WhiteRemainingMs);
        Assert.Null(err.State.ClockRunningFor);
        Assert.Equal(env.TimeProvider.GetUtcNow(), err.State.ServerNow);
        // Board must remain unchanged (d2 pawn still at (3,1), d4 empty)
        Assert.Equal("Pawn", err.State.Board[1][3]?.Kind);
        Assert.Null(err.State.Board[3][3]);

        // Verify GET (anonymous & authenticated) & lobby raw JSON leak no secrets
        string rawGetJson = await env.Client.GetStringAsync($"/api/games/{w.GameId}");
        AssertDoesNotContainSecrets(rawGetJson, w.SeatToken, b.SeatToken, w.InviteCode!);

        using HttpResponseMessage authGetRes = await GetGameWithTokenAsync(env.Client, w.GameId, w.SeatToken);
        Assert.Equal(HttpStatusCode.OK, authGetRes.StatusCode);
        string rawAuthGetJson = await authGetRes.Content.ReadAsStringAsync();
        AssertDoesNotContainSecrets(rawAuthGetJson, w.SeatToken, b.SeatToken, w.InviteCode!);

        QuickMatchResponse waiting = await QuickMatchAsync(env.Client, "LobbyCheck", "10+0");
        string rawLobbyJson = await env.Client.GetStringAsync("/api/lobby");
        Assert.DoesNotContain("seatToken", rawLobbyJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("inviteCode", rawLobbyJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(waiting.SeatToken, rawLobbyJson, StringComparison.Ordinal);

        // Stats recorded exactly once across repeated GETs, sweep, and purge
        _ = await env.Client.GetAsync($"/api/games/{w.GameId}");
        _ = manager.SweepTimeouts();
        env.TimeProvider.Advance(TimeSpan.FromHours(2));
        _ = manager.PurgeExpiredGames();

        MoveStatEntry? stat = env.StatsStore.GetMoveStat(whiteStartKey, "e2e4");
        Assert.NotNull(stat);
        Assert.Equal(1, stat.Count);
        Assert.Equal(0, stat.Wins);
        Assert.Equal(0, stat.Draws);
        Assert.Equal(1, stat.Losses);
    }

    [Fact]
    public async Task ClockTimeout_VsBareKing_IsDrawRecordedOnce()
    {
        using var env = await IsolatedClockApp.StartAsync();
        GameManager manager = env.App.Services.GetRequiredService<GameManager>();

        var startBoard = new Board(ChessRulesHelper.CreatePiece);
        startBoard.Initialize();
        string whiteStartKey = ChessRulesHelper.BuildPositionKey(startBoard, PlayerColor.White);

        (CreateGameResponse w, JoinGameResponse b) = await CreateAndJoinHumanAsync(env.Client, "5+0");

        // Legal sequence where Black's Queen captures all 15 non-king White pieces, leaving bare White King.
        (bool IsWhite, int Fx, int Fy, int Tx, int Ty)[] sequence =
        {
            (true,  4, 1, 4, 3), // 1. W e2->e4
            (false, 4, 6, 4, 5), // 1. B e7->e6
            (true,  4, 0, 4, 1), // 2. W Ke1->e2
            (false, 3, 7, 7, 3), // 2. B Qd8->h4
            (true,  4, 1, 4, 0), // 3. W Ke2->e1
            (false, 7, 3, 7, 1), // 3. B Qxh2 (1)
            (true,  4, 0, 4, 1), // 4. W Ke1->e2
            (false, 7, 1, 6, 1), // 4. B Qxg2 (2)
            (true,  4, 1, 4, 0), // 5. W Ke2->e1
            (false, 6, 1, 5, 1), // 5. B Qxf2 (3)
            (true,  4, 0, 4, 1), // 6. W Ke1->e2
            (false, 5, 1, 5, 0), // 6. B Qxf1 (4)
            (true,  4, 1, 4, 0), // 7. W Ke2->e1
            (false, 5, 0, 6, 0), // 7. B Qxg1 (5)
            (true,  4, 0, 4, 1), // 8. W Ke1->e2
            (false, 6, 0, 7, 0), // 8. B Qxh1 (6)
            (true,  4, 1, 4, 0), // 9. W Ke2->e1
            (false, 7, 0, 7, 3), // 9. B Qh1->h4
            (true,  4, 0, 4, 1), // 10. W Ke1->e2
            (false, 7, 3, 4, 3), // 10. B Qxe4 (7)
            (true,  4, 1, 4, 0), // 11. W Ke2->e1
            (false, 4, 3, 2, 1), // 11. B Qxc2 (8)
            (true,  4, 0, 4, 1), // 12. W Ke1->e2
            (false, 2, 1, 3, 1), // 12. B Qxd2 (9)
            (true,  4, 1, 4, 0), // 13. W Ke2->e1
            (false, 3, 1, 3, 0), // 13. B Qxd1 (10)
            (true,  4, 0, 4, 1), // 14. W Ke1->e2
            (false, 3, 0, 2, 0), // 14. B Qxc1 (11)
            (true,  4, 1, 4, 0), // 15. W Ke2->e1
            (false, 2, 0, 1, 0), // 15. B Qxb1 (12)
            (true,  4, 0, 4, 1), // 16. W Ke1->e2
            (false, 1, 0, 0, 0), // 16. B Qxa1 (13)
            (true,  4, 1, 4, 0), // 17. W Ke2->e1
            (false, 0, 0, 0, 1), // 17. B Qxa2 (14)
            (true,  4, 0, 4, 1), // 18. W Ke1->e2
            (false, 0, 1, 1, 1), // 18. B Qxb2 (15)
            (true,  4, 1, 4, 0), // 19. W Ke2->e1 (Black to move vs bare White King)
        };

        GameStateDto? lastState = null;
        foreach (var step in sequence)
        {
            string token = step.IsWhite ? w.SeatToken : b.SeatToken;
            HttpResponseMessage res = await PostMoveAsync(env.Client, w.GameId, token, step.Fx, step.Fy, step.Tx, step.Ty);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            lastState = await res.Content.ReadFromJsonAsync<GameStateDto>();
        }

        Assert.NotNull(lastState);
        Assert.False(lastState.IsGameOver);
        Assert.Equal("Black", lastState.CurrentTurn);
        Assert.Equal("Black", lastState.ClockRunningFor);

        // Count White pieces on board: must be exactly 1 (King)
        int whitePieceCount = lastState.Board.SelectMany(r => r).Count(p => p?.Color == "White");
        Assert.Equal(1, whitePieceCount);
        Assert.Equal("King", lastState.Board[0][4]?.Kind);

        // Advance past Black's 5m clock -> TimeoutVsInsufficientMaterial draw
        env.TimeProvider.Advance(TimeSpan.FromMinutes(5));
        GameStateDto? ended = await env.Client.GetFromJsonAsync<GameStateDto>($"/api/games/{w.GameId}");
        Assert.NotNull(ended);
        Assert.True(ended.IsGameOver);
        Assert.True(ended.IsDraw);
        Assert.Null(ended.Winner);
        Assert.Equal("TimeoutVsInsufficientMaterial", ended.DrawReason);
        Assert.Equal("TimeoutVsInsufficientMaterial", ended.EndReason);
        Assert.Equal(0L, ended.BlackRemainingMs);

        // Move attempt after TimeoutVsInsufficientMaterial returns 409 with terminal draw state
        HttpResponseMessage lateMove = await PostMoveAsync(env.Client, w.GameId, b.SeatToken, 1, 1, 1, 2);
        Assert.Equal(HttpStatusCode.Conflict, lateMove.StatusCode);
        ErrorResponse? lateErr = await lateMove.Content.ReadFromJsonAsync<ErrorResponse>();
        Assert.NotNull(lateErr);
        Assert.NotNull(lateErr.State);
        Assert.True(lateErr.State.IsGameOver);
        Assert.True(lateErr.State.IsDraw);
        Assert.Equal("TimeoutVsInsufficientMaterial", lateErr.State.EndReason);

        // Repeated GET, sweep, purge -> still recorded exactly once as Draw
        _ = await env.Client.GetAsync($"/api/games/{w.GameId}");
        _ = manager.SweepTimeouts();
        env.TimeProvider.Advance(TimeSpan.FromHours(2));
        _ = manager.PurgeExpiredGames();

        MoveStatEntry? stat = env.StatsStore.GetMoveStat(whiteStartKey, "e2e4");
        Assert.NotNull(stat);
        Assert.Equal(1, stat.Count);
        Assert.Equal(1, stat.Draws);
        Assert.Equal(0, stat.Wins);
        Assert.Equal(0, stat.Losses);
    }

    [Fact]
    public async Task ExistingEndReasons_ResignAndCheckmate_SetEndReason()
    {
        using var env = await IsolatedClockApp.StartAsync();

        // Resign
        (CreateGameResponse rw, JoinGameResponse rb) = await CreateAndJoinHumanAsync(env.Client);
        using var resignReq = new HttpRequestMessage(HttpMethod.Post, $"/api/games/{rw.GameId}/resign");
        resignReq.Headers.Add(ChessGameWebApp.SeatTokenHeader, rb.SeatToken);
        GameStateDto? resigned = await (await env.Client.SendAsync(resignReq)).Content.ReadFromJsonAsync<GameStateDto>();
        Assert.NotNull(resigned);
        Assert.Equal("Resign", resigned.EndReason);
        Assert.Equal("White", resigned.Winner);

        // Checkmate (King capture)
        (CreateGameResponse mw, JoinGameResponse mb) = await CreateAndJoinHumanAsync(env.Client);
        Assert.Equal(HttpStatusCode.OK, (await PostMoveAsync(env.Client, mw.GameId, mw.SeatToken, 4, 1, 4, 3)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostMoveAsync(env.Client, mw.GameId, mb.SeatToken, 4, 6, 4, 4)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostMoveAsync(env.Client, mw.GameId, mw.SeatToken, 3, 0, 7, 4)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostMoveAsync(env.Client, mw.GameId, mb.SeatToken, 0, 6, 0, 5)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostMoveAsync(env.Client, mw.GameId, mw.SeatToken, 7, 4, 5, 6)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostMoveAsync(env.Client, mw.GameId, mb.SeatToken, 1, 6, 1, 5)).StatusCode);
        GameStateDto? mated = await (await PostMoveAsync(env.Client, mw.GameId, mw.SeatToken, 5, 6, 4, 7))
            .Content.ReadFromJsonAsync<GameStateDto>();
        Assert.NotNull(mated);
        Assert.True(mated.IsGameOver);
        Assert.Equal("Checkmate", mated.EndReason);
        Assert.Equal("White", mated.Winner);
    }

    [Fact]
    public async Task AiGames_HaveNoClockOrFirstMoveTimeout_AndSurviveOneHour()
    {
        using var env = await IsolatedClockApp.StartAsync();

        foreach (string opponent in new[] { "random", "db" })
        {
            HttpResponseMessage createRes = await env.Client.PostAsJsonAsync(
                "/api/games",
                new CreateGameRequest(opponent));
            Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
            CreateGameResponse? game = await createRes.Content.ReadFromJsonAsync<CreateGameResponse>();
            Assert.NotNull(game);
            Assert.Null(game.TimeControl);
            Assert.Null(game.WhiteRemainingMs);
            Assert.Null(game.BlackRemainingMs);
            Assert.Null(game.ClockRunningFor);
            Assert.Null(game.FirstMoveDeadline);
            Assert.Null(game.EndReason);

            env.TimeProvider.Advance(TimeSpan.FromHours(1));
            GameStateDto? afterHour = await env.Client.GetFromJsonAsync<GameStateDto>($"/api/games/{game.GameId}");
            Assert.NotNull(afterHour);
            Assert.Equal("InProgress", afterHour.Status);
            Assert.False(afterHour.IsGameOver);
            Assert.Null(afterHour.TimeControl);
            Assert.Null(afterHour.WhiteRemainingMs);
            Assert.Null(afterHour.BlackRemainingMs);
            Assert.Null(afterHour.ClockRunningFor);
            Assert.Null(afterHour.FirstMoveDeadline);

            HttpResponseMessage moveRes = await PostMoveAsync(env.Client, game.GameId, game.SeatToken, 4, 1, 4, 3);
            Assert.Equal(HttpStatusCode.OK, moveRes.StatusCode);
        }
    }

    [Fact]
    public async Task IndexHtml_ContainsClockTimeControlAndFirstMoveElements()
    {
        using var env = await IsolatedClockApp.StartAsync();

        HttpResponseMessage res = await env.Client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        string html = await res.Content.ReadAsStringAsync();

        Assert.Contains("time-control-group", html);
        Assert.Contains("data-tc=\"5+0\"", html);
        Assert.Contains("data-tc=\"10+0\"", html);
        Assert.Contains("data-tc=\"15+10\"", html);
        Assert.Contains("top-player-bar", html);
        Assert.Contains("bottom-player-bar", html);
        Assert.Contains("top-player-clock", html);
        Assert.Contains("bottom-player-clock", html);
        Assert.Contains("first-move-banner", html);
        Assert.Contains("retry-quick-match-btn", html);
        Assert.Contains("timeout-play-ai-btn", html);
        Assert.Contains("time-control-badge", html);
    }

    private static async Task<CreateGameResponse> CreateHumanGameAsync(HttpClient client, string? playerName = null, string? timeControl = null)
    {
        HttpResponseMessage res = await client.PostAsJsonAsync(
            "/api/games",
            new CreateGameRequest("human", playerName, timeControl));
        res.EnsureSuccessStatusCode();
        CreateGameResponse? dto = await res.Content.ReadFromJsonAsync<CreateGameResponse>();
        Assert.NotNull(dto);
        return dto;
    }

    private static async Task<(CreateGameResponse White, JoinGameResponse Black)> CreateAndJoinHumanAsync(
        HttpClient client,
        string? timeControl = null)
    {
        CreateGameResponse white = await CreateHumanGameAsync(client, "White", timeControl);
        HttpResponseMessage joinRes = await client.PostAsJsonAsync(
            $"/api/games/{white.GameId}/join",
            new JoinGameRequest(white.InviteCode, "Black"));
        joinRes.EnsureSuccessStatusCode();
        JoinGameResponse? black = await joinRes.Content.ReadFromJsonAsync<JoinGameResponse>();
        Assert.NotNull(black);
        return (white, black);
    }

    private static async Task<QuickMatchResponse> QuickMatchAsync(HttpClient client, string? playerName, string? timeControl)
    {
        HttpResponseMessage res = await client.PostAsJsonAsync(
            "/api/matchmaking/quick",
            new QuickMatchRequest(playerName, timeControl));
        res.EnsureSuccessStatusCode();
        QuickMatchResponse? dto = await res.Content.ReadFromJsonAsync<QuickMatchResponse>();
        Assert.NotNull(dto);
        return dto;
    }

    private static Task<HttpResponseMessage> GetGameWithTokenAsync(HttpClient client, string gameId, string seatToken)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, $"/api/games/{gameId}");
        req.Headers.Add(ChessGameWebApp.SeatTokenHeader, seatToken);
        return client.SendAsync(req);
    }

    private static Task<HttpResponseMessage> PostMoveAsync(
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

    private static void AssertDoesNotContainSecrets(string json, string whiteToken, string blackToken, string inviteCode)
    {
        Assert.DoesNotContain("seatToken", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("inviteCode", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(whiteToken, json, StringComparison.Ordinal);
        Assert.DoesNotContain(blackToken, json, StringComparison.Ordinal);
        Assert.DoesNotContain(inviteCode, json, StringComparison.Ordinal);
    }

    private static JsonSerializerOptions JsonWebDefaults() => new(JsonSerializerDefaults.Web);

    private sealed class IsolatedClockApp : IDisposable
    {
        public string TempDir { get; }
        public WebApplication App { get; }
        public HttpClient Client { get; }
        public MutableTimeProvider TimeProvider { get; }
        public MoveStatsStore StatsStore => App.Services.GetRequiredService<MoveStatsStore>();

        private IsolatedClockApp(WebApplication app, HttpClient client, MutableTimeProvider timeProvider, string tempDir)
        {
            App = app;
            Client = client;
            TimeProvider = timeProvider;
            TempDir = tempDir;
        }

        public static async Task<IsolatedClockApp> StartAsync()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"chess-clock-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            string dbPath = Path.Combine(tempDir, "chess.db");
            var timeProvider = new MutableTimeProvider();

            WebApplication app = ChessGameWebApp.BuildApp(
                args: new[] { "--urls", "http://127.0.0.1:0" },
                contentRootPath: ChessWebApiServerFixture.ResolveWebDirectory(),
                dbPath: dbPath,
                timeProvider: timeProvider,
                randomSource: new SeededRandomSource(2026),
                seedGames: 0);

            await app.StartAsync();
            var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            return new IsolatedClockApp(app, client, timeProvider, tempDir);
        }

        public void Dispose()
        {
            Client.Dispose();
            App.StopAsync().GetAwaiter().GetResult();
            App.DisposeAsync().AsTask().GetAwaiter().GetResult();
            if (Directory.Exists(TempDir))
            {
                try
                {
                    Directory.Delete(TempDir, recursive: true);
                }
                catch
                {
                    // Ignore
                }
            }
        }
    }
}
