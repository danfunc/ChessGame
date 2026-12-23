using Xunit;

public class BoardTests
{
    private static readonly PieceKind[] ExpectedBackRank =
    {
        PieceKind.Rook,
        PieceKind.Knight,
        PieceKind.Bishop,
        PieceKind.Queen,
        PieceKind.King,
        PieceKind.Bishop,
        PieceKind.Knight,
        PieceKind.Rook,
    };

    private static Board CreateBoard() => new Board((kind, color) => new TestPiece(kind, color));

    [Fact]
    public void Initialize_PlacesAll32PiecesWithExpectedOrderColorKindCoordinatesAndEmptyMiddle()
    {
        Board board = CreateBoard();

        Piece?[,] returned = board.Initialize();

        int pieceCount = 0;
        for (int y = 0; y < 8; y++)
        {
            for (int x = 0; x < 8; x++)
            {
                var sq = new Square(x, y);
                Piece? piece = board.PieceAt(sq);
                Assert.Same(piece, returned[y, x]);

                if (y is >= 2 and <= 5)
                {
                    Assert.Null(piece);
                    Assert.Null(board.KindAt(sq));
                    continue;
                }

                Assert.NotNull(piece);
                pieceCount++;
                Assert.Equal(x, piece.X);
                Assert.Equal(y, piece.Y);

                PlayerColor expectedColor = y <= 1 ? PlayerColor.White : PlayerColor.Black;
                PieceKind expectedKind = (y == 1 || y == 6) ? PieceKind.Pawn : ExpectedBackRank[x];
                Assert.Equal(expectedColor, piece.Color);
                Assert.Equal(expectedKind, board.KindAt(sq));
            }
        }

        Assert.Equal(32, pieceCount);
    }

    [Fact]
    public void Initialize_WhenCalledAgainAfterMoves_RestoresInitialLayout()
    {
        Board board = CreateBoard();
        board.Initialize();

        board.CommitMove(new Square(4, 1), new Square(4, 3));
        board.CommitMove(new Square(0, 0), new Square(0, 5));
        Assert.Null(board.PieceAt(new Square(4, 1)));
        Assert.NotNull(board.PieceAt(new Square(4, 3)));
        Assert.NotNull(board.PieceAt(new Square(0, 5)));

        board.Initialize();

        Assert.NotNull(board.PieceAt(new Square(4, 1)));
        Assert.Equal(PieceKind.Pawn, board.KindAt(new Square(4, 1)));
        Assert.Equal(4, board.PieceAt(new Square(4, 1))!.X);
        Assert.Equal(1, board.PieceAt(new Square(4, 1))!.Y);
        Assert.Null(board.PieceAt(new Square(4, 3)));
        Assert.Null(board.PieceAt(new Square(0, 5)));
        Assert.Equal(PieceKind.Rook, board.KindAt(new Square(0, 0)));
    }

    [Fact]
    public void CanMove_FromEmptySquare_ReturnsIllegalAndNullTarget()
    {
        Board board = CreateBoard();
        board.Initialize();

        MoveCheck emptyToEmpty = board.CanMove(new Square(0, 2), new Square(0, 3), PlayerColor.White);
        MoveCheck emptyToOccupied = board.CanMove(new Square(0, 2), new Square(0, 1), PlayerColor.White);

        Assert.False(emptyToEmpty.IsLegal);
        Assert.Null(emptyToEmpty.Target);
        Assert.False(emptyToOccupied.IsLegal);
        Assert.Null(emptyToOccupied.Target);
    }

    [Fact]
    public void CanMove_WrongTurnPiece_ReturnsIllegalWithoutCallingGetMoveArea()
    {
        Board board = CreateBoard();
        board.Initialize();

        var blackPawnSquare = new Square(0, 6);
        var blackPawn = Assert.IsType<TestPiece>(board.PieceAt(blackPawnSquare));

        MoveCheck result = board.CanMove(blackPawnSquare, new Square(0, 5), PlayerColor.White);

        Assert.False(result.IsLegal);
        Assert.Null(result.Target);
        Assert.Equal(0, blackPawn.GetMoveAreaCalls);
    }

