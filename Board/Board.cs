// 未対応: キャスリング、アンパッサン、昇格、チェック/チェックメイト判定

/// <summary>
/// チェスの盤面状態を管理するクラス。
/// 座標は白の側から見て左下 (a1) を原点とする。x は列 a..h (0..7)、y は段 1..8 (0..7)。
/// 配列は [y, x] 添字で管理し、白は y=0,1、黒は y=7,6 に配置する。
/// 画面上でどちらを上にするかは表示側 (Display) が決め、盤面は視点に依存しない。
/// <see cref="Piece.GetMoveArea"/> の戻り値は [y, x] 添字の 8x8 配列と仮定する。
/// </summary>
public class Board : IBoard
{
    private static readonly PieceKind[] BackRankOrder =
    {
        PieceKind.Rook,
        PieceKind.Knight,
        PieceKind.Bishop,
        PieceKind.Queen,
        PieceKind.King,
        PieceKind.Bishop,
        PieceKind.Knight,
        PieceKind.Rook,
    };

    private readonly Func<PieceKind, PlayerColor, Piece> _pieceFactory;
    private readonly Piece?[,] _pieces = new Piece?[8, 8];
    private readonly PieceKind?[,] _kinds = new PieceKind?[8, 8];

    /// <summary>
    /// 駒ファクトリを受け取って <see cref="Board"/> を初期化する。
    /// </summary>
    /// <param name="pieceFactory">駒の種類と色から <see cref="Piece"/> を生成するファクトリ。</param>
    /// <exception cref="ArgumentNullException"><paramref name="pieceFactory"/> が <c>null</c> の場合。</exception>
    public Board(Func<PieceKind, PlayerColor, Piece> pieceFactory)
    {
        _pieceFactory = pieceFactory ?? throw new ArgumentNullException(nameof(pieceFactory));
    }

    /// <summary>
    /// 全マスを空にしたうえで白・黒それぞれ 16 駒ずつ計 32 駒を初期配置し、配置のコピー ([y, x] の 8x8 配列) を返す。
    /// </summary>
    /// <returns>初期配置のコピー (8x8、[y, x])。</returns>
    public Piece?[,] Initialize()
    {
        for (int y = 0; y < 8; y++)
        {
            for (int x = 0; x < 8; x++)
            {
                _pieces[y, x] = null;
                _kinds[y, x] = null;
            }
        }

        PlaceBackRank(y: 0, PlayerColor.White);
        PlacePawnRank(y: 1, PlayerColor.White);
        PlacePawnRank(y: 6, PlayerColor.Black);
        PlaceBackRank(y: 7, PlayerColor.Black);

        var copy = new Piece?[8, 8];
        Array.Copy(_pieces, copy, _pieces.Length);
        return copy;
    }

    /// <summary>
    /// 盤面を一切書き換えずに <paramref name="from"/> から <paramref name="to"/> への移動可否を判定する。
    /// 不正時も <see cref="MoveCheck.Target"/> には移動先の駒 (なければ <c>null</c>) を入れる
    /// (ただし移動元が空、または移動元の駒の <see cref="Piece.Color"/> が <paramref name="turn"/> と異なる場合は
    /// <see cref="Piece.GetMoveArea"/> を呼ばずに <c>(false, null)</c> を返す)。
    /// <see cref="Piece.GetMoveArea"/> の戻り値は [y, x] 添字の 8x8 配列と仮定する。
    /// </summary>
    /// <param name="from">移動元のマス。</param>
    /// <param name="to">移動先のマス。</param>
    /// <param name="turn">現在の手番の色。</param>
    /// <returns>移動の合法性と移動先の駒を保持する <see cref="MoveCheck"/>。</returns>
    public MoveCheck CanMove(Square from, Square to, PlayerColor turn)
    {
        Piece? moving = _pieces[from.Y, from.X];
        PieceKind? kind = _kinds[from.Y, from.X];
        if (moving is null || kind is null || moving.Color != turn)
        {
            return new MoveCheck(false, null);
        }

        Piece? target = _pieces[to.Y, to.X];
        if (from == to)
        {
            return new MoveCheck(false, target);
        }

        if (target is not null && target.Color == turn)
        {
            return new MoveCheck(false, target);
        }

        int dx = to.X - from.X;
        int dy = to.Y - from.Y;

        if (kind == PieceKind.Pawn)
        {
            bool isLegalPawn = IsLegalPawnMove(moving, from, to, dx, dy, target);
            return new MoveCheck(isLegalPawn, target);
        }

        bool[,] moveArea = moving.GetMoveArea();
        if (!moveArea[to.Y, to.X])
        {
            return new MoveCheck(false, target);
        }

        if (kind == PieceKind.Knight)
        {
            return new MoveCheck(true, target);
        }

        if (!IsStraightOrDiagonal(dx, dy) || IsPathBlocked(from, to, dx, dy))
        {
            return new MoveCheck(false, target);
        }

        return new MoveCheck(true, target);
    }

