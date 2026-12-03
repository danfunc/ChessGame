Board board = new Board(CreatePiece);
 
board.Initialize();
 
InputHandler inputHandler = new InputHandler();
 
while (true)
{
Console.Clear();
 
Display.DisplayBoard(board);
 
InputResult result =
inputHandler.ReadInput(PlayerColor.White);
 
if (result.Type == InputType.Quit)
{
break;
}
 
if (result.Type != InputType.Move)
{
continue;
}
 
MoveInput move = result.Move!;
 
Square from =
new Square(move.FromX, move.FromY);
 
Square to =
new Square(move.ToX, move.ToY);
 
if (board.PieceAt(from) == null)
{
Console.WriteLine("移動元に駒がありません");
continue;
}
 
board.CommitMove(from, to);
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