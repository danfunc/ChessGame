/// <summary>
/// チェスの盤面状態を管理するクラス。
/// 座標は白の側から見て左下 (a1) を原点とする。x は列 a..h (0..7)、y は段 1..8 (0..7)。
/// 配列は [y, x] 添字で管理し、白は y=0,1、黒は y=7,6 に配置する。
/// 画面上でどちらを上にするかは表示側 (Display) が決め、盤面は視点に依存しない。
/// 合法手は <see cref="ChessRules"/> が判定する (キャスリング、アンパッサン、昇格、自玉の安全確認を含む)。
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
    private readonly PieceState?[,] _states = new PieceState?[8, 8];
    private LastMove? _lastMove;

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
                _states[y, x] = null;
            }
        }
        _lastMove = null;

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
    /// (ただし移動元が空、または移動元の駒の色が <paramref name="turn"/> と異なる場合は <c>(false, null)</c> を返す)。
    /// </summary>
    /// <param name="from">移動元のマス。</param>
    /// <param name="to">移動先のマス。</param>
    /// <param name="turn">現在の手番の色。</param>
    /// <returns>移動の合法性と移動先の駒を保持する <see cref="MoveCheck"/>。</returns>
    public MoveCheck CanMove(Square from, Square to, PlayerColor turn)
    {
        if (_states[from.Y, from.X]?.Color != turn)
        {
            return new MoveCheck(false, null);
        }

        bool isLegal = LegalMoves(from).Any(move => move.To == to);
        return new MoveCheck(isLegal, _pieces[to.Y, to.X]);
    }

    /// <summary>
    /// 移動元の駒を移動先へ移し、取った駒を除去して返す。
    /// 合法手であればキャスリングのルーク移動、アンパッサン、昇格も行う。
    /// 合法手でなければ再チェックせず、単純に移動先の駒を取って移動する。
    /// </summary>
    /// <param name="from">移動元のマス。</param>
    /// <param name="to">移動先のマス。</param>
    /// <param name="promotion">昇格先。最終段に進むポーンで <c>null</c> ならクイーン。</param>
    /// <returns>取得した駒。取った駒がない場合は <c>null</c>。</returns>
    /// <exception cref="InvalidOperationException">移動元のマスが空の場合。</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="promotion"/> がクイーン、ルーク、ビショップ、ナイト以外の場合。</exception>
    public Piece? CommitMove(Square from, Square to, PieceKind? promotion = null)
    {
        Piece moving = _pieces[from.Y, from.X]
            ?? throw new InvalidOperationException($"Source square ({from.X}, {from.Y}) is empty.");

        if (promotion is not (null or PieceKind.Queen or PieceKind.Rook or PieceKind.Bishop or PieceKind.Knight))
        {
            throw new ArgumentOutOfRangeException(nameof(promotion), promotion, "昇格先にできない駒です。");
        }

        PieceKind promoteTo = promotion ?? PieceKind.Queen;
        ChessMove move = LegalMoves(from)
            .FirstOrDefault(m => m.To == to && (m.Promote is null || m.Promote == promoteTo))
            ?? new ChessMove(to, _pieces[to.Y, to.X] is null ? null : to);

        Piece? captured = null;
        if (move.Capture is Square capture)
        {
            captured = _pieces[capture.Y, capture.X];
            _pieces[capture.Y, capture.X] = null;
        }

        if (move.RookFrom is Square rookFrom && move.RookTo is Square rookTo)
        {
            Piece rook = _pieces[rookFrom.Y, rookFrom.X]!;
            _pieces[rookFrom.Y, rookFrom.X] = null;
            Put(rook, rookTo);
        }

        _pieces[from.Y, from.X] = null;
        Put(move.Promote is PieceKind kind ? CreatePiece(kind, moving.Color) : moving, move.To);

        _lastMove = ChessRules.Apply(_states, from, move);
        return captured;
    }

    /// <summary>
    /// <paramref name="from"/> の駒の合法手を返す。空マスなら空のリスト。
    /// </summary>
    public IReadOnlyList<ChessMove> LegalMoves(Square from) => ChessRules.GetMoveArea(_states, from, _lastMove);

    /// <summary>
    /// <paramref name="color"/> のキングが攻撃されているかを返す。
    /// </summary>
    public bool IsInCheck(PlayerColor color) => ChessRules.IsInCheck(_states, color);

    /// <summary>
    /// <paramref name="color"/> に合法手が1つでもあるかを返す。
    /// </summary>
    public bool HasLegalMove(PlayerColor color) => ChessRules.HasLegalMove(_states, color, _lastMove);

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
    public PieceKind? KindAt(Square square) => _states[square.Y, square.X]?.Kind;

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
        Put(CreatePiece(kind, color), new Square(x, y));
        _states[y, x] = new PieceState(kind, color);
    }

    private Piece CreatePiece(PieceKind kind, PlayerColor color) =>
        _pieceFactory(kind, color)
            ?? throw new InvalidOperationException($"Piece factory returned null for {color} {kind}.");

    private void Put(Piece piece, Square square)
    {
        piece.X = square.X;
        piece.Y = square.Y;
        _pieces[square.Y, square.X] = piece;
    }
}
