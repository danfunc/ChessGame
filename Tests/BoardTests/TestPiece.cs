public sealed class TestPiece : Piece
{
    public PieceKind Kind { get; }

    public int GetMoveAreaCalls { get; private set; }

    public TestPiece(PieceKind kind, PlayerColor color) : base(color)
    {
        Kind = kind;
    }

    public override bool[,] GetMoveArea()
    {
        GetMoveAreaCalls++;
        var area = new bool[8, 8];

        switch (Kind)
        {
            case PieceKind.King:
                MarkKing(area);
                break;
            case PieceKind.Queen:
                MarkDirections(area, new (int dx, int dy)[]
                {
                    (1, 0), (-1, 0), (0, 1), (0, -1),
                    (1, 1), (1, -1), (-1, 1), (-1, -1),
                });
                break;
            case PieceKind.Rook:
                MarkDirections(area, new (int dx, int dy)[]
                {
                    (1, 0), (-1, 0), (0, 1), (0, -1),
                });
                break;
            case PieceKind.Bishop:
                MarkDirections(area, new (int dx, int dy)[]
                {
                    (1, 1), (1, -1), (-1, 1), (-1, -1),
                });
                break;
            case PieceKind.Knight:
                MarkKnight(area);
                break;
            case PieceKind.Pawn:
                MarkPawn(area);
                break;
        }

        return area;
    }

    private void MarkKing(bool[,] area)
    {
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0)
                {
                    continue;
                }

                int nx = X + dx;
                int ny = Y + dy;
                if (InBounds(nx, ny))
                {
                    area[ny, nx] = true;
                }
            }
        }
    }

    private void MarkDirections(bool[,] area, (int dx, int dy)[] directions)
    {
        foreach (var (dx, dy) in directions)
        {
            int nx = X + dx;
            int ny = Y + dy;
            while (InBounds(nx, ny))
            {
                area[ny, nx] = true;
                nx += dx;
                ny += dy;
            }
        }
    }

    private void MarkKnight(bool[,] area)
    {
        (int dx, int dy)[] offsets =
        {
            (-2, -1), (-2, 1), (-1, -2), (-1, 2),
            (1, -2), (1, 2), (2, -1), (2, 1),
        };

        foreach (var (dx, dy) in offsets)
        {
            int nx = X + dx;
            int ny = Y + dy;
            if (InBounds(nx, ny))
            {
                area[ny, nx] = true;
            }
        }
    }

    private void MarkPawn(bool[,] area)
    {
        int forward = Color == PlayerColor.White ? 1 : -1;
        if (InBounds(X, Y + forward))
        {
            area[Y + forward, X] = true;
        }

        bool isStartRank = (Color == PlayerColor.White && Y == 1) ||
                           (Color == PlayerColor.Black && Y == 6);
        if (isStartRank && InBounds(X, Y + 2 * forward))
        {
            area[Y + 2 * forward, X] = true;
        }
    }

    private static bool InBounds(int x, int y) => x >= 0 && x < 8 && y >= 0 && y < 8;
}
