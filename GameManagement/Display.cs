using System;

public static class Display
{
    // 盤面の座標は白の側から見て左下 (a1) が原点。
    // viewpoint の側の駒が画面の下に来るように描く。盤面を 180 度回すので、
    // 白の視点では左下が a1・右上が h8、黒の視点では左下が h8・右上が a1 になる。
    public static void DisplayBoard(Board board, PlayerColor viewpoint = PlayerColor.White)
    {
        bool fromWhite = viewpoint == PlayerColor.White;

        Console.Write("  ");

        for (int col = 0; col < 8; col++)
        {
            int x = fromWhite ? col : 7 - col;
            Console.Write((char)('a' + x) + " ");
        }

        Console.WriteLine();

        for (int row = 0; row < 8; row++)
        {
            int y = fromWhite ? 7 - row : row;
            Console.Write((y + 1) + " ");

            for (int col = 0; col < 8; col++)
            {
                int x = fromWhite ? col : 7 - col;
                Piece? piece = board.PieceAt(new Square(x, y));
                PieceKind? kind = board.KindAt(new Square(x, y));

                if (piece == null || kind == null)
                {
                    Console.Write(". ");
                }
                else
                {
                    Console.Write(PieceToChar(piece, kind.Value) + " ");
                }
            }

            Console.WriteLine();
        }
    }

    private static char PieceToChar(Piece piece, PieceKind kind)
    {
        char symbol = kind switch
        {
            PieceKind.King => 'K',
            PieceKind.Queen => 'Q',
            PieceKind.Rook => 'R',
            PieceKind.Bishop => 'B',
            PieceKind.Knight => 'N',
            PieceKind.Pawn => 'P',
            _ => '?'
        };
        return piece.Color == PlayerColor.White ? symbol : char.ToLower(symbol);
    }
}