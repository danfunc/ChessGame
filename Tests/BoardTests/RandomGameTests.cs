using Xunit;

/// <summary>固定 seed のランダム対局で、毎手の不変条件を確かめる。</summary>
public class RandomGameTests
{
    private const int Games = 300;
    private const int MaxPlies = 200;
    // 全マスの CanMove 照合は重いので、この局数だけ毎手行う (全体を 10 秒程度に抑える)。
    private const int CrossCheckedGames = 20;

    [Fact]
    public void RandomGames_KeepInvariantsAfterEveryMove()
    {
        int checkmates = 0, stalemates = 0, capped = 0;

        Parallel.For(0, Games, seed =>
        {
            switch (Play(seed))
            {
                case GameStatus.Checkmate: Interlocked.Increment(ref checkmates); break;
                case GameStatus.Stalemate: Interlocked.Increment(ref stalemates); break;
                default: Interlocked.Increment(ref capped); break;
            }
        });

        Console.WriteLine($"random games: checkmate={checkmates} stalemate={stalemates} capped={capped}");
        Assert.Equal(Games, checkmates + stalemates + capped);
    }

    private static GameStatus Play(int seed)
    {
        var random = new Random(seed);
        var board = new Board((kind, color) => new TestPiece(kind, color));
        board.Initialize();
        PlayerColor turn = PlayerColor.White;
        int count = 32;
        GameStatus status = GameStatus.Ongoing;
        List<(Square From, ChessMove Move)> moves = CheckedMoves(board, turn, seed < CrossCheckedGames);

        for (int ply = 0; ply < MaxPlies && moves.Count > 0; ply++)
        {
            string context = $"seed={seed} ply={ply}";
            var (from, move) = moves[random.Next(moves.Count)];

            Piece? captured = board.CommitMove(from, move.To, move.Promote);

            Assert.True((move.Capture is null) == (captured is null), context);
            if (captured is not null) count--;
            Assert.False(board.IsInCheck(turn), context);
            turn = ChessRules.Opponent(turn);

            int pieces = 0, whiteKings = 0, blackKings = 0;
            for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
            {
                var square = new Square(x, y);
                var piece = (TestPiece?)board.PieceAt(square);
                Assert.Equal(piece?.Kind, board.KindAt(square));
                if (piece is null) continue;
                pieces++;
                if (piece.Kind != PieceKind.King) continue;
                if (piece.Color == PlayerColor.White) whiteKings++; else blackKings++;
            }
            Assert.Equal((count, 1, 1), (pieces, whiteKings, blackKings));

            moves = CheckedMoves(board, turn, seed < CrossCheckedGames);
            bool inCheck = board.IsInCheck(turn);
            Assert.Equal(moves.Count > 0, board.HasLegalMove(turn));
            status = Judge.Evaluate(board, turn);
            Assert.Equal((inCheck, moves.Count > 0) switch
            {
                (true, true) => GameStatus.Check,
                (false, true) => GameStatus.Ongoing,
                (true, false) => GameStatus.Checkmate,
                _ => GameStatus.Stalemate
            }, status);
        }
        return status;
    }

    // 合法手を返す。crossCheck なら、全マスの組で CanMove の答えが LegalMoves と一致することも確かめる。
    private static List<(Square, ChessMove)> CheckedMoves(Board board, PlayerColor turn, bool crossCheck)
    {
        var all = new List<(Square, ChessMove)>();
        for (int fy = 0; fy < 8; fy++)
        for (int fx = 0; fx < 8; fx++)
        {
            var from = new Square(fx, fy);
            bool own = board.PieceAt(from)?.Color == turn;
            var legal = own ? board.LegalMoves(from) : Array.Empty<ChessMove>();
            all.AddRange(legal.Select(m => (from, m)));
            if (!crossCheck) continue;
            var targets = legal.Select(m => m.To).ToHashSet();

            for (int ty = 0; ty < 8; ty++)
            for (int tx = 0; tx < 8; tx++)
            {
                var to = new Square(tx, ty);
                bool expected = targets.Contains(to);
                if (board.CanMove(from, to, turn).IsLegal != expected)
                    Assert.Fail($"CanMove({fx},{fy} -> {tx},{ty}) != {expected}");
            }
        }
        return all;
    }
}
