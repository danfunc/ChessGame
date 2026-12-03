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
                PieceKind? kind =
                    board.KindAt(new Square(x, y));

                if (kind == null)
                {
                    Console.Write(". ");
                }
                else
                {
                    Console.Write(PieceToChar(kind.Value) + " ");
                }
            }

            Console.WriteLine();
        }
    }

    private static char PieceToChar(PieceKind kind)
    {
        return kind switch
        {
            PieceKind.King => 'K',
            PieceKind.Queen => 'Q',
            PieceKind.Rook => 'R',
            PieceKind.Bishop => 'B',
            PieceKind.Knight => 'N',
            PieceKind.Pawn => 'P',
            _ => '?'
        };
    }
}