/// <summary>
/// チェス盤上のマス座標を表す不変の値型。
/// X は列 (0..7)、Y は行 (0..7) を表す。
/// </summary>
public readonly record struct Square
{
    /// <summary>
    /// 列インデックス (0..7)。
    /// </summary>
    public int X { get; }

    /// <summary>
    /// 行インデックス (0..7)。
    /// </summary>
    public int Y { get; }

    /// <summary>
    /// 指定した座標の <see cref="Square"/> を生成する。
    /// </summary>
    /// <param name="x">列インデックス (0..7)。</param>
    /// <param name="y">行インデックス (0..7)。</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="x"/> または <paramref name="y"/> が 0..7 の範囲外の場合。</exception>
    public Square(int x, int y)
    {
        if (x < 0 || x > 7)
        {
            throw new ArgumentOutOfRangeException(nameof(x), x, "X must be between 0 and 7.");
        }

        if (y < 0 || y > 7)
        {
            throw new ArgumentOutOfRangeException(nameof(y), y, "Y must be between 0 and 7.");
        }

        X = x;
        Y = y;
    }
}
