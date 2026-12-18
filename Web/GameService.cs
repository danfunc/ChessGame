using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ChessGame.Web;

public enum OpponentKind
{
    Human,
    Random,
    Db
}

public enum GameStatus
{
    WaitingForOpponent,
    InProgress,
    GameOver
}

public sealed record CreateGameRequest(string? Opponent = null);

public sealed record JoinGameRequest(string? InviteCode);

public sealed record MoveRequest(int FromX, int FromY, int ToX, int ToY);

public sealed record MoveRecord(int FromX, int FromY, int ToX, int ToY);

public sealed record SquarePieceDto(string Kind, string Color);

public sealed record GameStateDto(
    string GameId,
    string Opponent,
    string Status,
    string CurrentTurn,
    string? Winner,
    bool IsDraw,
    string? DrawReason,
    string? ResignedBy,
    bool IsGameOver,
    bool BlackJoined,
    int MoveCount,
    string? YourColor,
    MoveRecord? LastMove,
    SquarePieceDto?[][] Board);

public sealed record CreateGameResponse(
    string GameId,
    string Opponent,
    string Status,
    string CurrentTurn,
    string? Winner,
    bool IsDraw,
    string? DrawReason,
    string? ResignedBy,
    bool IsGameOver,
    bool BlackJoined,
    int MoveCount,
    string YourColor,
    MoveRecord? LastMove,
    SquarePieceDto?[][] Board,
    string SeatToken,
    string? InviteCode);

public sealed record JoinGameResponse(
    string GameId,
    string Opponent,
    string Status,
    string CurrentTurn,
    string? Winner,
    bool IsDraw,
    string? DrawReason,
    string? ResignedBy,
    bool IsGameOver,
    bool BlackJoined,
    int MoveCount,
    string YourColor,
    MoveRecord? LastMove,
    SquarePieceDto?[][] Board,
    string SeatToken);

public sealed record ErrorResponse(string Error);

public sealed record OperationResult(bool Succeeded, int StatusCode, GameStateDto? State, string? ErrorMessage);

public sealed record JoinResult(bool Succeeded, int StatusCode, JoinGameResponse? Response, string? ErrorMessage);

public sealed class GameSession
{
    public string Id { get; }
    public Board Board { get; }
    public Turn Turn { get; }
    public OpponentKind Opponent { get; }
    public GameStatus Status { get; set; }
    public string WhiteToken { get; }
    public string? BlackToken { get; set; }
    public string? InviteCode { get; }
    public bool BlackJoined { get; set; }
    public PlayerColor? Winner { get; set; }
    public bool IsDraw { get; set; }
    public string? DrawReason { get; set; }
    public PlayerColor? ResignedBy { get; set; }
    public MoveRecord? LastMove { get; set; }
    public int MoveCount { get; set; }
    public DateTimeOffset LastStateChangedAt { get; set; }
    public List<RecordedGameMove> History { get; } = new();
    public bool StatsRecorded { get; set; }
    public object SyncRoot { get; } = new();

    public bool IsGameOver => Status == GameStatus.GameOver;

    public GameSession(
        string id,
        Board board,
        Turn turn,
        OpponentKind opponent,
        GameStatus status,
        string whiteToken,
        string? inviteCode,
        bool blackJoined,
        DateTimeOffset createdAt)
    {
        Id = id;
        Board = board;
        Turn = turn;
        Opponent = opponent;
        Status = status;
        WhiteToken = whiteToken;
        InviteCode = inviteCode;
        BlackJoined = blackJoined;
        LastStateChangedAt = createdAt;
    }
}

public sealed class GameManager
{
    public const int DefaultMaxGames = 1000;
    public static readonly TimeSpan WaitingTtl = TimeSpan.FromHours(1);
    public static readonly TimeSpan InProgressTtl = TimeSpan.FromHours(24);
    public static readonly TimeSpan GameOverTtl = TimeSpan.FromHours(1);

    private readonly int _maxGames;
    private readonly TimeProvider _timeProvider;
    private readonly MoveStatsStore _statsStore;
    private readonly IRandomSource _randomSource;
    private readonly ILogger<GameManager> _logger;
    private readonly object _storeLock = new();
    private readonly Dictionary<string, LinkedListNode<GameSession>> _games = new();
    private readonly LinkedList<GameSession> _lruOrder = new();

