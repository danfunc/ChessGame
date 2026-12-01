public abstract class Piece
{
    public int X;
    public int Y;
    public PlayerColor Color;

    public Piece(PlayerColor color)
    {
        Color = color;
    }

    public abstract bool[,] GetMoveArea();
}
//基底クラス、変数X, Yの宣言と、二次元配列を返す内容が書かれている。