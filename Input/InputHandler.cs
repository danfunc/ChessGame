// コンソール入力を座標やコマンドへ変換します。
// 盤面の参照・変更、駒の選択可否、合法手判定、手番変更は行いません。
public class InputHandler
{
    // 移動元だけを返します。呼び出し側でボードに選択可否を確認してください。
    public InputResult ReadInput(PlayerColor currentPlayer) => ReadSquare(currentPlayer, null);

    // ボードが承認した移動元を受け取り、移動先と合わせて移動要求を返します。
    public InputResult ReadDestination(PlayerColor currentPlayer, Square from) => ReadSquare(currentPlayer, from);

    private InputResult ReadSquare(PlayerColor currentPlayer, Square? from)
    {
        while (true)
        {
            string stage = from.HasValue ? "移動先" : "移動元";
            Console.WriteLine($"{currentPlayer}の{stage}: a1～h8の2文字で入力してください");
            Console.WriteLine("help / undo / quit（qで投了）");
            Console.Write("> ");

            string? text = Console.ReadLine();
            if (text == null)
            {
                return new InputResult(InputType.Quit);
            }

            if (!TryParseInput(text, out InputResult? result, out string errorMessage))
            {
                ShowError(errorMessage);
                continue;
            }

            if (result!.Type != InputType.Source || !from.HasValue)
            {
                return result;
            }

            Square to = result.From!.Value;
            if (from.Value == to)
            {
                ShowError("移動元と移動先は異なる座標を指定してください。");
                continue;
            }

            return new InputResult(new MoveInput(from.Value.X, from.Value.Y, to.X, to.Y));
        }
    }

    // 表示や盤面操作をせず、単一の座標またはコマンドを解析します。
    public bool TryParseInput(string text, out InputResult? result, out string errorMessage)
    {
        result = null;
        errorMessage = "";
        if (string.IsNullOrWhiteSpace(text))
        {
            errorMessage = "入力が空です。座標またはコマンドを入力してください。";
            return false;
        }

        string input = text.Trim().ToLowerInvariant();
        switch (input)
        {
            case "help":
                result = new InputResult(InputType.Help);
                return true;
            case "undo":
                result = new InputResult(InputType.Undo);
                return true;
            case "quit":
            case "q":
                result = new InputResult(InputType.Quit);
                return true;
        }

        if (!TryParseSquare(input, out int x, out int y))
        {
            errorMessage = "座標はa1～h8の2文字で指定してください（例: e2）。";
            return false;
        }

        result = new InputResult(new Square(x, y));
        return true;
    }

    // 白の側から見て左下 (a1) が原点。a1 → (0, 0)、h8 → (7, 7)。
    private bool TryParseSquare(string text, out int x, out int y)
    {
        x = -1;
        y = -1;
        if (text.Length != 2 || text[0] < 'a' || text[0] > 'h'
            || text[1] < '1' || text[1] > '8')
        {
            return false;
        }

        x = text[0] - 'a';
        y = text[1] - '1';
        return true;
    }

    public void ShowError(string message)
    {
        Console.WriteLine($"入力エラー: {message} 再入力してください。");
    }
}
