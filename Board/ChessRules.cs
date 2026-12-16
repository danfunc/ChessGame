/// <summary>
/// 合法手判定に使う駒の状態。<see cref="Moved"/> はキャスリングの可否に使う。
/// </summary>
public sealed record PieceState(PieceKind Kind, PlayerColor Color, bool Moved = false);

/// <summary>
/// 直前の一手。アンパッサンの可否に使う。
/// </summary>
public sealed record LastMove(PieceState Piece, Square From, Square To);

/// <summary>
/// <see cref="ChessRules.GetMoveArea"/> が返す一手。
/// <see cref="Capture"/> は取る駒のマス (アンパッサンでは移動先と異なる)。
/// キャスリングではキングの移動先が <see cref="To"/>、ルークの移動が <see cref="RookFrom"/> → <see cref="RookTo"/>。
/// </summary>
public sealed record ChessMove(Square To, Square? Capture = null,
    PieceKind? Promote = null, Square? RookFrom = null, Square? RookTo = null);

/// <summary>
/// キャスリング、アンパッサン、昇格、自玉の安全確認を含む合法手判定 (docs/ChessRules.pdf)。
/// 盤面は他のクラスと同じく [y, x] 添字の 8x8 配列で、a1 が (0, 0)。
/// </summary>
public static class ChessRules
{
    private static PieceState? At(PieceState?[,] board, Square s) => board[s.Y, s.X];

    public static PlayerColor Opponent(PlayerColor color) =>
        color == PlayerColor.White ? PlayerColor.Black : PlayerColor.White;

    private static int Forward(PlayerColor color) => color == PlayerColor.White ? 1 : -1;

    // ポーンの斜め攻撃を含む。味方のキングの安全確認にも使う。
    private static bool Attacks(PieceState?[,] board, Square from, Square to, PieceState p)
    {
        int dx = to.X - from.X, dy = to.Y - from.Y;
        int x = Math.Abs(dx), y = Math.Abs(dy);
        if (x == 0 && y == 0) return false;
        switch (p.Kind)
        {
            case PieceKind.King: return Math.Max(x, y) == 1;
            case PieceKind.Knight: return (x == 1 && y == 2) || (x == 2 && y == 1);
            case PieceKind.Pawn: return x == 1 && dy == Forward(p.Color);
        }

        // 長い距離を進む駒は、途中のマスに駒があれば通れない。
        bool straight = x == 0 || y == 0;
        bool diagonal = x == y;
        bool valid = p.Kind switch
        {
            PieceKind.Rook => straight,
            PieceKind.Bishop => diagonal,
            PieceKind.Queen => straight || diagonal,
            _ => false
        };
        if (!valid) return false;
        for (int i = 1; i < Math.Max(x, y); i++)
        {
            var step = new Square(from.X + i * Math.Sign(dx), from.Y + i * Math.Sign(dy));
            if (At(board, step) != null) return false;
        }
        return true;
    }

    public static bool IsAttacked(PieceState?[,] board, Square to, PlayerColor by)
    {
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
            if (board[y, x] is PieceState p && p.Color == by
                && Attacks(board, new Square(x, y), to, p))
                return true;
        return false;
    }

    /// <summary>キングがいない盤面では <c>false</c>。</summary>
    public static bool IsInCheck(PieceState?[,] board, PlayerColor color)
    {
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
            if (board[y, x] is { Kind: PieceKind.King } king && king.Color == color)
                return IsAttacked(board, new Square(x, y), Opponent(color));
        return false;
    }

    public static bool HasLegalMove(PieceState?[,] board, PlayerColor color, LastMove? last = null)
    {
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
            if (board[y, x]?.Color == color && GetMoveArea(board, new Square(x, y), last).Count > 0)
                return true;
        return false;
    }

