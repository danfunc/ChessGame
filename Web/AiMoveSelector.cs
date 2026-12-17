namespace ChessGame.Web;

public static class AiMoveSelector
{
    private const double UnrecordedScore = 0.5;
    private const double TieEpsilon = 1e-12;

    public static MoveRecord? SelectMove(
        OpponentKind opponent,
        Board board,
        PlayerColor aiColor,
        MoveStatsStore statsStore,
        IRandomSource random)
    {
        List<MoveRecord> legalMoves = ChessRulesHelper.EnumerateLegalMoves(board, aiColor);
        if (legalMoves.Count == 0)
        {
            return null;
        }

        if (opponent == OpponentKind.Random)
        {
            return legalMoves[random.Next(legalMoves.Count)];
        }

        if (opponent == OpponentKind.Db)
        {
            string positionKey = ChessRulesHelper.BuildPositionKey(board, aiColor);
            Dictionary<string, MoveStatEntry> stats = statsStore.GetMoveStats(positionKey);

            double maxScore = double.NegativeInfinity;
            var bestMoves = new List<MoveRecord>();

            foreach (MoveRecord move in legalMoves)
            {
                string moveKey = ChessRulesHelper.ToMoveKey(move);
                double score = stats.TryGetValue(moveKey, out MoveStatEntry? entry)
                    ? entry.Score
                    : UnrecordedScore;

                if (score > maxScore + TieEpsilon)
                {
                    maxScore = score;
                    bestMoves.Clear();
                    bestMoves.Add(move);
                }
                else if (Math.Abs(score - maxScore) <= TieEpsilon)
                {
                    bestMoves.Add(move);
                }
            }

            return bestMoves[random.Next(bestMoves.Count)];
        }

        throw new ArgumentOutOfRangeException(nameof(opponent), opponent, "Opponent is not an AI mode.");
    }
}
