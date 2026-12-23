using Xunit;

/// <summary><see cref="Board"/> が持つ駒オブジェクトと判定用の状態がずれないことを確かめる。</summary>
public class BoardConsistencyTests
{
    private static Board CreateBoard() => new Board((kind, color) => new TestPiece(kind, color));

    [Theory]
    [InlineData(PieceKind.King)]
    [InlineData(PieceKind.Pawn)]
    [InlineData((PieceKind)99)]
    public void CommitMove_InvalidPromotionKind_ThrowsAndLeavesBoardUnchanged(PieceKind requested)
    {
        Board board = CreateBoard();
        board.Initialize();
        board.CommitMove(new Square(0, 6), new Square(1, 5));
        board.CommitMove(new Square(0, 1), new Square(0, 6)); // 白のポーンを a7 へ
        Piece? pawn = board.PieceAt(new Square(0, 6));
        Piece? target = board.PieceAt(new Square(1, 7));

        Assert.Throws<ArgumentOutOfRangeException>(
            () => board.CommitMove(new Square(0, 6), new Square(1, 7), requested));

        Assert.Same(pawn, board.PieceAt(new Square(0, 6)));
        Assert.Equal(PieceKind.Pawn, board.KindAt(new Square(0, 6)));
        Assert.Same(target, board.PieceAt(new Square(1, 7)));
        Assert.Equal(PieceKind.Knight, board.KindAt(new Square(1, 7)));
    }

    [Fact]
    public void CommitMove_RandomLegalGames_KeepPiecesAndStatesInSync()
    {
        for (int seed = 0; seed < 50; seed++)
        {
            var random = new Random(seed);
            Board board = CreateBoard();
            board.Initialize();
            PlayerColor turn = PlayerColor.White;

            for (int ply = 0; ply < 200; ply++)
            {
                var moves = new List<(Square From, ChessMove Move)>();
                for (int y = 0; y < 8; y++)
                for (int x = 0; x < 8; x++)
                {
                    var from = new Square(x, y);
                    if (board.PieceAt(from)?.Color == turn)
                        moves.AddRange(board.LegalMoves(from).Select(m => (from, m)));
                }
                if (moves.Count == 0) break;

                var (source, move) = moves[random.Next(moves.Count)];
                board.CommitMove(source, move.To, move.Promote);
                turn = ChessRules.Opponent(turn);

                for (int y = 0; y < 8; y++)
                for (int x = 0; x < 8; x++)
                {
                    var square = new Square(x, y);
                    var piece = (TestPiece?)board.PieceAt(square);
                    Assert.Equal(piece?.Kind, board.KindAt(square));
                    if (piece is not null)
                        Assert.Equal((x, y), (piece.X, piece.Y));
                }
            }
        }
    }
}
