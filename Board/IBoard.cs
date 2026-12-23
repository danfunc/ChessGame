/// <summary>
/// チェス盤面の操作契約を表すインターフェース。
/// </summary>
public interface IBoard
{
    /// <summary>
    /// 盤面を空にしたうえで初期配置 (32 駒) を構築し、配置のコピー ([y, x] の 8x8 配列) を返す。
    /// </summary>
    /// <returns>初期配置の 8x8 配列 ([y, x])。</returns>
    Piece?[,] Initialize();

    /// <summary>
    /// 盤面を変更せずに指定された移動が合法かどうかを判定する。
    /// </summary>
    /// <param name="from">移動元のマス。</param>
    /// <param name="to">移動先のマス。</param>
    /// <param name="turn">現在の手番の色。</param>
    /// <returns>判定結果。不正時も移動先の駒 (空なら <c>null</c>) を <see cref="MoveCheck.Target"/> に含める (ただし移動元が空または手番と異なる色の場合は <c>(false, null)</c>)。</returns>
    MoveCheck CanMove(Square from, Square to, PlayerColor turn);

    /// <summary>
    /// 移動元から移動先へ駒を移動し、取得した駒 (なければ <c>null</c>) を返す。
    /// 合法手であればキャスリング、アンパッサン、昇格も行う。移動の合法性は再チェックしない。
    /// </summary>
    /// <param name="from">移動元のマス。</param>
    /// <param name="to">移動先のマス。</param>
    /// <param name="promotion">昇格先。最終段に進むポーンで <c>null</c> ならクイーン。</param>
    /// <returns>取得した駒。取った駒がない場合は <c>null</c>。</returns>
    Piece? CommitMove(Square from, Square to, PieceKind? promotion = null);

    /// <summary>
    /// 指定した色のキングが攻撃されているかを返す。
    /// </summary>
    bool IsInCheck(PlayerColor color);

    /// <summary>
    /// 指定した色に合法手が1つでもあるかを返す。
    /// </summary>
    bool HasLegalMove(PlayerColor color);

    /// <summary>
    /// 指定されたマスにある駒を返す。
    /// </summary>
    /// <param name="square">参照するマス。</param>
    /// <returns>マス上の駒。空の場合は <c>null</c>。</returns>
    Piece? PieceAt(Square square);

    /// <summary>
    /// 指定されたマスにある駒の種類を返す。
    /// </summary>
    /// <param name="square">参照するマス。</param>
    /// <returns>マス上の駒の種類。空の場合は <c>null</c>。</returns>
    PieceKind? KindAt(Square square);
}
