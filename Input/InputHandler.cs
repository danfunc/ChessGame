// コンソール入力を移動要求やコマンドへ変換します。
// 盤面の参照・変更、合法手判定、手番変更は行いません。
public class InputHandler
{
    // 構文が正しい入力を返すまで繰り返します。入力終了はQuitとして返します。
    public InputResult ReadInput(PlayerColor currentPlayer)
    {
        while (true)
        {
            Console.WriteLine($"{currentPlayer}の入力: e2e4 または 4 1 4 3");
            Console.WriteLine("昇格: e7e8q または 4 6 4 7 q（q/r/b/n） / help / undo / quit");
            Console.Write("> ");

            string? text = Console.ReadLine();
            if (text == null)
            {
                return new InputResult(InputType.Quit);
            }

            if (TryParseInput(text, out InputResult? result, out string errorMessage)
                && result != null)
            {
                return result;
            }

            ShowError(errorMessage);
        }
    }

    // 表示や盤面操作をせず解析します。失敗時はresultがnull、理由がerrorMessageに入ります。
    public bool TryParseInput(string text, out InputResult? result, out string errorMessage)
    {
        result = null;
        errorMessage = "";

        if (string.IsNullOrWhiteSpace(text))
        {
            errorMessage = "入力が空です。移動またはコマンドを入力してください。";
            return false;
        }

        // 今回はUCIとコマンドのみなので大文字も受理します。SANは対象外です。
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
                result = new InputResult(InputType.Quit);
                return true;
            case "q":
                result = new InputResult(InputType.Quit);
                return true;
        }

        int fromX, fromY, toX, toY;
        char? promotion = null;
        string[] parts = input.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length == 1)
        {
            if (input.Length != 4 && input.Length != 5)
            {
                errorMessage = "UCI形式（e2e4）または数値座標（4 6 4 4）で入力してください。SAN形式は未対応です。";
                return false;
            }

            if (!TryParseSquare(input.Substring(0, 2), out fromX, out fromY)
                || !TryParseSquare(input.Substring(2, 2), out toX, out toY))
            {
                errorMessage = "UCIの座標はa1～h8で指定してください（例: e2e4）。";
                return false;
            }

            if (input.Length == 5)
            {
                promotion = input[4];
            }
        }
        else
        {
            if (parts.Length != 4 && parts.Length != 5)
            {
                errorMessage = "数値座標は「移動元X 移動元Y 移動先X 移動先Y」の順です。末尾に昇格文字も指定できます。";
                return false;
            }

            if (!int.TryParse(parts[0], out fromX) || !int.TryParse(parts[1], out fromY)
                || !int.TryParse(parts[2], out toX) || !int.TryParse(parts[3], out toY))
            {
                errorMessage = "数値座標は整数で入力してください。";
                return false;
            }

            if (fromX < 0 || fromX > 7 || fromY < 0 || fromY > 7
                || toX < 0 || toX > 7 || toY < 0 || toY > 7)
            {
                errorMessage = "数値座標のXとYは0～7で入力してください。";
                return false;
            }

            if (parts.Length == 5)
            {
                if (parts[4].Length != 1)
                {
                    errorMessage = "昇格はq、r、b、nの1文字で指定してください。";
                    return false;
                }
                promotion = parts[4][0];
            }
        }

        if (promotion != null && promotion != 'q' && promotion != 'r'
            && promotion != 'b' && promotion != 'n')
        {
            errorMessage = "昇格はq、r、b、nのいずれかを指定してください。";
            return false;
        }

        if (fromX == toX && fromY == toY)
        {
            errorMessage = "移動元と移動先は異なる座標を指定してください。";
            return false;
        }

        result = new InputResult(new MoveInput(fromX, fromY, toX, toY, promotion));
        return true;
    }

    // 盤面の座標は白の側から見て左下 (a1) が原点です。a1 → (X=0, Y=0)、h8 → (X=7, Y=7)。
    // 数値座標入力は変換せず、そのままboard[Y, X]用の値として使用します。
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

    // ゲーム管理から渡された非合法手の理由の表示にも使用できます。
    public void ShowError(string message)
    {
        Console.WriteLine($"入力エラー: {message} 再入力してください。");
    }
}
