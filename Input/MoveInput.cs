// プレイヤーの移動要求を保持します。合法手であることは保証しません。
// 白の側から見て左下 (a1) が原点。Xは列 a～h、Yは段 1～8 を 0～7 で表します。盤面側ではboard[Y, X]で使用します。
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
