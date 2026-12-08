public static class Judge
{
    public static PlayerColor? CheckWinner(Board board)
    {
        bool whiteKingExists = false;
        bool blackKingExists = false;

        for (int y = 0; y < 8; y++)
        {
            for (int x = 0; x < 8; x++)
            {
                PieceKind? kind =
                    board.KindAt(new Square(x, y));

                Piece? piece =
                    board.PieceAt(new Square(x, y));

                if (kind == PieceKind.King &&
                    piece?.Color == PlayerColor.White)
                {
                    whiteKingExists = true;
                }

                if (kind == PieceKind.King &&
                    piece?.Color == PlayerColor.Black)
                {
                    blackKingExists = true;
                }
            }
        }

        if (!whiteKingExists)
        {
            return PlayerColor.Black;
        }

        if (!blackKingExists)
        {
            return PlayerColor.White;
        }

        return null;
    }

    public static PlayerColor Resign(PlayerColor loser)
    {
        return loser == PlayerColor.White
            ? PlayerColor.Black
            : PlayerColor.White;
    }
}
