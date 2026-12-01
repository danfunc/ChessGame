using System;

public class Main_board
{
    public char[,] board =
    {
        { 'R', 'N', 'B', 'Q', 'K', 'B', 'N', 'R' },
        { 'P', 'P', 'P', 'P', 'P', 'P', 'P', 'P' },
        { '.', '.', '.', '.', '.', '.', '.', '.' },
        { '.', '.', '.', '.', '.', '.', '.', '.' },
        { '.', '.', '.', '.', '.', '.', '.', '.' },
        { '.', '.', '.', '.', '.', '.', '.', '.' },
        { 'p', 'p', 'p', 'p', 'p', 'p', 'p', 'p' },
        { 'r', 'n', 'b', 'q', 'k', 'b', 'n', 'r' }
    };

    private bool[,] movable = new bool[8,8];


    public void Displayboard()
    {
         Console.Write("  ");
        for (int h = 0; h < 8; h++)
        {
            Console.Write(h + " ");
        }
        Console.WriteLine();

        for (int y = 0; y < 8; y++)
        {
            Console.Write(y + " ");
            for (int x = 0; x < 8; x++)
            {
                if (movable[y, x])
                {
                    Console.Write("〇");
                }
                else
                {
                    Console.Write(board[y, x]+" ");
                }
            }
            Console.WriteLine();
        }
    }
}