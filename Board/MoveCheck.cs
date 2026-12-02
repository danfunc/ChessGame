/// <summary>
/// 移動可否判定の結果を表すレコード。
/// </summary>
/// <param name="IsLegal">移動が合法であれば <c>true</c>、不正であれば <c>false</c>。</param>
/// <param name="Target">移動先のマスに存在する駒。空マスの場合は <c>null</c>。</param>
public sealed record MoveCheck(bool IsLegal, Piece? Target);
