using Xunit;

/// <summary>終局判定と特殊ルールを、<see cref="Board"/> と <see cref="Judge"/> を通して確かめる。</summary>
public class SpecialRuleTests
{
    private static Square Sq(string name) => new(name[0] - 'a', name[1] - '1');

    /// <summary>
    /// 初期配置から <paramref name="keep"/> の駒だけを残し、指定順に To へ移した盤面を作る。
    /// From と To が同じ駒は一度も動かないので、キャスリングの権利が残る。
    /// 残りの駒は d1 の白クイーンで取り除く。クイーン自身を残さない場合は、最初に移動する駒に取らせる。
    /// </summary>
    private static Board Setup(params (string From, string To)[] keep)
    {
        var board = new Board((kind, color) => new TestPiece(kind, color));
        board.Initialize();

        Square sweeper = Sq("d1");
        var kept = keep.Select(k => Sq(k.From)).ToHashSet();
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
        {
            var square = new Square(x, y);
            if (square == sweeper || kept.Contains(square) || board.PieceAt(square) is null) continue;
            board.CommitMove(sweeper, square);
            sweeper = square;
        }

        bool removeSweeper = !kept.Contains(Sq("d1"));
        foreach (var (fromName, toName) in keep)
        {
            Square from = fromName == "d1" ? sweeper : Sq(fromName);
            Square to = Sq(toName);
            if (fromName == toName) continue;

            if (removeSweeper)
            {
                if (sweeper != to)
                {
                    Assert.Null(board.PieceAt(to));
                    board.CommitMove(sweeper, to);
                }
                removeSweeper = false;
            }
            else if (from != to)
            {
                Assert.Null(board.PieceAt(to));
            }
            if (from != to) board.CommitMove(from, to);
        }

        int count = 0;
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
            if (board.PieceAt(new Square(x, y)) is not null) count++;
        Assert.Equal(keep.Length, count);
        return board;
    }

    [Theory]
    [InlineData("c7", false, GameStatus.Stalemate)]
    [InlineData("b7", true, GameStatus.Checkmate)]
    public void Judge_NoLegalMove_IsStalemateOrCheckmateDependingOnCheck(
        string queen, bool inCheck, GameStatus expected)
    {
        Board board = Setup(("e1", "b6"), ("e8", "a8"), ("d1", queen));

        Assert.Equal(inCheck, board.IsInCheck(PlayerColor.Black));
        Assert.False(board.HasLegalMove(PlayerColor.Black));
        Assert.Equal(expected, Judge.Evaluate(board, PlayerColor.Black));
    }

    [Fact]
    public void Judge_PromotionMove_CanCheckmate()
    {
        Board board = Setup(("a2", "b7"), ("e8", "g8"), ("e1", "e1"),
            ("f7", "f7"), ("g7", "g7"), ("h7", "h7"));
        Assert.Equal(GameStatus.Ongoing, Judge.Evaluate(board, PlayerColor.Black));

        Assert.True(board.CanMove(Sq("b7"), Sq("b8"), PlayerColor.White).IsLegal);
        board.CommitMove(Sq("b7"), Sq("b8"), PieceKind.Queen);

        Assert.Equal(PieceKind.Queen, board.KindAt(Sq("b8")));
        Assert.Equal(GameStatus.Checkmate, Judge.Evaluate(board, PlayerColor.Black));
    }

    [Theory]
    [InlineData(PieceKind.Queen, GameStatus.Ongoing)]
    [InlineData(PieceKind.Rook, GameStatus.Ongoing)]
    [InlineData(PieceKind.Bishop, GameStatus.Ongoing)]
    [InlineData(PieceKind.Knight, GameStatus.Check)]
    public void Judge_Promotion_OnlyKnightGivesCheck(PieceKind promotion, GameStatus expected)
    {
        Board board = Setup(("d2", "d7"), ("e8", "f7"), ("e1", "e1"));

        board.CommitMove(Sq("d7"), Sq("d8"), promotion);

        Assert.Equal(promotion, board.KindAt(Sq("d8")));
        Assert.Equal(expected, Judge.Evaluate(board, PlayerColor.Black));
    }

    // 白キング h4 を g7g5 で王手する。逃げ道は塞がっていて、f5 のポーンで g6 へ取る手だけが残る。
    private static Board EnPassantCheck()
    {
        Board board = Setup(("f2", "f5"), ("e1", "h4"), ("a8", "a3"), ("h7", "h5"),
            ("f7", "f6"), ("h8", "h8"), ("e8", "e8"), ("g7", "g7"));
        board.CommitMove(Sq("g7"), Sq("g5"));
        return board;
    }

