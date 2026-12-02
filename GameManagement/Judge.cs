using System;

public class Judge
{
    public bool CheckWinner(Main_board board)
    {
        bool blackkingAlive = false;
        bool whitekingAlive = false;
        for(int y = 0; y < 8; y++)
        {
            for(int x = 0; x < 8; x++)
            {
                if(board.board[y, x] == 'K')
                {
                    blackkingAlive = true;
                }
                if(board.board[y, x] == 'k')
                {
                    whitekingAlive = true;
                }
            }
        }
        if(blackkingAlive && whitekingAlive)
        {
            return false;
        }
        if(blackkingAlive)
        {
            Console.WriteLine("Black wins!");
            return true;
        }
        if(whitekingAlive)
        {
            Console.WriteLine("white wins!");
            return true;
        }
        return true;
    }
}