    [Fact]
    public void CanMove_ToSquareOccupiedByOwnPiece_ReturnsIllegalWithTarget()
    {
        Board board = CreateBoard();
        board.Initialize();

        Piece? ownPawn = board.PieceAt(new Square(0, 1));
        MoveCheck result = board.CanMove(new Square(0, 0), new Square(0, 1), PlayerColor.White);

        Assert.False(result.IsLegal);
        Assert.Same(ownPawn, result.Target);
    }

    [Fact]
    public void CanMove_BlockedSlidingPieces_AreIllegal()
    {
        Board board = CreateBoard();
        board.Initialize();

        MoveCheck rookBlocked = board.CanMove(new Square(0, 0), new Square(0, 3), PlayerColor.White);
        MoveCheck bishopBlocked = board.CanMove(new Square(2, 0), new Square(4, 2), PlayerColor.White);
        MoveCheck queenVerticalBlocked = board.CanMove(new Square(3, 0), new Square(3, 3), PlayerColor.White);
        MoveCheck queenDiagonalBlocked = board.CanMove(new Square(3, 0), new Square(5, 2), PlayerColor.White);

        Assert.False(rookBlocked.IsLegal);
        Assert.False(bishopBlocked.IsLegal);
        Assert.False(queenVerticalBlocked.IsLegal);
        Assert.False(queenDiagonalBlocked.IsLegal);
    }

    [Fact]
    public void CanMove_UnblockedSlidingPieces_BecomeLegalAfterClearingPath()
    {
        Board board = CreateBoard();
        board.Initialize();

        board.CommitMove(new Square(0, 1), new Square(0, 3));
        board.CommitMove(new Square(3, 1), new Square(3, 3));

        MoveCheck rookClear = board.CanMove(new Square(0, 0), new Square(0, 2), PlayerColor.White);
        MoveCheck bishopClear = board.CanMove(new Square(2, 0), new Square(4, 2), PlayerColor.White);
        MoveCheck queenClear = board.CanMove(new Square(3, 0), new Square(3, 2), PlayerColor.White);

        Assert.True(rookClear.IsLegal);
        Assert.True(bishopClear.IsLegal);
        Assert.True(queenClear.IsLegal);
    }

    [Fact]
    public void CanMove_KnightCanJumpOverOccupiedSquares()
    {
        Board board = CreateBoard();
        board.Initialize();

        MoveCheck rightJump = board.CanMove(new Square(1, 0), new Square(2, 2), PlayerColor.White);
        MoveCheck leftJump = board.CanMove(new Square(1, 0), new Square(0, 2), PlayerColor.White);

        Assert.True(rightJump.IsLegal);
        Assert.Null(rightJump.Target);
        Assert.True(leftJump.IsLegal);
        Assert.Null(leftJump.Target);
    }

    [Fact]
    public void CanMove_PawnForwardAndBlockedRules()
    {
        Board board = CreateBoard();
        board.Initialize();

        MoveCheck initialTwoStep = board.CanMove(new Square(4, 1), new Square(4, 3), PlayerColor.White);
        Assert.True(initialTwoStep.IsLegal);

        // Place an enemy piece directly in front of the white pawn at (4, 2).
        board.CommitMove(new Square(0, 6), new Square(4, 2));
        Piece? blocker = board.PieceAt(new Square(4, 2));

        MoveCheck oneStepIntoEnemy = board.CanMove(new Square(4, 1), new Square(4, 2), PlayerColor.White);
        MoveCheck twoStepOverBlocker = board.CanMove(new Square(4, 1), new Square(4, 3), PlayerColor.White);

        Assert.False(oneStepIntoEnemy.IsLegal);
        Assert.Same(blocker, oneStepIntoEnemy.Target);
        Assert.False(twoStepOverBlocker.IsLegal);
        Assert.Null(twoStepOverBlocker.Target);
    }

