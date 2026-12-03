// プレイヤーの移動要求を保持します。合法手であることは保証しません。
// Xは左から右、Yは上から下へ0～7。盤面側ではboard[Y, X]で使用します。
public class MoveInput
{
    public int FromX { get; }
    public int FromY { get; }
    public int ToX { get; }
    public int ToY { get; }
    public char? Promotion { get; }

    // 昇格指定はq/r/b/n、指定がなければnullを渡します。
    public MoveInput(int fromX, int fromY, int toX, int toY, char? promotion = null)
    {
        FromX = fromX;
        FromY = fromY;
        ToX = toX;
        ToY = toY;
        Promotion = promotion;
    }
}
