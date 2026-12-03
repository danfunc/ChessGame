Board board = new Board(CreatePiece);

board.Initialize();

Display.DisplayBoard(board);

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