using System;

public static class Display
{
    public static void DisplayBoard(Board board)
    {
        Console.Write("  ");

        for (int x = 0; x < 8; x++)
        {
            Console.Write(x + " ");
        }

        Console.WriteLine();

        for (int y = 0; y < 8; y++)
        {
            Console.Write(y + " ");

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