    [Fact]
    public void CanMove_PawnDiagonalCaptureRules_WhiteAndBlack()
    {
        Board board = CreateBoard();
        board.Initialize();

        // White pawn diagonal to empty square is illegal.
        MoveCheck whiteDiagEmpty = board.CanMove(new Square(4, 1), new Square(3, 2), PlayerColor.White);
        Assert.False(whiteDiagEmpty.IsLegal);
        Assert.Null(whiteDiagEmpty.Target);

        // White pawn diagonal to own piece is illegal.
        board.CommitMove(new Square(1, 0), new Square(3, 2));
        Piece? ownKnight = board.PieceAt(new Square(3, 2));
        MoveCheck whiteDiagOwn = board.CanMove(new Square(4, 1), new Square(3, 2), PlayerColor.White);
        Assert.False(whiteDiagOwn.IsLegal);
        Assert.Same(ownKnight, whiteDiagOwn.Target);

        // White pawn diagonal to enemy piece is legal.
        board.CommitMove(new Square(5, 6), new Square(5, 2));
        Piece? enemyPawn = board.PieceAt(new Square(5, 2));
        MoveCheck whiteDiagEnemy = board.CanMove(new Square(4, 1), new Square(5, 2), PlayerColor.White);
        Assert.True(whiteDiagEnemy.IsLegal);
        Assert.Same(enemyPawn, whiteDiagEnemy.Target);

        // Black pawn diagonal capture (-y direction) to enemy piece is legal.
        board.CommitMove(new Square(3, 1), new Square(3, 5));
        Piece? whitePawnTarget = board.PieceAt(new Square(3, 5));
        MoveCheck blackDiagEnemy = board.CanMove(new Square(4, 6), new Square(3, 5), PlayerColor.Black);
        Assert.True(blackDiagEnemy.IsLegal);
        Assert.Same(whitePawnTarget, blackDiagEnemy.Target);
    }

    [Fact]
    public void CanMove_DoesNotMutateBoardOrPieceCoordinates()
    {
        Board board = CreateBoard();
        board.Initialize();

        var snapshotPieces = new Piece?[8, 8];
        var snapshotKinds = new PieceKind?[8, 8];
        for (int y = 0; y < 8; y++)
        {
            for (int x = 0; x < 8; x++)
            {
                var sq = new Square(x, y);
                snapshotPieces[y, x] = board.PieceAt(sq);
                snapshotKinds[y, x] = board.KindAt(sq);
            }
        }

        Assert.True(board.CanMove(new Square(4, 1), new Square(4, 3), PlayerColor.White).IsLegal);
        Assert.False(board.CanMove(new Square(0, 0), new Square(0, 3), PlayerColor.White).IsLegal);
        Assert.False(board.CanMove(new Square(4, 1), new Square(4, 1), PlayerColor.White).IsLegal);

        for (int y = 0; y < 8; y++)
        {
            for (int x = 0; x < 8; x++)
            {
                var sq = new Square(x, y);
                Piece? current = board.PieceAt(sq);
                Assert.Same(snapshotPieces[y, x], current);
                Assert.Equal(snapshotKinds[y, x], board.KindAt(sq));
                if (current is not null)
                {
                    Assert.Equal(x, current.X);
                    Assert.Equal(y, current.Y);
                }
            }
        }
    }