    /// <summary>
    /// 移動元の駒を移動先へ移し、移動先にあった駒を取得駒として除去して返す。
    /// 移動の合法性は再チェックしない。
    /// </summary>
    /// <param name="from">移動元のマス。</param>
    /// <param name="to">移動先のマス。</param>
    /// <returns>取得した駒。移動先が空であった場合は <c>null</c>。</returns>
    /// <exception cref="InvalidOperationException">移動元のマスが空の場合。</exception>
    public Piece? CommitMove(Square from, Square to)
    {
        Piece? moving = _pieces[from.Y, from.X];
        PieceKind? kind = _kinds[from.Y, from.X];
        if (moving is null || kind is null)
        {
            throw new InvalidOperationException($"Source square ({from.X}, {from.Y}) is empty.");
        }

        Piece? captured = _pieces[to.Y, to.X];
        _pieces[from.Y, from.X] = null;
        _kinds[from.Y, from.X] = null;

        _pieces[to.Y, to.X] = moving;
        _kinds[to.Y, to.X] = kind;

        moving.X = to.X;
        moving.Y = to.Y;

        return captured;
    }

    /// <summary>
    /// 指定されたマス上の駒を返す。
    /// </summary>
    /// <param name="square">参照するマス。</param>
    /// <returns>マス上の駒。空の場合は <c>null</c>。</returns>
    public Piece? PieceAt(Square square) => _pieces[square.Y, square.X];

    /// <summary>
    /// 指定されたマス上の駒の種類を返す。
    /// </summary>
    /// <param name="square">参照するマス。</param>
    /// <returns>マス上の駒の種類。空の場合は <c>null</c>。</returns>
    public PieceKind? KindAt(Square square) => _kinds[square.Y, square.X];

    private void PlaceBackRank(int y, PlayerColor color)
    {
        for (int x = 0; x < 8; x++)
        {
            PlacePiece(x, y, BackRankOrder[x], color);
        }
    }

    private void PlacePawnRank(int y, PlayerColor color)
    {
        for (int x = 0; x < 8; x++)
        {
            PlacePiece(x, y, PieceKind.Pawn, color);
        }
    }

    private void PlacePiece(int x, int y, PieceKind kind, PlayerColor color)
    {
        Piece piece = _pieceFactory(kind, color)
            ?? throw new InvalidOperationException($"Piece factory returned null for {color} {kind}.");
        piece.X = x;
        piece.Y = y;
        _pieces[y, x] = piece;
        _kinds[y, x] = kind;
    }

    private bool IsLegalPawnMove(Piece pawn, Square from, Square to, int dx, int dy, Piece? target)
    {
        int forward = pawn.Color == PlayerColor.White ? 1 : -1;

        if (dx == 0)
        {
            if (dy != forward && dy != 2 * forward)
            {
                return false;
            }

            if (target is not null)
            {
                return false;
            }

            bool[,] moveArea = pawn.GetMoveArea();
            if (!moveArea[to.Y, to.X])
            {
                return false;
            }

            bool initialPosition =
            (pawn.Color == PlayerColor.White && from.Y == 1)
             || (pawn.Color == PlayerColor.Black && from.Y == 6);

            if (dy == 2 * forward)
            {
                if (!initialPosition)
                {
                    return false;
                }

                return _pieces[from.Y + forward, from.X] is null;
            }
            return true;
        }

        if (Math.Abs(dx) == 1 && dy == forward)
        {
            return target is not null && target.Color != pawn.Color;
        }

        return false;
    }

    private static bool IsStraightOrDiagonal(int dx, int dy)
    {
        return dx == 0 || dy == 0 || Math.Abs(dx) == Math.Abs(dy);
    }

    private bool IsPathBlocked(Square from, Square to, int dx, int dy)
    {
        int stepX = Math.Sign(dx);
        int stepY = Math.Sign(dy);

        int x = from.X + stepX;
        int y = from.Y + stepY;
        while (x != to.X || y != to.Y)
        {
            if (_pieces[y, x] is not null)
            {
                return true;
            }

            x += stepX;
            y += stepY;
        }

        return false;
    }
}
