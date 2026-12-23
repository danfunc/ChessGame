using System.Net;
using System.Net.Http.Json;
using ChessGame.Web;
using Xunit;

namespace ChessGame.WebTests;

/// <summary>
/// ルールの判定が画面任せでなく、API の側で効いていることを確かめる。
/// </summary>
public sealed class ChessRulesApiTests : IClassFixture<ChessWebApiServerFixture>
{
    private readonly HttpClient _client;

    public ChessRulesApiTests(ChessWebApiServerFixture fixture)
    {
        _client = fixture.Client;
    }

    [Fact]
    public async Task MoveThatLeavesKingInCheck_IsRejected_AndStateIsUnchanged()
    {
        Match match = await StartAsync();
        GameStateDto state = await match.PlayAsync("e2e4", "f7f6", "d1h5");

        Assert.True(state.InCheck);
        Assert.Equal("Black", state.CurrentTurn);

        HttpResponseMessage rejected = await match.SendAsync("a7a6");
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        ErrorResponse? error = await rejected.Content.ReadFromJsonAsync<ErrorResponse>();
        Assert.Contains("王手", error!.Error);

        GameStateDto after = await match.GetAsync(PlayerColor.Black);
        Assert.Equal(3, after.MoveCount);
        Assert.Equal(new[] { new MoveRecord(6, 6, 6, 5) }, after.LegalMoves);

        GameStateDto blocked = await match.PlayAsync("g7g6");
        Assert.False(blocked.InCheck);
    }

    [Fact]
    public async Task PinnedPieceMove_IsRejected()
    {
        Match match = await StartAsync();
        await match.PlayAsync("e2e4", "e7e5", "d1h5");
        Assert.Equal(HttpStatusCode.BadRequest, (await match.SendAsync("f7f6")).StatusCode);
    }

    [Fact]
    public async Task Checkmate_EndsGame_AndNoMoveIsAcceptedAfterwards()
    {
        Match match = await StartAsync();
        GameStateDto state = await match.PlayAsync("f2f3", "e7e5", "g2g4", "d8h4");

        Assert.True(state.IsGameOver);
        Assert.True(state.InCheck);
        Assert.Equal("Checkmate", state.EndReason);
        Assert.Equal("Black", state.Winner);
        Assert.Empty(state.LegalMoves);
        Assert.Null(state.ClockRunningFor);
        Assert.Equal(HttpStatusCode.BadRequest, (await match.SendAsync("a2a3")).StatusCode);
    }

    [Fact]
    public async Task Stalemate_IsDraw()
    {
        Match match = await StartAsync();
        GameStateDto state = await match.PlayAsync(
            "e2e3", "a7a5", "d1h5", "a8a6", "h5a5", "h7h5", "h2h4", "a6h6", "a5c7", "f7f6",
            "c7d7", "e8f7", "d7b7", "d8d3", "b7b8", "d3h7", "b8c8", "f7g6", "c8e6");

        Assert.True(state.IsGameOver);
        Assert.True(state.IsDraw);
        Assert.False(state.InCheck);
        Assert.Null(state.Winner);
        Assert.Equal("Stalemate", state.EndReason);
    }

    [Fact]
    public async Task Castling_MovesRook()
    {
        Match match = await StartAsync();
        GameStateDto state = await match.PlayAsync("e2e4", "e7e5", "g1f3", "b8c6", "f1c4", "f8c5", "e1g1");
        Assert.Equal("King", state.Board[0][6]?.Kind);
        Assert.Equal("Rook", state.Board[0][5]?.Kind);
        Assert.Null(state.Board[0][7]);
    }

    [Fact]
    public async Task EnPassant_RemovesPassedPawn()
    {
        Match match = await StartAsync();
        GameStateDto state = await match.PlayAsync("e2e4", "a7a6", "e4e5", "d7d5", "e5d6");
        Assert.Equal("White", state.Board[5][3]?.Color);
        Assert.Null(state.Board[4][3]);
    }

    [Theory]
    [InlineData("Queen")]
    [InlineData("Rook")]
    [InlineData("Bishop")]
    [InlineData("Knight")]
    [InlineData(null)]
    public async Task Promotion_UsesChosenPiece_AndDefaultsToQueen(string? promotion)
    {
        Match match = await StartAsync();
        await match.PlayAsync("h2h4", "g7g5", "h4g5", "h7h6", "g5h6", "a7a6", "h6h7", "a6a5");

        GameStateDto before = await match.GetAsync(PlayerColor.White);
        Assert.Equal(
            new[] { "Bishop", "Knight", "Queen", "Rook" },
            before.LegalMoves.Where(m => m is { FromX: 7, FromY: 6, ToX: 6, ToY: 7 }).Select(m => m.Promotion).Order());

        foreach (string invalid in new[] { "King", "Pawn", "1", "queen" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await match.SendAsync("h7g8", invalid)).StatusCode);
        }