    // last は直前の一手。
    public static List<ChessMove> GetMoveArea(PieceState?[,] board, Square from, LastMove? last = null)
    {
        var moves = new List<ChessMove>();
        if (At(board, from) is not PieceState p) return moves;

        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
        {
            var to = new Square(x, y);
            var target = At(board, to);
            if (target?.Color == p.Color || target?.Kind == PieceKind.King) continue;
            if (p.Kind == PieceKind.Pawn)
                AddPawn(to, target);
            else if (Attacks(board, from, to, p))
                AddIfSafe(new ChessMove(to, target is null ? null : to));
        }

        if (p.Kind == PieceKind.King)
        {
            AddCastle(0);
            AddCastle(7);
        }
        return moves;

        void AddPawn(Square to, PieceState? target)
        {
            int dir = Forward(p.Color);
            int dx = to.X - from.X, dy = to.Y - from.Y;
            Square? capture = null;

            if (dx == 0 && target is null)
            {
                if (dy != dir && !(dy == 2 * dir
                    && from.Y == (p.Color == PlayerColor.White ? 1 : 6)
                    && At(board, new Square(from.X, from.Y + dir)) is null))
                    return;
            }
            else if (Math.Abs(dx) == 1 && dy == dir)
            {
                var adjacent = new Square(to.X, from.Y);
                if (target != null) capture = to;
                // アンパッサンは相手が2マス進んだ直後だけ。
                else if (from.Y == (p.Color == PlayerColor.White ? 4 : 3)
                    && last is { Piece: { Kind: PieceKind.Pawn } }
                    && last.Piece.Color != p.Color && last.To == adjacent
                    && last.From == new Square(to.X, from.Y + 2 * dir)
                    && At(board, adjacent) is PieceState pawn
                    && pawn.Kind == PieceKind.Pawn && pawn.Color != p.Color)
                    capture = adjacent;
                else return;
            }
            else return;

            // 最終段では4種類の昇格先を返す。
            if (to.Y == (p.Color == PlayerColor.White ? 7 : 0))
            {
                foreach (PieceKind kind in new[] { PieceKind.Queen, PieceKind.Rook,
                                                   PieceKind.Bishop, PieceKind.Knight })
                    AddIfSafe(new ChessMove(to, capture, kind));
            }
            else AddIfSafe(new ChessMove(to, capture));
        }

        void AddCastle(int rookX)
        {
            int row = p.Color == PlayerColor.White ? 0 : 7;
            var rookFrom = new Square(rookX, row);
            if (p.Moved || from != new Square(4, row)
                || At(board, rookFrom) is not PieceState rook
                || rook.Kind != PieceKind.Rook || rook.Color != p.Color || rook.Moved)
                return;
            int dir = rookX == 0 ? -1 : 1;
            for (int x = 4 + dir; x != rookX; x += dir)
                if (board[row, x] != null) return;

            // 現在地、通過地点、移動後のキングの安全を確認する。
            if (IsAttacked(board, from, Opponent(p.Color))) return;
            var through = new Square(4 + dir, row);
            var trial = (PieceState?[,])board.Clone();
            Apply(trial, from, new ChessMove(through));
            if (IsAttacked(trial, through, Opponent(p.Color))) return;
            AddIfSafe(new ChessMove(new Square(4 + 2 * dir, row),
                RookFrom: rookFrom, RookTo: through));
        }

        void AddIfSafe(ChessMove move)
        {
            var trial = (PieceState?[,])board.Clone();
            Apply(trial, from, move);
            if (!IsInCheck(trial, p.Color))
                moves.Add(move);
        }
    }

    // GetMoveAreaから選んだ手を適用し、次の手番に渡す着手記録を返す。
    public static LastMove Apply(PieceState?[,] board, Square from, ChessMove move)
    {
        PieceState p = At(board, from) ?? throw new ArgumentException("移動元が空です。");
        board[from.Y, from.X] = null;
        if (move.Capture is Square captured) board[captured.Y, captured.X] = null;
        if (move.RookFrom is Square rf && move.RookTo is Square rt)
        {
            board[rt.Y, rt.X] = At(board, rf)! with { Moved = true };
            board[rf.Y, rf.X] = null;
        }
        board[move.To.Y, move.To.X] = p with
        {
            Moved = true,
            Kind = move.Promote ?? p.Kind
        };
        return new LastMove(p, from, move.To);
    }
}
