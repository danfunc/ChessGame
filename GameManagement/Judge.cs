public static class Judge
{
    // ChessRules はキングを取る手を返さないので、勝敗はチェックメイトで決まる。
    public static GameStatus Evaluate(IBoard board, PlayerColor toMove)
    {
        bool inCheck = board.IsInCheck(toMove);
        if (board.HasLegalMove(toMove))
        {
            return inCheck ? GameStatus.Check : GameStatus.Ongoing;
        }

        return inCheck ? GameStatus.Checkmate : GameStatus.Stalemate;
    }

    public static PlayerColor Resign(PlayerColor loser)
    {
        return ChessRules.Opponent(loser);
    }
}
