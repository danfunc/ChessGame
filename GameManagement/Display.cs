using System;

public static class Display
{
    // 盤面の座標は白の側から見て左下 (a1) が原点。白を画面の下にするため、段の大きい y=7 から描く。
    // 盤面を上下反転して見せたい (黒の視点など) 場合も、ここだけを変える。
    public static void DisplayBoard(Board board)
    {
        Console.Write("  ");

        for (int x = 0; x < 8; x++)
        {
            Console.Write((char)('a' + x) + " ");
        }

        Console.WriteLine();

        for (int y = 7; y >= 0; y--)
        {
            Console.Write((y + 1) + " ");

            for (int x = 0; x < 8; x++)
            {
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