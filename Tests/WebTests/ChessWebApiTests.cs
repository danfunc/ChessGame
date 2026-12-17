using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ChessGame.Web;
using Microsoft.AspNetCore.Builder;
using Xunit;

namespace ChessGame.WebTests;

public sealed class ChessWebApiServerFixture : IAsyncLifetime
{
    private WebApplication? _app;
    public HttpClient Client { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        string webRoot = ResolveWebDirectory();
        _app = ChessGameWebApp.BuildApp(
            args: new[] { "--urls", "http://127.0.0.1:0" },
            contentRootPath: webRoot);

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
    }

    private static string ResolveWebDirectory()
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
    }

    [Fact]
    public async Task CreateGame_ReturnsInitialBoardAndWhiteTurn()
    {
        HttpResponseMessage createRes = await _client.PostAsync("/api/games", content: null);
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);

        GameStateDto? game = await createRes.Content.ReadFromJsonAsync<GameStateDto>();
        Assert.NotNull(game);
        Assert.False(string.IsNullOrWhiteSpace(game.GameId));
        Assert.Equal("White", game.CurrentTurn);
        Assert.Null(game.Winner);
        Assert.False(game.IsGameOver);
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
    }

    [Fact]
    public async Task LegalMove_UpdatesBoardAndAlternatesTurn()
    {
        GameStateDto created = await CreateGameAsync();

        // White: e2 (4,1) -> e4 (4,3)
        HttpResponseMessage whiteMoveRes = await _client.PostAsJsonAsync(
            $"/api/games/{created.GameId}/move",
            new MoveRequest(4, 1, 4, 3));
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
        HttpResponseMessage blackMoveRes = await _client.PostAsJsonAsync(
            $"/api/games/{created.GameId}/move",
            new MoveRequest(4, 6, 4, 4));
        Assert.Equal(HttpStatusCode.OK, blackMoveRes.StatusCode);

        GameStateDto? afterBlack = await blackMoveRes.Content.ReadFromJsonAsync<GameStateDto>();
        Assert.NotNull(afterBlack);
        Assert.Null(afterBlack.Board[6][4]);
        Assert.Equal("Pawn", afterBlack.Board[4][4]?.Kind);
        Assert.Equal("Black", afterBlack.Board[4][4]?.Color);
        Assert.Equal("White", afterBlack.CurrentTurn);
    }

    [Fact]
    public async Task IllegalMoves_AreRejectedWith400AndLeaveBoardUnchanged()
    {
        GameStateDto created = await CreateGameAsync();

        // 1. Empty source square
        HttpResponseMessage emptyRes = await _client.PostAsJsonAsync(
            $"/api/games/{created.GameId}/move",
            new MoveRequest(4, 3, 4, 4));
        Assert.Equal(HttpStatusCode.BadRequest, emptyRes.StatusCode);
        ErrorResponse? emptyErr = await emptyRes.Content.ReadFromJsonAsync<ErrorResponse>();
        Assert.False(string.IsNullOrWhiteSpace(emptyErr?.Error));

        // 2. Opponent piece on White's turn
        HttpResponseMessage opponentRes = await _client.PostAsJsonAsync(
            $"/api/games/{created.GameId}/move",
            new MoveRequest(4, 6, 4, 5));
        Assert.Equal(HttpStatusCode.BadRequest, opponentRes.StatusCode);
        ErrorResponse? opponentErr = await opponentRes.Content.ReadFromJsonAsync<ErrorResponse>();
        Assert.False(string.IsNullOrWhiteSpace(opponentErr?.Error));

        // 3. Illegal pawn jump (3 squares)
        HttpResponseMessage illegalRes = await _client.PostAsJsonAsync(
            $"/api/games/{created.GameId}/move",
            new MoveRequest(4, 1, 4, 4));
        Assert.Equal(HttpStatusCode.BadRequest, illegalRes.StatusCode);
        ErrorResponse? illegalErr = await illegalRes.Content.ReadFromJsonAsync<ErrorResponse>();
        Assert.False(string.IsNullOrWhiteSpace(illegalErr?.Error));

        // 4. Out of range coordinate
        HttpResponseMessage rangeRes = await _client.PostAsJsonAsync(
            $"/api/games/{created.GameId}/move",
            new MoveRequest(-1, 0, 0, 0));
        Assert.Equal(HttpStatusCode.BadRequest, rangeRes.StatusCode);

        // Board & turn must remain unchanged
        GameStateDto? current = await _client.GetFromJsonAsync<GameStateDto>($"/api/games/{created.GameId}");
        Assert.NotNull(current);
        Assert.Equal("White", current.CurrentTurn);
        Assert.Equal("Pawn", current.Board[1][4]?.Kind);
        Assert.Null(current.Board[4][4]);
    }

    [Fact]
    public async Task Resign_DeterminesWinnerAndBlocksFurtherActions()
    {
        GameStateDto created = await CreateGameAsync();

        // White moves first, then Black resigns -> White wins
        HttpResponseMessage moveRes = await _client.PostAsJsonAsync(
            $"/api/games/{created.GameId}/move",
            new MoveRequest(4, 1, 4, 3));
        Assert.Equal(HttpStatusCode.OK, moveRes.StatusCode);

        HttpResponseMessage resignRes = await _client.PostAsync(
            $"/api/games/{created.GameId}/resign",
            content: null);
        Assert.Equal(HttpStatusCode.OK, resignRes.StatusCode);

        GameStateDto? resignedState = await resignRes.Content.ReadFromJsonAsync<GameStateDto>();
        Assert.NotNull(resignedState);
        Assert.True(resignedState.IsGameOver);
        Assert.Equal("Black", resignedState.ResignedBy);
        Assert.Equal("White", resignedState.Winner);

        // Further move after game over is rejected
        HttpResponseMessage afterEndMove = await _client.PostAsJsonAsync(
            $"/api/games/{created.GameId}/move",
            new MoveRequest(4, 6, 4, 5));
        Assert.Equal(HttpStatusCode.BadRequest, afterEndMove.StatusCode);

        // Further resign after game over is rejected
        HttpResponseMessage afterEndResign = await _client.PostAsync(
            $"/api/games/{created.GameId}/resign",
            content: null);
        Assert.Equal(HttpStatusCode.BadRequest, afterEndResign.StatusCode);
    }

    [Fact]
    public async Task UnknownGameId_Returns404()
    {
        HttpResponseMessage getRes = await _client.GetAsync("/api/games/does-not-exist");
        Assert.Equal(HttpStatusCode.NotFound, getRes.StatusCode);

        HttpResponseMessage moveRes = await _client.PostAsJsonAsync(
            "/api/games/does-not-exist/move",
            new MoveRequest(4, 1, 4, 3));
        Assert.Equal(HttpStatusCode.NotFound, moveRes.StatusCode);

        HttpResponseMessage resignRes = await _client.PostAsync("/api/games/does-not-exist/resign", content: null);
        Assert.Equal(HttpStatusCode.NotFound, resignRes.StatusCode);
    }

    private async Task<GameStateDto> CreateGameAsync()
    {
        HttpResponseMessage res = await _client.PostAsync("/api/games", content: null);
        res.EnsureSuccessStatusCode();
        GameStateDto? dto = await res.Content.ReadFromJsonAsync<GameStateDto>();
        Assert.NotNull(dto);
        return dto;
    }
}

