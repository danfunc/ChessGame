using Xunit;

/// <summary>
/// 表示が視点の側の駒を画面の下に描くこと (盤面を 180 度回すこと) を確かめる。
/// Console を差し替えるので、他のテストと並行に走らないようにまとめておく。
/// </summary>
[Collection("Console")]
public class DisplayTests
{
    private static string[] Render(Board board, PlayerColor viewpoint)
    {
        TextWriter original = Console.Out;
        using var writer = new StringWriter();
        try
        {
            Console.SetOut(writer);
            Display.DisplayBoard(board, viewpoint);
        }
        finally
        {
            Console.SetOut(original);
        }

        return writer.ToString()
            .Split('\n')
            .Select(line => line.TrimEnd('\r', ' '))
            .Where(line => line.Length > 0)
            .ToArray();
    }

    private static Board CreateInitializedBoard()
    {
        Board board = new Board((kind, color) => new TestPiece(kind, color));
        board.Initialize();
        return board;
    }

    [Fact]
    public void WhiteViewpoint_PutsWhiteAtBottomWithA1BottomLeft()
    {
        string[] lines = Render(CreateInitializedBoard(), PlayerColor.White);

        Assert.Equal(new[]
        {
            "  a b c d e f g h",
            "8 r n b q k b n r",
            "7 p p p p p p p p",
            "6 . . . . . . . .",
            "5 . . . . . . . .",
            "4 . . . . . . . .",
            "3 . . . . . . . .",
            "2 P P P P P P P P",
            "1 R N B Q K B N R",
        }, lines);
    }

    [Fact]
    public void BlackViewpoint_RotatesBoard180DegreesPuttingBlackAtBottom()
    {
        string[] lines = Render(CreateInitializedBoard(), PlayerColor.Black);

        Assert.Equal(new[]
        {
            "  h g f e d c b a",
            "1 R N B K Q B N R",
            "2 P P P P P P P P",
            "3 . . . . . . . .",
            "4 . . . . . . . .",
            "5 . . . . . . . .",
            "6 . . . . . . . .",
            "7 p p p p p p p p",
            "8 r n b k q b n r",
        }, lines);
    }

    [Fact]
    public void BlackViewpoint_ShowsMovedPieceAtRotatedPosition()
    {
        Board board = CreateInitializedBoard();
        board.CommitMove(new Square(4, 1), new Square(4, 3)); // e2e4

        string[] lines = Render(board, PlayerColor.Black);

        // 黒の視点では e 列は左から 4 番目 (h g f e)、4 段目は上から 4 行目。
        Assert.Equal("4 . . . P . . . .", lines[4]);
        Assert.Equal("2 P P P . P P P P", lines[2]);
    }
}
