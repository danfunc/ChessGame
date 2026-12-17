using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ChessGame.Web;

public interface IRandomSource
{
    int Next(int maxValue);
}

public sealed class SharedRandomSource : IRandomSource
{
    public static SharedRandomSource Instance { get; } = new();

    private SharedRandomSource()
    {
    }

    public int Next(int maxValue) => Random.Shared.Next(maxValue);
}

public sealed class SeededRandomSource : IRandomSource
{
    private readonly Random _random;
    private readonly object _sync = new();

    public SeededRandomSource(int seed)
    {
        _random = new Random(seed);
    }

    public int Next(int maxValue)
    {
        lock (_sync)
        {
            return _random.Next(maxValue);
        }
    }
}

public sealed record MoveStatEntry(long Wins, long Draws, long Losses, long Count)
{
    public double Score => (Wins + 0.5 * Draws + 1.0) / (Count + 2.0);
}

public sealed record RecordedGameMove(string PositionKey, string MoveKey, PlayerColor Mover);

public sealed class MoveStatsStore
{
    private readonly string _dbPath;
    private readonly string _connectionString;
    private readonly ILogger<MoveStatsStore> _logger;
    private readonly object _schemaLock = new();
    private bool _schemaInitialized;

    public string DbPath => _dbPath;

    public MoveStatsStore(string? dbPath = null, ILogger<MoveStatsStore>? logger = null)
    {
        _dbPath = ResolveDbPath(dbPath);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();
        _logger = logger ?? NullLogger<MoveStatsStore>.Instance;
    }

    public static string ResolveDbPath(string? configuredPath = null)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            return configuredPath.Trim();
        }

        string? envPath = Environment.GetEnvironmentVariable("CHESS_DB_PATH");
        if (!string.IsNullOrWhiteSpace(envPath))
        {
            return envPath.Trim();
        }

        return Path.Combine(Path.GetTempPath(), "chessgame-web", "chess.db");
    }

    public bool EnsureInitialized()
    {
        lock (_schemaLock)
        {
            if (_schemaInitialized)
            {
                return true;
            }

            try
            {
                string? directory = Path.GetDirectoryName(_dbPath);
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                using var connection = OpenConnection();
                using SqliteCommand cmd = connection.CreateCommand();
                cmd.CommandText = """
                    PRAGMA journal_mode=WAL;
                    PRAGMA busy_timeout=5000;
                    CREATE TABLE IF NOT EXISTS move_stats (
                        position_key TEXT NOT NULL,
                        move_key TEXT NOT NULL,
                        wins INTEGER NOT NULL DEFAULT 0,
                        draws INTEGER NOT NULL DEFAULT 0,
                        losses INTEGER NOT NULL DEFAULT 0,
                        count INTEGER NOT NULL DEFAULT 0,
                        PRIMARY KEY (position_key, move_key)
                    );
                    """;
                cmd.ExecuteNonQuery();
                _schemaInitialized = true;
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to initialize SQLite database at {DbPath}.", _dbPath);
                return false;
            }
        }
    }

    public bool IsEmpty()
    {
        if (!EnsureInitialized())
        {
            return false;
        }

        try
        {
            using var connection = OpenConnection();
            using SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT EXISTS(SELECT 1 FROM move_stats LIMIT 1);";
            long exists = Convert.ToInt64(cmd.ExecuteScalar());
            return exists == 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to check whether SQLite database at {DbPath} is empty.", _dbPath);
            return false;
        }
    }

    public Dictionary<string, MoveStatEntry> GetMoveStats(string positionKey)
    {
        var result = new Dictionary<string, MoveStatEntry>(StringComparer.Ordinal);
        if (!EnsureInitialized())
        {
            return result;
        }

        try
        {
            using var connection = OpenConnection();
            using SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = """
                SELECT move_key, wins, draws, losses, count
                FROM move_stats
                WHERE position_key = $positionKey;
                """;
            cmd.Parameters.AddWithValue("$positionKey", positionKey);

            using SqliteDataReader reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                string moveKey = reader.GetString(0);
                long wins = reader.GetInt64(1);
                long draws = reader.GetInt64(2);
                long losses = reader.GetInt64(3);
                long count = reader.GetInt64(4);
                result[moveKey] = new MoveStatEntry(wins, draws, losses, count);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to read move stats for position from SQLite database at {DbPath}.", _dbPath);
        }

        return result;
    }

    public MoveStatEntry? GetMoveStat(string positionKey, string moveKey)
    {
        if (!EnsureInitialized())
        {
            return null;
        }

        try
        {
            using var connection = OpenConnection();
            using SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = """
                SELECT wins, draws, losses, count
                FROM move_stats
                WHERE position_key = $positionKey AND move_key = $moveKey;
                """;
            cmd.Parameters.AddWithValue("$positionKey", positionKey);
            cmd.Parameters.AddWithValue("$moveKey", moveKey);

            using SqliteDataReader reader = cmd.ExecuteReader();
            if (!reader.Read())
            {
                return null;
            }

            return new MoveStatEntry(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetInt64(2),
                reader.GetInt64(3));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to read move stat from SQLite database at {DbPath}.", _dbPath);
            return null;
        }
    }

    public void RecordGame(IReadOnlyList<RecordedGameMove> moves, PlayerColor? winner)
    {
        if (moves.Count == 0)
        {
            return;
        }

        if (!EnsureInitialized())
        {
            return;
        }

        try
        {
            using var connection = OpenConnection();
            using SqliteTransaction transaction = connection.BeginTransaction();
            using SqliteCommand cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = """
                INSERT INTO move_stats (position_key, move_key, wins, draws, losses, count)
                VALUES ($positionKey, $moveKey, $wins, $draws, $losses, 1)
                ON CONFLICT(position_key, move_key) DO UPDATE SET
                    wins = wins + excluded.wins,
                    draws = draws + excluded.draws,
                    losses = losses + excluded.losses,
                    count = count + 1;
                """;

            SqliteParameter posParam = cmd.Parameters.Add("$positionKey", SqliteType.Text);
            SqliteParameter moveParam = cmd.Parameters.Add("$moveKey", SqliteType.Text);
            SqliteParameter winsParam = cmd.Parameters.Add("$wins", SqliteType.Integer);
            SqliteParameter drawsParam = cmd.Parameters.Add("$draws", SqliteType.Integer);
            SqliteParameter lossesParam = cmd.Parameters.Add("$losses", SqliteType.Integer);

            foreach (RecordedGameMove move in moves)
            {
                long win = 0;
                long draw = 0;
                long loss = 0;

                if (winner is null)
                {
                    draw = 1;
                }
                else if (winner.Value == move.Mover)
                {
                    win = 1;
                }
                else
                {
                    loss = 1;
                }

                posParam.Value = move.PositionKey;
                moveParam.Value = move.MoveKey;
                winsParam.Value = win;
                drawsParam.Value = draw;
                lossesParam.Value = loss;
                cmd.ExecuteNonQuery();
            }

            transaction.Commit();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to persist game move stats to SQLite database at {DbPath}.", _dbPath);
        }
    }

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using SqliteCommand pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA busy_timeout=5000;";
        pragma.ExecuteNonQuery();
        return connection;
    }
}