        HttpResponseMessage res = await match.SendAsync("h7g8", promotion);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        GameStateDto? state = await res.Content.ReadFromJsonAsync<GameStateDto>();
        Assert.Equal(promotion ?? "Queen", state!.Board[7][6]?.Kind);
        Assert.Equal(promotion ?? "Queen", state.LastMove?.Promotion);
    }

    [Fact]
    public async Task PromotionOnOrdinaryMove_IsRejected()
    {
        Match match = await StartAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await match.SendAsync("e2e4", "Queen")).StatusCode);
    }

    [Fact]
    public async Task LegalMoves_AreReturnedOnlyToThePlayerToMove()
    {
        Match match = await StartAsync();
        Assert.Equal(20, (await match.GetAsync(PlayerColor.White)).LegalMoves.Count);
        Assert.Empty((await match.GetAsync(PlayerColor.Black)).LegalMoves);
        Assert.Empty((await match.GetAsync(null)).LegalMoves);
    }

    [Theory]
    [InlineData("random")]
    [InlineData("db")]
    public async Task AiGame_PlaysLegallyToTheEnd(string opponent)
    {
        HttpResponseMessage created = await _client.PostAsJsonAsync("/api/games", new CreateGameRequest(opponent));
        CreateGameResponse? game = await created.Content.ReadFromJsonAsync<CreateGameResponse>();
        IReadOnlyList<MoveRecord> legal = game!.LegalMoves;
        var random = new Random(1);

        for (int i = 0; i < 100; i++)
        {
            MoveRecord m = legal[random.Next(legal.Count)];
            HttpResponseMessage res = await SendMoveAsync(
                _client, game.GameId, game.SeatToken, new MoveRequest(m.FromX, m.FromY, m.ToX, m.ToY, m.Promotion));
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            GameStateDto? state = await res.Content.ReadFromJsonAsync<GameStateDto>();

            Assert.Equal(2, state!.Board.SelectMany(row => row).Count(p => p?.Kind == "King"));
            if (state.IsGameOver)
            {
                Assert.Contains(state.EndReason, new[] { "Checkmate", "Stalemate" });
                return;
            }

            Assert.Equal("White", state.CurrentTurn);
            legal = state.LegalMoves;
            Assert.NotEmpty(legal);
        }
    }

    private async Task<Match> StartAsync()
    {
        HttpResponseMessage created = await _client.PostAsJsonAsync("/api/games", new CreateGameRequest("human"));
        CreateGameResponse? white = await created.Content.ReadFromJsonAsync<CreateGameResponse>();
        HttpResponseMessage joined = await _client.PostAsJsonAsync(
            $"/api/games/{white!.GameId}/join", new JoinGameRequest(white.InviteCode));
        JoinGameResponse? black = await joined.Content.ReadFromJsonAsync<JoinGameResponse>();
        return new Match(_client, white.GameId, white.SeatToken, black!.SeatToken);
    }

    private static Task<HttpResponseMessage> SendMoveAsync(HttpClient client, string gameId, string seat, MoveRequest move)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, $"/api/games/{gameId}/move")
        {
            Content = JsonContent.Create(move)
        };
        req.Headers.Add(ChessGameWebApp.SeatTokenHeader, seat);
        return client.SendAsync(req);
    }

    private sealed class Match(HttpClient client, string gameId, string whiteSeat, string blackSeat)
    {
        private int _ply;

        /// <summary>手番の側として "e2e4" の形の手を送る。通ったときだけ手番が進む。</summary>
        public async Task<HttpResponseMessage> SendAsync(string move, string? promotion = null)
        {
            HttpResponseMessage res = await SendMoveAsync(
                client,
                gameId,
                _ply % 2 == 0 ? whiteSeat : blackSeat,
                new MoveRequest(move[0] - 'a', move[1] - '1', move[2] - 'a', move[3] - '1', promotion));
            if (res.IsSuccessStatusCode)
            {
                _ply++;
            }

            return res;
        }

        public async Task<GameStateDto> PlayAsync(params string[] moves)
        {
            GameStateDto? state = null;
            foreach (string move in moves)
            {
                HttpResponseMessage res = await SendAsync(move);
                Assert.True(res.IsSuccessStatusCode, $"{move}: {await res.Content.ReadAsStringAsync()}");
                state = await res.Content.ReadFromJsonAsync<GameStateDto>();
            }

            return state!;
        }

        public async Task<GameStateDto> GetAsync(PlayerColor? seat)
        {
            var req = new HttpRequestMessage(HttpMethod.Get, $"/api/games/{gameId}");
            if (seat is not null)
            {
                req.Headers.Add(ChessGameWebApp.SeatTokenHeader, seat == PlayerColor.White ? whiteSeat : blackSeat);
            }

            HttpResponseMessage res = await client.SendAsync(req);
            return (await res.Content.ReadFromJsonAsync<GameStateDto>())!;
        }
    }
}
