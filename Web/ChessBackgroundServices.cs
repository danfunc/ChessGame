using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ChessGame.Web;

public sealed class GameCleanupHostedService : BackgroundService
{
    public static readonly TimeSpan TimeoutSweepInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan CleanupInterval = TimeSpan.FromMinutes(5);
    private readonly GameManager _gameManager;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<GameCleanupHostedService> _logger;

    public GameCleanupHostedService(
        GameManager gameManager,
        TimeProvider timeProvider,
        ILogger<GameCleanupHostedService> logger)
    {
        _gameManager = gameManager;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        DateTimeOffset lastCleanup = _timeProvider.GetUtcNow();
        using var timer = new PeriodicTimer(TimeoutSweepInterval, _timeProvider);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken))
                {
                    break;
                }

                int swept = _gameManager.SweepTimeouts();
                if (swept > 0)
                {
                    _logger.LogInformation("Swept {Count} timed-out or expired game sessions.", swept);
                }

                DateTimeOffset now = _timeProvider.GetUtcNow();
                if (now - lastCleanup >= CleanupInterval)
                {
                    lastCleanup = now;
                    int purged = _gameManager.PurgeExpiredGames();
                    if (purged > 0)
                    {
                        _logger.LogInformation("Purged {Count} expired game sessions.", purged);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error during expired game session cleanup.");
            }
        }
    }
}

public sealed record SeedOptions(int SeedGames);

public sealed class DbSeederHostedService : BackgroundService
{
    public const int DefaultMaxSeedPlies = 300;

    private readonly MoveStatsStore _statsStore;
    private readonly IRandomSource _randomSource;
    private readonly int _seedGames;
    private readonly ILogger<DbSeederHostedService> _logger;

    public DbSeederHostedService(
        MoveStatsStore statsStore,
        IRandomSource randomSource,
        SeedOptions options,
        ILogger<DbSeederHostedService> logger)
    {
        _statsStore = statsStore;
        _randomSource = randomSource;
        _seedGames = options.SeedGames;
        _logger = logger;
    }

    public static int ResolveSeedGameCount(int? overrideSeedGames = null)
    {
        if (overrideSeedGames.HasValue)
        {
            return Math.Max(0, overrideSeedGames.Value);
        }

        string? envValue = Environment.GetEnvironmentVariable("CHESS_SEED_GAMES");
        if (int.TryParse(envValue, out int parsed) && parsed > 0)
        {
            return parsed;
        }

        return 0;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();

        if (_seedGames <= 0 || stoppingToken.IsCancellationRequested)
        {
            return;
        }

        try
        {
            await Task.Run(() => SeedIfEmpty(_seedGames, DefaultMaxSeedPlies, stoppingToken), stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Background DB seeding failed.");
        }
    }

    public int SeedIfEmpty(int gameCount, int maxPlies = DefaultMaxSeedPlies, CancellationToken cancellationToken = default)
    {
        if (gameCount <= 0 || !_statsStore.EnsureInitialized() || !_statsStore.IsEmpty())
        {
            return 0;
        }

        int seeded = 0;
        for (int g = 0; g < gameCount; g++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            var board = new Board(ChessRulesHelper.CreatePiece);
            board.Initialize();
            var turn = new Turn();
            var history = new List<RecordedGameMove>();
            PlayerColor? winner = null;

            for (int ply = 0; ply < maxPlies; ply++)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return seeded;
                }

                PlayerColor player = turn.CurrentPlayer;
                List<MoveRecord> legalMoves = ChessRulesHelper.EnumerateLegalMoves(board, player);
                if (legalMoves.Count == 0)
                {
                    winner = board.IsInCheck(player) ? ChessRules.Opponent(player) : null;
                    break;
                }

                MoveRecord chosen = legalMoves[_randomSource.Next(legalMoves.Count)];
                string positionKey = ChessRulesHelper.BuildPositionKey(board, player);
                string moveKey = ChessRulesHelper.ToMoveKey(chosen);
                history.Add(new RecordedGameMove(positionKey, moveKey, player));

                ChessRulesHelper.TryParsePromotion(chosen.Promotion, out PieceKind? promotion);
                board.CommitMove(
                    new Square(chosen.FromX, chosen.FromY),
                    new Square(chosen.ToX, chosen.ToY),
                    promotion);
                turn.NextTurn();
            }

            _statsStore.RecordGame(history, winner);
            seeded++;
        }

        _logger.LogInformation("Seeded {SeededCount} random self-play games into SQLite DB.", seeded);
        return seeded;
    }
}
