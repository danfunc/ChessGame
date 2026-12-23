namespace ChessGame.Web;

public static class ChessRulesHelper
{
    public static Piece CreatePiece(PieceKind kind, PlayerColor color)
    {
        return kind switch
        {
            PieceKind.Pawn => new Pawn(color),
            PieceKind.Rook => new Rook(color),
            PieceKind.Knight => new Knight(color),
            PieceKind.Bishop => new Bishop(color),
            PieceKind.Queen => new Queen(color),
            PieceKind.King => new King(color),
            _ => throw new ArgumentException($"Unknown piece kind: {kind}", nameof(kind))
        };
    }

    public static List<MoveRecord> EnumerateLegalMoves(Board board, PlayerColor player)
    {
        var moves = new List<MoveRecord>();
        for (int fromY = 0; fromY < 8; fromY++)
        {
            for (int fromX = 0; fromX < 8; fromX++)
            {
                var from = new Square(fromX, fromY);
                if (board.PieceAt(from)?.Color != player)
                {
                    continue;
                }

                foreach (ChessMove move in board.LegalMoves(from))
                {
                    moves.Add(new MoveRecord(fromX, fromY, move.To.X, move.To.Y, move.Promote?.ToString()));
                }
            }
        }

        return moves;
    }

    /// <summary>
    /// 昇格先の名前を駒の種類に直す。未指定は <c>null</c> (昇格する手ではクイーン扱い)。
    /// </summary>
    public static bool TryParsePromotion(string? raw, out PieceKind? promotion)
    {
        promotion = raw switch
        {
            "Queen" => PieceKind.Queen,
            "Rook" => PieceKind.Rook,
            "Bishop" => PieceKind.Bishop,
            "Knight" => PieceKind.Knight,
            _ => null
        };
        return raw is null || promotion is not null;
    }

    public static bool HasOnlyKing(Board board, PlayerColor color)
    {
        bool hasKing = false;
        for (int y = 0; y < 8; y++)
        {
            for (int x = 0; x < 8; x++)
            {
                var sq = new Square(x, y);
                Piece? piece = board.PieceAt(sq);
                if (piece is null || piece.Color != color)
                {
                    continue;
                }

                PieceKind? kind = board.KindAt(sq);
                if (kind == PieceKind.King)
                {
                    hasKing = true;
                }
                else
                {
                    return false;
                }
            }
        }

        return hasKing;
    }

    public static string BuildPositionKey(Board board, PlayerColor sideToMove)
    {
        Span<char> chars = stackalloc char[66];
        int idx = 0;
        for (int y = 0; y < 8; y++)
        {
            for (int x = 0; x < 8; x++)
            {
                var sq = new Square(x, y);
                Piece? piece = board.PieceAt(sq);
                PieceKind? kind = board.KindAt(sq);
                chars[idx++] = EncodeSquare(piece, kind);
            }
        }

        chars[idx++] = ':';
        chars[idx] = sideToMove == PlayerColor.White ? 'W' : 'B';
        return new string(chars);
    }

    /// <summary>
    /// 着手を "e2e4" の形にする。昇格では "e7e8q" のように昇格先を付ける。
    /// </summary>
    public static string ToMoveKey(MoveRecord move)
    {
        string suffix = move.Promotion switch
        {
            "Queen" => "q",
            "Rook" => "r",
            "Bishop" => "b",
            "Knight" => "n",
            _ => ""
        };
        return $"{(char)('a' + move.FromX)}{move.FromY + 1}{(char)('a' + move.ToX)}{move.ToY + 1}{suffix}";
    }

    private static char EncodeSquare(Piece? piece, PieceKind? kind)
    {
        if (piece is null || kind is null)
        {
            return '.';
        }

        char c = kind.Value switch
        {
            PieceKind.King => 'K',
            PieceKind.Queen => 'Q',
            PieceKind.Rook => 'R',
            PieceKind.Bishop => 'B',
            PieceKind.Knight => 'N',
            PieceKind.Pawn => 'P',
            _ => '?'
        };

        return piece.Color == PlayerColor.White ? c : char.ToLowerInvariant(c);
    }
}
