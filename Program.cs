Board board = new Board(CreatePiece);

board.Initialize();

InputHandler inputHandler = new InputHandler();

Turn turn = new Turn();

while (true)
{
    Console.Clear();
    // 手番の側の駒が画面の下に来るように表示する。
    Display.DisplayBoard(board, turn.CurrentPlayer);
    Console.WriteLine();
    Console.WriteLine($"{turn.CurrentPlayer}のターンです");
    if (board.IsInCheck(turn.CurrentPlayer))
    {
        Console.WriteLine("チェックされています");
    }
    Console.WriteLine("qを押すと投了をして、ゲーム終了");

    InputResult result = inputHandler.ReadInput(turn.CurrentPlayer);

    
    if (result.Type == InputType.Quit)
    {
        PlayerColor winner = Judge.Resign(turn.CurrentPlayer);

        Console.WriteLine($"{turn.CurrentPlayer}が投了しました");
        Console.WriteLine($"{winner}の勝利です");
        Console.WriteLine("Enterキーで終了");
        Console.ReadLine();

        break;
    }

    if (result.Type != InputType.Move)
    {
        continue;
    }
    MoveInput move = result.Move!;

    Square from = new Square(move.FromX, move.FromY);
    Square to = new Square(move.ToX, move.ToY);

    Piece? selectedPiece = board.PieceAt(from);
   
    if(selectedPiece == null)
    {
        Console.WriteLine("移動元に駒がありません");
        Console.ReadKey();
        continue;
    }
     if(selectedPiece.Color != turn.CurrentPlayer)
    {
        Console.WriteLine("自分の駒を選択してください");
        Console.ReadKey();
        continue;
    }


    MoveCheck check = board.CanMove(from, to, turn.CurrentPlayer);
    if(!check.IsLegal)
    {
        Console.WriteLine("その移動はできません");
        Console.ReadKey();
        continue;
    }
    
    board.CommitMove(from, to, ToPieceKind(move.Promotion));

    turn.NextTurn();

    GameStatus status = Judge.Evaluate(board, turn.CurrentPlayer);
    if (status is GameStatus.Checkmate or GameStatus.Stalemate)
    {
        Console.Clear();
        Display.DisplayBoard(board, turn.CurrentPlayer);
        Console.WriteLine(status == GameStatus.Checkmate
            ? $"チェックメイト。{Judge.Resign(turn.CurrentPlayer)}の勝利です"
            : "ステイルメイト。引き分けです");
        Console.WriteLine("Enterキーで終了");
        Console.ReadLine();
        break;
    }
}


static Piece CreatePiece(PieceKind kind, PlayerColor color)
{
    return kind switch
    {
        PieceKind.Pawn => new Pawn(color),
        PieceKind.Rook => new Rook(color),
        PieceKind.Knight => new Knight(color),
        PieceKind.Bishop => new Bishop(color),
        PieceKind.Queen => new Queen(color),
        PieceKind.King => new King(color),
        _ => throw new ArgumentException("Unknown piece kind")
    };
}

static PieceKind? ToPieceKind(char? promotion) => promotion switch
{
    'q' => PieceKind.Queen,
    'r' => PieceKind.Rook,
    'b' => PieceKind.Bishop,
    'n' => PieceKind.Knight,
    _ => null
};
