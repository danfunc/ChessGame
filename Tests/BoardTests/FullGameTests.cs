using Xunit;

/// <summary>初期配置から終局まで、合法手だけで対局を進める。</summary>
public class FullGameTests
{
    [Theory]
    // Fool's mate
    [InlineData("f2f3 e7e5 g2g4 d8h4", GameStatus.Checkmate)]
    // Scholar's mate
    [InlineData("e2e4 e7e5 f1c4 b8c6 d1h5 g8f6 h5f7", GameStatus.Checkmate)]
    // Morphy のオペラ対局 (クイーン側キャスリングを含む)
    [InlineData("e2e4 e7e5 g1f3 d7d6 d2d4 c8g4 d4e5 g4f3 d1f3 d6e5 f1c4 g8f6 f3b3 d8e7 b1c3 c7c6 c1g5 " +
        "b7b5 c3b5 c6b5 c4b5 b8d7 e1c1 a8d8 d1d7 d8d7 h1d1 e7e6 b5d7 f6d7 b3b8 d7b8 d1d8", GameStatus.Checkmate)]
    // Sam Loyd の最短ステイルメイト
    [InlineData("e2e3 a7a5 d1h5 a8a6 h5a5 h7h5 h2h4 a6h6 a5c7 f7f6 c7d7 e8f7 d7b7 d8d3 b7b8 d3h7 " +
        "b8c8 f7g6 c8e6", GameStatus.Stalemate)]
    // アンパッサン (e5d6) と昇格 (c7d8q) を含み、昇格したクイーンに支えられて詰む
    [InlineData("e2e4 f7f5 e4e5 d7d5 e5d6 e8f7 d6c7 f7g6 c7d8q f5f4 d8a5 g6h6 d1h5", GameStatus.Checkmate)]
    public void Game_EndsOnlyAtTheLastMove(string game, GameStatus expected)
    {
        var board = new Board((kind, color) => new TestPiece(kind, color));
        board.Initialize();
        var turn = new Turn();
        string[] moves = game.Split(' ');

        for (int i = 0; i < moves.Length; i++)
        {
            string uci = moves[i];
            var from = new Square(uci[0] - 'a', uci[1] - '1');
            var to = new Square(uci[2] - 'a', uci[3] - '1');
            PlayerColor mover = i % 2 == 0 ? PlayerColor.White : PlayerColor.Black;

            Assert.Equal(mover, turn.CurrentPlayer);
            Assert.Equal(mover, board.PieceAt(from)?.Color);
            Assert.True(board.CanMove(from, to, turn.CurrentPlayer).IsLegal, $"{i}: {uci}");

            board.CommitMove(from, to, uci.Length == 5 ? PieceKind.Queen : null);
            turn.NextTurn();

            GameStatus status = Judge.Evaluate(board, turn.CurrentPlayer);
            if (i < moves.Length - 1)
                Assert.True(status is GameStatus.Ongoing or GameStatus.Check, $"{i}: {uci} {status}");
            else
                Assert.Equal(expected, status);
        }
    }
}
