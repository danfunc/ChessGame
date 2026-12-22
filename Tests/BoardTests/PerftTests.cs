using Xunit;

/// <summary>合法手の総数を、既知の perft の値と突き合わせる。</summary>
public class PerftTests
{
    private const string Initial = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq -";
    private const string Kiwipete = "r3k2r/p1ppqpb1/bn2pnp1/3PN3/1p2P3/2N2Q1p/PPPBBPPP/R3K2R w KQkq -";
    private const string Position3 = "8/2p5/3p4/KP5r/1R3p1k/8/4P1P1/8 w - -";
    private const string Position4 = "r3k2r/Pppp1ppp/1b3nbN/nP6/BBP1P3/q4N2/Pp1P2PP/R2Q1RK1 w kq -";
    private const string Position5 = "rnbq1k1r/pp1Pbppp/2p5/8/2B5/8/PPP1NnPP/RNBQK2R w KQ -";

    [Theory]
    [InlineData(Initial, 1, 20)]
    [InlineData(Initial, 2, 400)]
    [InlineData(Initial, 3, 8902)]
    [InlineData(Kiwipete, 1, 48)]
    [InlineData(Kiwipete, 2, 2039)]
    [InlineData(Position3, 1, 14)]
    [InlineData(Position3, 2, 191)]
    [InlineData(Position3, 3, 2812)]
    [InlineData(Position4, 1, 6)]
    [InlineData(Position4, 2, 264)]
    [InlineData(Position4, 3, 9467)]
    [InlineData(Position5, 1, 44)]
    [InlineData(Position5, 2, 1486)]
    [InlineData(Position5, 3, 62379)]
    public void Perft_MatchesKnownNodeCounts(string fen, int depth, long expected)
    {
        var (board, turn) = Parse(fen);

        Assert.Equal(expected, Perft(board, turn, null, depth));
    }

    private static long Perft(PieceState?[,] board, PlayerColor turn, LastMove? last, int depth)
    {
        if (depth == 0) return 1;
        long nodes = 0;
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
        {
            if (board[y, x]?.Color != turn) continue;
            var from = new Square(x, y);
            foreach (ChessMove move in ChessRules.GetMoveArea(board, from, last))
            {
                var next = (PieceState?[,])board.Clone();
                LastMove made = ChessRules.Apply(next, from, move);
                nodes += Perft(next, ChessRules.Opponent(turn), made, depth - 1);
            }
        }
        return nodes;
    }

    // 上の局面に必要な分だけの FEN 読み込み。アンパッサン欄は "-" のみ扱う。
    private static (PieceState?[,], PlayerColor) Parse(string fen)
    {
        string[] parts = fen.Split(' ');
        string[] ranks = parts[0].Split('/');
        var board = new PieceState?[8, 8];
        for (int row = 0; row < 8; row++)
        {
            int x = 0, y = 7 - row;
            foreach (char c in ranks[row])
            {
                if (char.IsDigit(c)) { x += c - '0'; continue; }
                PlayerColor color = char.IsUpper(c) ? PlayerColor.White : PlayerColor.Black;
                PieceKind kind = char.ToLower(c) switch
                {
                    'k' => PieceKind.King,
                    'q' => PieceKind.Queen,
                    'r' => PieceKind.Rook,
                    'b' => PieceKind.Bishop,
                    'n' => PieceKind.Knight,
                    _ => PieceKind.Pawn
                };
                // キャスリング権のない駒は「移動済み」として置く。
                string rights = color == PlayerColor.White ? "KQ" : "kq";
                int home = color == PlayerColor.White ? 0 : 7;
                bool moved = kind switch
                {
                    PieceKind.King => !parts[2].Any(rights.Contains),
                    PieceKind.Rook => !(y == home
                        && (x == 7 && parts[2].Contains(rights[0]) || x == 0 && parts[2].Contains(rights[1]))),
                    _ => false
                };
                board[y, x++] = new PieceState(kind, color, moved);
            }
        }
        return (board, parts[1] == "w" ? PlayerColor.White : PlayerColor.Black);
    }
}
