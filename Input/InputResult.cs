// ゲーム管理へ渡す入力結果です。移動時だけMoveに情報が入ります。
public class InputResult
{
    public InputType Type { get; }
    public MoveInput? Move { get; }
    // 移動先の入力前に、他のクラスが移動元を参照できます。
    public Square? From { get; }

    public InputResult(Square from)
    {
        Type = InputType.Source;
        From = from;
    }

    // 移動要求の結果を作成します。
    public InputResult(MoveInput move)
    {
        ArgumentNullException.ThrowIfNull(move);
        Type = InputType.Move;
        Move = move;
        From = new Square(move.FromX, move.FromY);
    }

    // コマンドの結果を作成します。実際のコマンド処理はゲーム管理が行います。
    public InputResult(InputType type)
    {
        if (type != InputType.Help && type != InputType.Undo && type != InputType.Quit)
        {
            throw new ArgumentException("コマンドの種類を指定してください。", nameof(type));
        }

        Type = type;
        Move = null;
    }
}