    [Fact]
    public void Judge_OnlyEnPassantEscapesCheck_IsCheckAndCapturedPawnIsRemoved()
    {
        Board board = EnPassantCheck();

        Assert.Equal(GameStatus.Check, Judge.Evaluate(board, PlayerColor.White));
        var moves = new List<(Square, Square)>();
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
        {
            var from = new Square(x, y);
            if (board.PieceAt(from)?.Color == PlayerColor.White)
                moves.AddRange(board.LegalMoves(from).Select(m => (from, m.To)));
        }
        Assert.Equal((Sq("f5"), Sq("g6")), Assert.Single(moves));
        Piece? passed = board.PieceAt(Sq("g5"));

        Piece? captured = board.CommitMove(Sq("f5"), Sq("g6"));

        Assert.Same(passed, captured);
        Assert.Null(board.PieceAt(Sq("g5")));
        Assert.Null(board.KindAt(Sq("g5")));
        Assert.False(board.IsInCheck(PlayerColor.White));
    }

    [Fact]
    public void Judge_EnPassantWindowMissed_IsCheckmate()
    {
        Board board = EnPassantCheck();

        // 盤面は同じまま、直前の一手だけを g7g5 でなくする。
        board.CommitMove(Sq("a3"), Sq("a2"));
        board.CommitMove(Sq("a2"), Sq("a3"));

        Assert.False(board.CanMove(Sq("f5"), Sq("g6"), PlayerColor.White).IsLegal);
        Assert.Equal(GameStatus.Checkmate, Judge.Evaluate(board, PlayerColor.White));
    }

    [Theory]
    [InlineData("h5", false)]
    [InlineData("h4", true)]
    public void CanMove_EnPassantExposingKingAlongRank_IsIllegal(string rook, bool legal)
    {
        Board board = Setup(("b2", "b5"), ("e1", "a5"), ("h8", rook), ("e8", "e8"), ("c7", "c7"));
        board.CommitMove(Sq("c7"), Sq("c5"));
        Assert.False(board.IsInCheck(PlayerColor.White));

        Assert.Equal(legal, board.CanMove(Sq("b5"), Sq("c6"), PlayerColor.White).IsLegal);
        Assert.True(board.CanMove(Sq("b5"), Sq("b6"), PlayerColor.White).IsLegal);
    }

    [Theory]
    [InlineData("f5", false, true)]  // キングサイドの通過マス f1 が攻撃されている
    [InlineData("e5", false, false)] // 王手中
    [InlineData("b5", true, true)]   // b1 だけが攻撃されている
    public void CanMove_CastlingUnderAttack(string attacker, bool kingSide, bool queenSide)
    {
        Board board = Setup(("a8", attacker), ("e1", "e1"), ("a1", "a1"), ("h1", "h1"), ("e8", "e8"));

        Assert.Equal(kingSide, board.CanMove(Sq("e1"), Sq("g1"), PlayerColor.White).IsLegal);
        Assert.Equal(queenSide, board.CanMove(Sq("e1"), Sq("c1"), PlayerColor.White).IsLegal);
    }

    [Fact]
    public void CanMove_CastlingWithReplacementRookAfterCapture_IsIllegal()
    {
        Board board = Setup(("h8", "h5"), ("e1", "e1"), ("a1", "a1"), ("h1", "h1"), ("e8", "e8"));
        Assert.True(board.CanMove(Sq("e1"), Sq("g1"), PlayerColor.White).IsLegal);

        board.CommitMove(Sq("h5"), Sq("h1")); // 黒が h1 のルークを取る
        board.CommitMove(Sq("a1"), Sq("a2"));
        board.CommitMove(Sq("h1"), Sq("h8"));
        board.CommitMove(Sq("a2"), Sq("h2"));
        board.CommitMove(Sq("h2"), Sq("h1")); // 別の白ルークが h1 に来る

        Assert.Equal(PieceKind.Rook, board.KindAt(Sq("h1")));
        Assert.Equal(PlayerColor.White, board.PieceAt(Sq("h1"))!.Color);
        Assert.False(board.IsInCheck(PlayerColor.White));
        Assert.False(board.CanMove(Sq("e1"), Sq("g1"), PlayerColor.White).IsLegal);
    }
}
