using System.Diagnostics.CodeAnalysis;
using System.Formats.Asn1;

public class Pawn : Piece
{
    public Pawn(PlayerColor color)
        : base(color)
    {
    }

    public override bool[,] GetMoveArea()
    {
        bool[,] area = new bool[8, 8];

        int forward = Color == PlayerColor.White? -1 : 1;
        int y1 = Y + forward;

        if(y1 >= 0 && y1 < 8)
        {
            area[y1, X] = true;
        } 
        bool initialPosition = (Color == PlayerColor.White && Y == 6)
         || (Color == PlayerColor.Black && Y == 1);
        
        if(initialPosition)
        {
            int y2 = Y + 2 * forward;
            if(y2 >= 0 && y2 < 8)
            {
                area[y2, X] = true;
            }
        }
        if(X > 0 && y1 >= 0 && y1 < 8)
        {
            area[y1, X-1] = true;
        }
        if(X < 7 && y1 >= 0 && y1 < 8)
        {
            area[y1, X + 1] = true;
        }

        return area;
    }
}

public class Rook : Piece
{
    public Rook(PlayerColor color) : base(color)
    {
    }

    public override bool[,] GetMoveArea()
    {
        bool[,] area = new bool[8, 8];

        for(int x = 0; x < 8; x++)
        {
            if(x != X)
            {
                area[Y, x] = true;
            }
        }
        for(int y = 0; y < 8; y++)
        {
            if(y != Y)
            {
                area[y, X] = true;
            }
        }
        return area;
    }
}

public class Knight : Piece
{
    public Knight(PlayerColor color) : base(color)
    {
    }

    public override bool[,] GetMoveArea()
    {
        bool[,] area = new bool[8, 8];

        int[,] moves =
        {
            {1, 2},
            {2, 1},

            {-1, 2},
            {-2, 1},

            {1, -2},
            {2, -1},

            {-1, -2},
            {-2, -1}
        };
        for(int i = 0; i < 8; i++)
        {
            int x = X + moves[i, 0];
            int y = Y + moves[i, 1];

            if(x >= 0 && x < 8 && y >= 0 && y < 8)
            {
                area[y, x] = true;
            }
        }
        return area;
    }
}

public class Bishop : Piece
{
    public Bishop(PlayerColor color) : base(color)
    {
    }

    public override bool[,] GetMoveArea()
    {
        bool[,] area = new bool[8, 8];

        int[,] directions =
        {
            {1, 1},
            {1, -1},
            {-1, 1},
            {-1, -1}
        };
        for(int i = 0; i < 4; i++)
        {
            int dx = directions[i, 0];
            int dy = directions[i, 1];

            int x = X + dx;
            int y = Y + dy;

            while(x >= 0 && x < 8 && y >= 0 && y < 8)
            {
                area[y, x] = true;

                x += dx;
                y += dy;
            }

        }
        return area;
    }
}

public class Queen : Piece
{
    public Queen(PlayerColor color) : base(color)
    {
    }

    public override bool[,] GetMoveArea()
    {
        bool[,] area = new bool[8, 8];

        for(int x = 0; x < 8; x++)
        {
            if(x != X)
            {
                area[Y, x] = true;
            }
        }
        for(int y = 0; y < 8; y++)
        {
            if(y != Y)
            {
                area[y, X] = true;
            }
        }
        //Rook部分の写し
        int[,] directions =
        {
            {1, 1},
            {1, -1},
            {-1, 1},
            {-1, -1}
        };
        for(int i = 0; i < 4; i++)
        {
            int dx = directions[i, 0];
            int dy = directions[i, 1];

            int x = X + dx;
            int y = Y + dy;

            while(x >= 0 && x < 8 && y >= 0 && y < 8)
            {
                area[y, x] = true;

                x += dx;
                y += dy;
            }
        }
        //Bishopの写し
        return area;
    }
}

public class King : Piece
{
    public King(PlayerColor color) : base(color)
    {
    }

    public override bool[,] GetMoveArea()
    {
        bool[,] area = new bool[8, 8];

        for(int dy = -1; dy <= 1; dy++)
        {
            for(int dx = -1; dx <= 1; dx++)
            {
                if(dx == 0 && dy == 0)
                {
                    continue;
                }
                int nx = X + dx;
                int ny = Y + dy;
                if(nx >= 0 && nx < 8 && ny >= 0 && ny < 8)
                {
                    area[ny, nx] = true;
                }
            }
        }
        return area;
    }
}