    [Fact]
    public void CommitMove_UpdatesSquaresAndCoordinatesReturnsCapturedOrNullAndThrowsOnEmptySource()
    {
        Board board = CreateBoard();
        board.Initialize();

        Piece? whitePawn = board.PieceAt(new Square(4, 1));
        Piece? moveToEmpty = board.CommitMove(new Square(4, 1), new Square(4, 3));

        Assert.Null(moveToEmpty);
        Assert.Null(board.PieceAt(new Square(4, 1)));
        Assert.Null(board.KindAt(new Square(4, 1)));
        Assert.Same(whitePawn, board.PieceAt(new Square(4, 3)));
        Assert.Equal(PieceKind.Pawn, board.KindAt(new Square(4, 3)));
        Assert.Equal(4, whitePawn!.X);
        Assert.Equal(3, whitePawn.Y);

        Piece? blackPawn = board.PieceAt(new Square(4, 6));
        Piece? captured = board.CommitMove(new Square(4, 3), new Square(4, 6));

        Assert.Same(blackPawn, captured);
        Assert.Null(board.PieceAt(new Square(4, 3)));
        Assert.Same(whitePawn, board.PieceAt(new Square(4, 6)));
        Assert.Equal(4, whitePawn.X);
        Assert.Equal(6, whitePawn.Y);

        Assert.Throws<InvalidOperationException>(() => board.CommitMove(new Square(0, 2), new Square(0, 3)));
    }

    [Fact]
    public void CanMove_KingCannotBeCapturedButCheckingPieceCanBe()
    {
        Board board = CreateBoard();
        board.Initialize();

        board.CommitMove(new Square(3, 0), new Square(4, 6)); // Qd1xe7+

        Assert.True(board.IsInCheck(PlayerColor.Black));
        Assert.False(board.CanMove(new Square(4, 6), new Square(4, 7), PlayerColor.White).IsLegal);
        Assert.True(board.CanMove(new Square(4, 7), new Square(4, 6), PlayerColor.Black).IsLegal);
        Assert.False(board.CanMove(new Square(0, 6), new Square(0, 5), PlayerColor.Black).IsLegal);
    }

    [Fact]
    public void CanMove_PinnedPieceCannotExposeKing()
    {
        Board board = CreateBoard();
        board.Initialize();

        board.CommitMove(new Square(4, 1), new Square(4, 3)); // e4
        board.CommitMove(new Square(3, 6), new Square(3, 5)); // d6
        board.CommitMove(new Square(1, 7), new Square(2, 5)); // Nc6
        board.CommitMove(new Square(5, 0), new Square(1, 4)); // Bb5

        Assert.False(board.IsInCheck(PlayerColor.Black));
        Assert.False(board.CanMove(new Square(2, 5), new Square(4, 4), PlayerColor.Black).IsLegal);
        Assert.True(board.CanMove(new Square(2, 7), new Square(3, 6), PlayerColor.Black).IsLegal);
    }

    [Fact]
    public void CommitMove_Castling_MovesRookToo()
    {
        Board board = CreateBoard();
        board.Initialize();
        board.CommitMove(new Square(6, 0), new Square(5, 2)); // Nf3
        board.CommitMove(new Square(4, 1), new Square(4, 2)); // e3
        board.CommitMove(new Square(5, 0), new Square(4, 1)); // Be2
        Piece? rook = board.PieceAt(new Square(7, 0));

        Assert.True(board.CanMove(new Square(4, 0), new Square(6, 0), PlayerColor.White).IsLegal);
        board.CommitMove(new Square(4, 0), new Square(6, 0));

        Assert.Equal(PieceKind.King, board.KindAt(new Square(6, 0)));
        Assert.Same(rook, board.PieceAt(new Square(5, 0)));
        Assert.Equal(5, rook!.X);
        Assert.Null(board.PieceAt(new Square(7, 0)));
    }

    [Fact]
    public void CanMove_CastlingAfterKingMoved_IsIllegal()
    {
        Board board = CreateBoard();
        board.Initialize();
        board.CommitMove(new Square(6, 0), new Square(5, 2));
        board.CommitMove(new Square(4, 1), new Square(4, 2));
        board.CommitMove(new Square(5, 0), new Square(4, 1));
        board.CommitMove(new Square(4, 0), new Square(5, 0));
        board.CommitMove(new Square(5, 0), new Square(4, 0));

        Assert.False(board.CanMove(new Square(4, 0), new Square(6, 0), PlayerColor.White).IsLegal);
    }

