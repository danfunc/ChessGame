using Xunit;

[Collection("Console")]
public class InputHandlerTests
{
    [Theory]
    [InlineData("a1", 0, 0)]
    [InlineData("h8", 7, 7)]
    [InlineData("e2", 4, 1)]
    [InlineData(" E7 ", 4, 6)]
    public void Coordinate_ExposesSourceWithA1AsOrigin(string text, int x, int y)
    {
        var handler = new InputHandler();
        Assert.True(handler.TryParseInput(text, out var result, out var error), error);
        Assert.Equal(InputType.Source, result!.Type);
        Assert.Equal(new Square(x, y), result.From);
        Assert.Null(result.Move);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("a0")]
    [InlineData("a9")]
    [InlineData("i1")]
    [InlineData("z8")]
    [InlineData("11")]
    [InlineData("e")]
    [InlineData("e22")]
    [InlineData("e 2")]
    [InlineData("e2e4")]
    [InlineData("4 1 4 3")]
    [InlineData("e7e8q")]
    public void InvalidCoordinate_ReturnsErrorWithoutResult(string text)
    {
        Assert.False(new InputHandler().TryParseInput(text, out var result, out var error));
        Assert.Null(result);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Theory]
    [InlineData("q", InputType.Quit)]
    [InlineData(" QUIT ", InputType.Quit)]
    [InlineData("help", InputType.Help)]
    [InlineData("undo", InputType.Undo)]
    [InlineData("", InputType.Quit)] // EOF
    public void CommandsAndEof_WorkAtBothStages(string text, InputType expected)
    {
        WithConsole(text.Length == 0 ? "" : text + "\n", () =>
        {
            InputResult result = new InputHandler().ReadInput(PlayerColor.White);
            Assert.Equal(expected, result.Type);
            Assert.Null(result.From);
            Assert.Null(result.Move);
        });
        WithConsole(text.Length == 0 ? "" : text + "\n", () =>
        {
            InputResult result = new InputHandler().ReadDestination(PlayerColor.White, new Square(4, 1));
            Assert.Equal(expected, result.Type);
            Assert.Null(result.Move);
        });
    }

    [Fact]
    public void SourceRead_RetriesInvalidInputAndLeavesDestinationUnread()
    {
        string output = WithConsole("e2e4\ni2\ne2\ne4\n", () =>
        {
            InputResult result = new InputHandler().ReadInput(PlayerColor.White);
            Assert.Equal(new Square(4, 1), result.From);
            Assert.Equal("e4", Console.ReadLine());
        });
        Assert.Contains("入力エラー", output);
        Assert.DoesNotContain("の移動先", output);
    }

    [Fact]
    public void DestinationRead_RetriesInvalidAndSameSquareWithoutLosingSource()
    {
        string output = WithConsole("i9\ne2\nE4\n", () =>
        {
            InputResult result = new InputHandler().ReadDestination(PlayerColor.White, new Square(4, 1));
            Assert.Equal(InputType.Move, result.Type);
            Assert.Equal(new Square(4, 1), result.From);
            Assert.Equal(4, result.Move!.FromX);
            Assert.Equal(1, result.Move.FromY);
            Assert.Equal(4, result.Move.ToX);
            Assert.Equal(3, result.Move.ToY);
        });
        Assert.Contains("移動元と移動先は異なる座標", output);
    }

    [Theory]
    [InlineData("e2", "e4", PlayerColor.White, true)]
    [InlineData("e7", "e5", PlayerColor.Black, true)]
    [InlineData("e2", "e5", PlayerColor.White, false)]
    public void TwoStages_UseExistingMoveValidation(string source, string destination, PlayerColor player, bool legal)
    {
        Board board = new Board((kind, color) => new TestPiece(kind, color));
        board.Initialize();
        WithConsole(source + "\n" + destination + "\n", () =>
        {
            var handler = new InputHandler();
            Square from = handler.ReadInput(player).From!.Value;
            Piece piece = board.PieceAt(from)!;
            // 選択可否の判定は呼び出し側の担当。既存の盤面参照APIで確認する。
            Assert.NotNull(piece);
            Assert.Equal(player, piece.Color);
            MoveInput move = handler.ReadDestination(player, from).Move!;
            Square to = new Square(move.ToX, move.ToY);
            Assert.Equal(legal, board.CanMove(from, to, player).IsLegal);
            if (legal)
            {
                board.CommitMove(from, to);
                Assert.Null(board.PieceAt(from));
                Assert.Same(piece, board.PieceAt(to));
            }
            else
            {
                Assert.Same(piece, board.PieceAt(from));
                Assert.Null(board.PieceAt(to));
            }
        });
    }

    private static string WithConsole(string input, Action action)
    {
        TextReader originalIn = Console.In;
        TextWriter originalOut = Console.Out;
        using var reader = new StringReader(input);
        using var writer = new StringWriter();
        try
        {
            Console.SetIn(reader);
            Console.SetOut(writer);
            action();
            return writer.ToString();
        }
        finally
        {
            Console.SetIn(originalIn);
            Console.SetOut(originalOut);
        }
    }
}
