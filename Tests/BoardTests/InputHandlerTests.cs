using Xunit;

/// <summary>
/// 入力の座標が、盤面の座標 (白の側から見て左下 a1 が原点) に正しく変換されることを確かめる。
/// </summary>
public class InputHandlerTests
{
    private static MoveInput ParseMove(string text)
    {
        var handler = new InputHandler();
        bool ok = handler.TryParseInput(text, out InputResult? result, out string error);
        Assert.True(ok, error);
        Assert.NotNull(result);
        Assert.Equal(InputType.Move, result!.Type);
        return result.Move!;
    }

    [Theory]
    [InlineData("a1h8", 0, 0, 7, 7)]
    [InlineData("h8a1", 7, 7, 0, 0)]
    [InlineData("e2e4", 4, 1, 4, 3)]
    [InlineData("E7E5", 4, 6, 4, 4)]
    public void Uci_ConvertsToBoardCoordinatesWithA1AsOrigin(string text, int fromX, int fromY, int toX, int toY)
    {
        MoveInput move = ParseMove(text);

        Assert.Equal(fromX, move.FromX);
        Assert.Equal(fromY, move.FromY);
        Assert.Equal(toX, move.ToX);
        Assert.Equal(toY, move.ToY);
    }

    [Fact]
    public void NumericInput_IsUsedAsBoardCoordinatesWithoutConversion()
    {
        MoveInput move = ParseMove("4 1 4 3");

        Assert.Equal(4, move.FromX);
        Assert.Equal(1, move.FromY);
        Assert.Equal(4, move.ToX);
        Assert.Equal(3, move.ToY);
    }

    [Fact]
    public void Uci_E2E4_IsLegalWhitePawnTwoStepOnInitialBoard()
    {
        Board board = new Board((kind, color) => new TestPiece(kind, color));
        board.Initialize();

        MoveInput move = ParseMove("e2e4");
        MoveCheck check = board.CanMove(
            new Square(move.FromX, move.FromY), new Square(move.ToX, move.ToY), PlayerColor.White);

        Assert.True(check.IsLegal);
        Assert.Equal(PlayerColor.White, board.PieceAt(new Square(move.FromX, move.FromY))!.Color);
        Assert.Equal(PieceKind.Pawn, board.KindAt(new Square(move.FromX, move.FromY)));
    }

    [Fact]
    public void Uci_E7E5_IsLegalBlackPawnTwoStepOnInitialBoard()
    {
        Board board = new Board((kind, color) => new TestPiece(kind, color));
        board.Initialize();

        MoveInput move = ParseMove("e7e5");
        MoveCheck check = board.CanMove(
            new Square(move.FromX, move.FromY), new Square(move.ToX, move.ToY), PlayerColor.Black);

        Assert.True(check.IsLegal);
        Assert.Equal(PlayerColor.Black, board.PieceAt(new Square(move.FromX, move.FromY))!.Color);
    }
}
