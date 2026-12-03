public class Pawn : Piece
{
    public Pawn(PlayerColor color)
        : base(color)
    {
    }

    public override bool[,] GetMoveArea()
    {
        return new bool[8, 8];
    }
}

public class Rook : Piece
{
    public Rook(PlayerColor color) : base(color)
    {
    }

    public override bool[,] GetMoveArea()
    {
        return new bool[8, 8];
    }
}

public class Knight : Piece
{
    public Knight(PlayerColor color) : base(color)
    {
    }

    public override bool[,] GetMoveArea()
    {
        return new bool[8, 8];
    }
}

public class Bishop : Piece
{
    public Bishop(PlayerColor color) : base(color)
    {
    }

    public override bool[,] GetMoveArea()
    {
        return new bool[8, 8];
    }
}

public class Queen : Piece
{
    public Queen(PlayerColor color) : base(color)
    {
    }

    public override bool[,] GetMoveArea()
    {
        return new bool[8, 8];
    }
}

public class King : Piece
{
    public King(PlayerColor color) : base(color)
    {
    }

    public override bool[,] GetMoveArea()
    {
        return new bool[8, 8];
    }
}