    public GameManager()
        : this(DefaultMaxGames, TimeProvider.System, new MoveStatsStore(), SharedRandomSource.Instance, NullLogger<GameManager>.Instance)
    {
    }

    public GameManager(int maxGames)
        : this(maxGames, TimeProvider.System, new MoveStatsStore(), SharedRandomSource.Instance, NullLogger<GameManager>.Instance)
    {
    }

    public GameManager(
        int maxGames,
        TimeProvider? timeProvider = null,
        MoveStatsStore? statsStore = null,
        IRandomSource? randomSource = null,
        ILogger<GameManager>? logger = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxGames, 1);
        _maxGames = maxGames;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _statsStore = statsStore ?? new MoveStatsStore();
        _randomSource = randomSource ?? SharedRandomSource.Instance;
        _logger = logger ?? NullLogger<GameManager>.Instance;
    }

    public int MaxGames => _maxGames;

    public int ActiveGameCount
    {
        get
        {
            lock (_storeLock)
            {
                PurgeExpiredGamesLocked(_timeProvider.GetUtcNow());
                return _games.Count;
            }
        }
    }

    public static bool TryParseOpponent(string? raw, out OpponentKind opponent)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            opponent = OpponentKind.Human;
            return true;
        }

        switch (raw.Trim().ToLowerInvariant())
        {
            case "human":
                opponent = OpponentKind.Human;
                return true;
            case "random":
                opponent = OpponentKind.Random;
                return true;
            case "db":
                opponent = OpponentKind.Db;
                return true;
            default:
                opponent = OpponentKind.Human;
                return false;
        }
    }

    public CreateGameResponse CreateGame(OpponentKind opponent = OpponentKind.Human)
    {
        var board = new Board(ChessRulesHelper.CreatePiece);
        board.Initialize();
        var turn = new Turn();
        string id = Guid.NewGuid().ToString("N");
        string whiteToken = GenerateSecretToken(32);
        string? inviteCode = opponent == OpponentKind.Human ? GenerateSecretToken(16) : null;
        GameStatus status = opponent == OpponentKind.Human ? GameStatus.WaitingForOpponent : GameStatus.InProgress;
        bool blackJoined = opponent != OpponentKind.Human;
        DateTimeOffset now = _timeProvider.GetUtcNow();

        var session = new GameSession(id, board, turn, opponent, status, whiteToken, inviteCode, blackJoined, now);

        lock (_storeLock)
        {
            PurgeExpiredGamesLocked(now);
            LinkedListNode<GameSession> node = _lruOrder.AddLast(session);
            _games[id] = node;

            while (_games.Count > _maxGames && _lruOrder.First is LinkedListNode<GameSession> oldest)
            {
                _lruOrder.RemoveFirst();
                _games.Remove(oldest.Value.Id);
            }
        }

        GameStateDto dto = ToDto(session, PlayerColor.White);
        return new CreateGameResponse(
            dto.GameId,
            dto.Opponent,
            dto.Status,
            dto.CurrentTurn,
            dto.Winner,
            dto.IsDraw,
            dto.DrawReason,
            dto.ResignedBy,
            dto.IsGameOver,
            dto.BlackJoined,
            dto.MoveCount,
            PlayerColor.White.ToString(),
            dto.LastMove,
            dto.Board,
            whiteToken,
            inviteCode);
    }

    public JoinResult JoinGame(string gameId, string? inviteCode)
    {
        if (!TryGetSession(gameId, out GameSession? session))
        {
            return new JoinResult(false, StatusCodes.Status404NotFound, null, "指定されたゲームが見つかりません。");
        }

        lock (session.SyncRoot)
        {
            if (session.Opponent != OpponentKind.Human)
            {
                return new JoinResult(false, StatusCodes.Status400BadRequest, null, "この対局は招待参加に対応していません。");
            }

            if (session.IsGameOver)
            {
                return new JoinResult(false, StatusCodes.Status409Conflict, null, "このゲームはすでに終了しています。");
            }

            if (session.BlackJoined)
            {
                return new JoinResult(false, StatusCodes.Status409Conflict, null, "黒の席はすでに埋まっています。");
            }

            if (string.IsNullOrWhiteSpace(inviteCode) || !ConstantTimeEquals(inviteCode.Trim(), session.InviteCode))
            {
                return new JoinResult(false, StatusCodes.Status403Forbidden, null, "招待コードが正しくありません。");
            }

            string blackToken = GenerateSecretToken(32);
            session.BlackToken = blackToken;
            session.BlackJoined = true;
            session.Status = GameStatus.InProgress;
            session.LastStateChangedAt = _timeProvider.GetUtcNow();

            GameStateDto dto = ToDto(session, PlayerColor.Black);
            var response = new JoinGameResponse(
                dto.GameId,
                dto.Opponent,
                dto.Status,
                dto.CurrentTurn,
                dto.Winner,
                dto.IsDraw,
                dto.DrawReason,
                dto.ResignedBy,
                dto.IsGameOver,
                dto.BlackJoined,
                dto.MoveCount,
                PlayerColor.Black.ToString(),
                dto.LastMove,
                dto.Board,
                blackToken);

            return new JoinResult(true, StatusCodes.Status200OK, response, null);
        }
    }

    public GameStateDto? GetGame(string gameId, string? seatToken = null)
    {
        if (!TryGetSession(gameId, out GameSession? session))
        {
            return null;
        }

        lock (session.SyncRoot)
        {
            PlayerColor? yourColor = ResolveSeatColor(session, seatToken);
            return ToDto(session, yourColor);
        }
    }

    public IReadOnlyList<MoveRecord>? GetLegalMoves(string gameId)
    {
        if (!TryGetSession(gameId, out GameSession? session))
        {
            return null;
        }

        lock (session.SyncRoot)
        {
            if (session.IsGameOver)
            {
                return Array.Empty<MoveRecord>();
            }

            return ChessRulesHelper.EnumerateLegalMoves(session.Board, session.Turn.CurrentPlayer);
        }
    }

    public OperationResult MakeMove(string gameId, string? seatToken, MoveRequest request)
    {
        if (!TryGetSession(gameId, out GameSession? session))
        {
            return new OperationResult(false, StatusCodes.Status404NotFound, null, "指定されたゲームが見つかりません。");
        }

        if (string.IsNullOrWhiteSpace(seatToken))
        {
            return new OperationResult(false, StatusCodes.Status401Unauthorized, null, "X-Seat-Token ヘッダが必要です。");
        }

        lock (session.SyncRoot)
        {
            PlayerColor? callerColor = ResolveSeatColor(session, seatToken);
            if (callerColor is null)
            {
                return new OperationResult(false, StatusCodes.Status403Forbidden, null, "有効な席トークンではありません。");
            }

            if (session.Status == GameStatus.WaitingForOpponent)
            {
                return new OperationResult(false, StatusCodes.Status409Conflict, null, "対戦相手の参加を待っています。");
            }

            if (session.IsGameOver)
            {
                return new OperationResult(false, StatusCodes.Status400BadRequest, null, "このゲームはすでに終了しています。");
            }

            if (callerColor.Value != session.Turn.CurrentPlayer)
            {
                return new OperationResult(false, StatusCodes.Status409Conflict, null, "あなたの手番ではありません。");
            }

            if (!IsCoordinateInRange(request.FromX) ||
                !IsCoordinateInRange(request.FromY) ||
                !IsCoordinateInRange(request.ToX) ||
                !IsCoordinateInRange(request.ToY))
            {
                return new OperationResult(false, StatusCodes.Status400BadRequest, null, "座標は 0 から 7 の範囲で指定してください。");
            }

            var from = new Square(request.FromX, request.FromY);
            var to = new Square(request.ToX, request.ToY);

            Piece? selectedPiece = session.Board.PieceAt(from);
            if (selectedPiece is null)
            {
                return new OperationResult(false, StatusCodes.Status400BadRequest, null, "移動元に駒がありません。");
            }

            if (selectedPiece.Color != session.Turn.CurrentPlayer)
            {
                return new OperationResult(false, StatusCodes.Status400BadRequest, null, "自分の駒を選択してください。");
            }

            MoveCheck check = session.Board.CanMove(from, to, session.Turn.CurrentPlayer);
            if (!check.IsLegal)
            {
                return new OperationResult(false, StatusCodes.Status400BadRequest, null, "その移動はできません。");
            }

            ApplyMoveAndEvaluateLocked(session, from, to, callerColor.Value);

            if (!session.IsGameOver &&
                session.Opponent is OpponentKind.Random or OpponentKind.Db &&
                session.Turn.CurrentPlayer == PlayerColor.Black)
            {
                MoveRecord? aiMove = AiMoveSelector.SelectMove(
                    session.Opponent,
                    session.Board,
                    PlayerColor.Black,
                    _statsStore,
                    _randomSource);

                if (aiMove is null)
                {
                    MarkDrawLocked(session, "NoLegalMoves");
                }
                else
                {
                    ApplyMoveAndEvaluateLocked(
                        session,
                        new Square(aiMove.FromX, aiMove.FromY),
                        new Square(aiMove.ToX, aiMove.ToY),
                        PlayerColor.Black);
                }
            }

            return new OperationResult(true, StatusCodes.Status200OK, ToDto(session, callerColor), null);
        }
    }

    public OperationResult Resign(string gameId, string? seatToken)
    {
        if (!TryGetSession(gameId, out GameSession? session))
        {
            return new OperationResult(false, StatusCodes.Status404NotFound, null, "指定されたゲームが見つかりません。");
        }

        if (string.IsNullOrWhiteSpace(seatToken))
        {
            return new OperationResult(false, StatusCodes.Status401Unauthorized, null, "X-Seat-Token ヘッダが必要です。");
        }

        lock (session.SyncRoot)
        {
            PlayerColor? callerColor = ResolveSeatColor(session, seatToken);
            if (callerColor is null)
            {
                return new OperationResult(false, StatusCodes.Status403Forbidden, null, "有効な席トークンではありません。");
            }

            if (session.IsGameOver)
            {
                return new OperationResult(false, StatusCodes.Status400BadRequest, null, "このゲームはすでに終了しています。");
            }

            PlayerColor loser = callerColor.Value;
            session.ResignedBy = loser;
            session.Winner = Judge.Resign(loser);
            session.Status = GameStatus.GameOver;
            session.LastStateChangedAt = _timeProvider.GetUtcNow();
            RecordGameOutcomeOnceLocked(session);

            return new OperationResult(true, StatusCodes.Status200OK, ToDto(session, callerColor), null);
        }
    }

    public int PurgeExpiredGames()
    {
        lock (_storeLock)
        {
            return PurgeExpiredGamesLocked(_timeProvider.GetUtcNow());
        }
    }

    private void ApplyMoveAndEvaluateLocked(GameSession session, Square from, Square to, PlayerColor mover)
    {
        string positionKey = ChessRulesHelper.BuildPositionKey(session.Board, mover);
        string moveKey = ChessRulesHelper.ToMoveKey(from, to);
        session.History.Add(new RecordedGameMove(positionKey, moveKey, mover));

        session.Board.CommitMove(from, to);
        session.LastMove = new MoveRecord(from.X, from.Y, to.X, to.Y);
        session.MoveCount++;
        session.Turn.NextTurn();
        session.LastStateChangedAt = _timeProvider.GetUtcNow();

        PlayerColor? winner = Judge.CheckWinner(session.Board);
        if (winner is not null)
        {
            session.Winner = winner;
            session.Status = GameStatus.GameOver;
            RecordGameOutcomeOnceLocked(session);
            return;
        }

        List<MoveRecord> nextLegalMoves = ChessRulesHelper.EnumerateLegalMoves(session.Board, session.Turn.CurrentPlayer);
        if (nextLegalMoves.Count == 0)
        {
            MarkDrawLocked(session, "NoLegalMoves");
        }
    }

    private void MarkDrawLocked(GameSession session, string reason)
    {
        session.IsDraw = true;
        session.DrawReason = reason;
        session.Status = GameStatus.GameOver;
        session.LastStateChangedAt = _timeProvider.GetUtcNow();
        RecordGameOutcomeOnceLocked(session);
    }

    private void RecordGameOutcomeOnceLocked(GameSession session)
    {
        if (session.StatsRecorded)
        {
            return;
        }

        session.StatsRecorded = true;
        try
        {
            _statsStore.RecordGame(session.History, session.Winner);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected failure recording stats for game {GameId}.", session.Id);
        }
    }

    private bool TryGetSession(string gameId, [NotNullWhen(true)] out GameSession? session)
    {
        lock (_storeLock)
        {
            PurgeExpiredGamesLocked(_timeProvider.GetUtcNow());

            if (!_games.TryGetValue(gameId, out LinkedListNode<GameSession>? node))
            {
                session = null;
                return false;
            }

            _lruOrder.Remove(node);
            _lruOrder.AddLast(node);
            session = node.Value;
            return true;
        }
    }

    private int PurgeExpiredGamesLocked(DateTimeOffset now)
    {
        int removed = 0;
        LinkedListNode<GameSession>? current = _lruOrder.First;
        while (current is not null)
        {
            LinkedListNode<GameSession>? next = current.Next;
            GameSession session = current.Value;

            bool lockTaken = false;
            bool expired = false;
            try
            {
                Monitor.TryEnter(session.SyncRoot, ref lockTaken);
                if (!lockTaken)
                {
                    current = next;
                    continue;
                }

                TimeSpan ttl = session.Status switch
                {
                    GameStatus.WaitingForOpponent => WaitingTtl,
                    GameStatus.InProgress => InProgressTtl,
                    GameStatus.GameOver => GameOverTtl,
                    _ => InProgressTtl
                };
                expired = now - session.LastStateChangedAt >= ttl;
            }
            finally
            {
                if (lockTaken)
                {
                    Monitor.Exit(session.SyncRoot);
                }
            }

            if (expired)
            {
                _lruOrder.Remove(current);
                _games.Remove(session.Id);
                removed++;
            }

            current = next;
        }

        return removed;
    }

    private static PlayerColor? ResolveSeatColor(GameSession session, string? seatToken)
    {
        if (string.IsNullOrWhiteSpace(seatToken))
        {
            return null;
        }

        string trimmed = seatToken.Trim();
        if (ConstantTimeEquals(trimmed, session.WhiteToken))
        {
            return PlayerColor.White;
        }

        if (session.Opponent == OpponentKind.Human &&
            session.BlackJoined &&
            ConstantTimeEquals(trimmed, session.BlackToken))
        {
            return PlayerColor.Black;
        }

        return null;
    }

    private static bool ConstantTimeEquals(string? left, string? right)
    {
        if (string.IsNullOrEmpty(left) || string.IsNullOrEmpty(right))
        {
            return false;
        }

        byte[] leftBytes = Encoding.UTF8.GetBytes(left);
        byte[] rightBytes = Encoding.UTF8.GetBytes(right);
        return CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
    }

    private static string GenerateSecretToken(int numBytes)
    {
        return Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(numBytes));
    }

    private static bool IsCoordinateInRange(int value) => value is >= 0 and <= 7;

    private static GameStateDto ToDto(GameSession session, PlayerColor? yourColor)
    {
        var boardRows = new SquarePieceDto?[8][];
        for (int y = 0; y < 8; y++)
        {
            var row = new SquarePieceDto?[8];
            for (int x = 0; x < 8; x++)
            {
                var sq = new Square(x, y);
                Piece? piece = session.Board.PieceAt(sq);
                PieceKind? kind = session.Board.KindAt(sq);
                if (piece is not null && kind is not null)
                {
                    row[x] = new SquarePieceDto(kind.Value.ToString(), piece.Color.ToString());
                }
            }

            boardRows[y] = row;
        }

        return new GameStateDto(
            session.Id,
            FormatOpponent(session.Opponent),
            session.Status.ToString(),
            session.Turn.CurrentPlayer.ToString(),
            session.Winner?.ToString(),
            session.IsDraw,
            session.DrawReason,
            session.ResignedBy?.ToString(),
            session.IsGameOver,
            session.BlackJoined,
            session.MoveCount,
            yourColor?.ToString(),
            session.LastMove,
            boardRows);
    }

    public static string FormatOpponent(OpponentKind opponent)
    {
        return opponent switch
        {
            OpponentKind.Human => "human",
            OpponentKind.Random => "random",
            OpponentKind.Db => "db",
            _ => "human"
        };
    }
}