public sealed class GameManagerEvictionTests
{
    [Fact]
    public void CreateGame_EvictsLeastRecentlyUsedGame_WhenMaxGamesExceeded()
    {
        var manager = new GameManager(maxGames: 2);

        GameStateDto game1 = manager.CreateGame();
        GameStateDto game2 = manager.CreateGame();
        Assert.Equal(2, manager.ActiveGameCount);

        // Touch game1 via GetGame so game2 becomes the least recently used.
        Assert.NotNull(manager.GetGame(game1.GameId));

        GameStateDto game3 = manager.CreateGame();
        Assert.Equal(2, manager.ActiveGameCount);
        Assert.Null(manager.GetGame(game2.GameId));
        Assert.NotNull(manager.GetGame(game1.GameId));
        Assert.NotNull(manager.GetGame(game3.GameId));

        // Touch game1 via MakeMove so game3 becomes the least recently used.
        OperationResult moveResult = manager.MakeMove(game1.GameId, new MoveRequest(4, 1, 4, 3));
        Assert.True(moveResult.Succeeded);

        GameStateDto game4 = manager.CreateGame();
        Assert.Equal(2, manager.ActiveGameCount);
        Assert.Null(manager.GetGame(game3.GameId));
        Assert.NotNull(manager.GetGame(game1.GameId));
        Assert.NotNull(manager.GetGame(game4.GameId));
    }

    [Fact]
    public void CreateGame_DefaultCapacity_EvictsOldestBeyond1000()
    {
        var manager = new GameManager();
        Assert.Equal(1000, manager.MaxGames);

        GameStateDto first = manager.CreateGame();
        GameStateDto second = manager.CreateGame();
        for (int i = 2; i < 1000; i++)
        {
            manager.CreateGame();
        }

        Assert.Equal(1000, manager.ActiveGameCount);

        GameStateDto overflow = manager.CreateGame();
        Assert.Equal(1000, manager.ActiveGameCount);
        Assert.Null(manager.GetGame(first.GameId));
        Assert.NotNull(manager.GetGame(second.GameId));
        Assert.NotNull(manager.GetGame(overflow.GameId));
    }
}