    [Fact]
    public void CommitMove_EnPassant_RemovesPassedPawnOnlyRightAfterTwoStep()
    {
        Board board = CreateBoard();
        board.Initialize();
        board.CommitMove(new Square(4, 1), new Square(4, 3)); // e4
        board.CommitMove(new Square(0, 6), new Square(0, 5)); // a6
        board.CommitMove(new Square(4, 3), new Square(4, 4)); // e5
        board.CommitMove(new Square(3, 6), new Square(3, 4)); // d5
        Piece? passedPawn = board.PieceAt(new Square(3, 4));

        MoveCheck check = board.CanMove(new Square(4, 4), new Square(3, 5), PlayerColor.White);
        Assert.True(check.IsLegal);
        Assert.Null(check.Target);

        Piece? captured = board.CommitMove(new Square(4, 4), new Square(3, 5));

        Assert.Same(passedPawn, captured);
        Assert.Null(board.PieceAt(new Square(3, 4)));
        Assert.Equal(PieceKind.Pawn, board.KindAt(new Square(3, 5)));
    }

    [Fact]
    public void CanMove_EnPassantLater_IsIllegal()
    {
        Board board = CreateBoard();
        board.Initialize();
        board.CommitMove(new Square(4, 1), new Square(4, 3));
        board.CommitMove(new Square(0, 6), new Square(0, 5));
        board.CommitMove(new Square(4, 3), new Square(4, 4));
        board.CommitMove(new Square(3, 6), new Square(3, 4));
        board.CommitMove(new Square(7, 1), new Square(7, 2));
        board.CommitMove(new Square(0, 5), new Square(0, 4));

        Assert.False(board.CanMove(new Square(4, 4), new Square(3, 5), PlayerColor.White).IsLegal);
    }

    [Theory]
    [InlineData(null, PieceKind.Queen)]
    [InlineData(PieceKind.Knight, PieceKind.Knight)]
    public void CommitMove_PawnReachingLastRank_Promotes(PieceKind? requested, PieceKind expected)
    {
        Board board = CreateBoard();
        board.Initialize();
        board.CommitMove(new Square(0, 6), new Square(1, 5)); // 黒の a7 を b6 へ退ける
        board.CommitMove(new Square(0, 1), new Square(0, 6)); // 白のポーンを a7 へ
        Piece? pawn = board.PieceAt(new Square(0, 6));

        Piece? captured = board.CommitMove(new Square(0, 6), new Square(1, 7), requested);

        Assert.Equal(PieceKind.Knight, Assert.IsType<TestPiece>(captured).Kind);
        Assert.Equal(expected, board.KindAt(new Square(1, 7)));
        var promoted = Assert.IsType<TestPiece>(board.PieceAt(new Square(1, 7)));
        Assert.NotSame(pawn, promoted);
        Assert.Equal(expected, promoted.Kind);
        Assert.Equal(PlayerColor.White, promoted.Color);
        Assert.Equal((1, 7), (promoted.X, promoted.Y));
    }

    [Fact]
    public void Judge_FoolsMate_IsCheckmate()
    {
        Board board = CreateBoard();
        board.Initialize();
        board.CommitMove(new Square(5, 1), new Square(5, 2)); // f3
        board.CommitMove(new Square(4, 6), new Square(4, 4)); // e5
        board.CommitMove(new Square(6, 1), new Square(6, 3)); // g4
        Assert.Equal(GameStatus.Ongoing, Judge.Evaluate(board, PlayerColor.Black));

        board.CommitMove(new Square(3, 7), new Square(7, 3)); // Qh4#

        Assert.Equal(GameStatus.Checkmate, Judge.Evaluate(board, PlayerColor.White));
    }

    [Fact]
    public void SquareAndBoardConstructor_InvalidArguments_ThrowExpectedExceptions()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Square(-1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Square(8, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Square(0, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Square(0, 8));
        Assert.Throws<ArgumentNullException>(() => new Board(null!));
    }
}
