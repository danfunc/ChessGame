using System;

public class Turn
{
    public PlayerColor CurrentPlayer;
    
    public Turn()
    {
        CurrentPlayer = PlayerColor.White;
    }

    public void NextTurn()
    {
        if(CurrentPlayer == PlayerColor.White)
        {
            CurrentPlayer = PlayerColor.Black;
        }
        else
        {
            CurrentPlayer = PlayerColor.White;
        }
    }
}