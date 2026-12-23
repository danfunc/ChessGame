using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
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

public readonly record struct TimeControlSpec(string Name, long InitialMs, long IncrementMs)
{
    public static readonly TimeControlSpec FiveZero = new("5+0", 5 * 60 * 1000L, 0L);
    public static readonly TimeControlSpec TenZero = new("10+0", 10 * 60 * 1000L, 0L);
    public static readonly TimeControlSpec FifteenTen = new("15+10", 15 * 60 * 1000L, 10 * 1000L);
}

public sealed record CreateGameRequest(string? Opponent = null, string? PlayerName = null, string? TimeControl = null);

public sealed record JoinGameRequest(string? InviteCode, string? PlayerName = null);

public sealed record QuickMatchRequest(string? PlayerName = null, string? TimeControl = null);

public sealed record JoinLobbyRequest(string? PlayerName = null);

public sealed record MoveRequest(int FromX, int FromY, int ToX, int ToY, string? Promotion = null);

public sealed record MoveRecord(
    int FromX,
    int FromY,
    int ToX,
    int ToY,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Promotion = null);

public sealed record SquarePieceDto(string Kind, string Color);

public sealed record LobbyGameDto(
    string GameId,
    string WhiteName,
    long WaitingSeconds,
    DateTimeOffset CreatedAt,
    string TimeControl);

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
    SquarePieceDto?[][] Board,
    bool IsPublic,
    string WhiteName,
    string? BlackName,
    DateTimeOffset CreatedAt,
    string? TimeControl,
    long? WhiteRemainingMs,
    long? BlackRemainingMs,
    string? ClockRunningFor,
    DateTimeOffset? FirstMoveDeadline,
    DateTimeOffset ServerNow,
    string? EndReason,
    bool InCheck,
    IReadOnlyList<MoveRecord> LegalMoves,
    long Version);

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
    string? InviteCode,
    bool IsPublic,
    string WhiteName,
    string? BlackName,
    DateTimeOffset CreatedAt,
    string? TimeControl,
    long? WhiteRemainingMs,
    long? BlackRemainingMs,
    string? ClockRunningFor,
    DateTimeOffset? FirstMoveDeadline,
    DateTimeOffset ServerNow,
    string? EndReason,
    bool InCheck,
    IReadOnlyList<MoveRecord> LegalMoves,
    long Version);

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
    string SeatToken,
    bool IsPublic,
    string WhiteName,
    string? BlackName,
    DateTimeOffset CreatedAt,
    string? TimeControl,
    long? WhiteRemainingMs,
    long? BlackRemainingMs,
    string? ClockRunningFor,
    DateTimeOffset? FirstMoveDeadline,
    DateTimeOffset ServerNow,
    string? EndReason,
    bool InCheck,
    IReadOnlyList<MoveRecord> LegalMoves,
    long Version);

public sealed record QuickMatchResponse(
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
    bool IsPublic,
    string WhiteName,
    string? BlackName,
    DateTimeOffset CreatedAt,
    string? TimeControl,
    long? WhiteRemainingMs,
    long? BlackRemainingMs,
    string? ClockRunningFor,
    DateTimeOffset? FirstMoveDeadline,
    DateTimeOffset ServerNow,
    string? EndReason,
    bool InCheck,
    IReadOnlyList<MoveRecord> LegalMoves,
    long Version);

public sealed record CancelGameResponse(string GameId, bool Canceled);

public sealed record ErrorResponse(
    string Error,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GameStateDto? State = null);

public sealed record OperationResult(bool Succeeded, int StatusCode, GameStateDto? State, string? ErrorMessage);

public sealed record JoinResult(bool Succeeded, int StatusCode, JoinGameResponse? Response, string? ErrorMessage);

public sealed record CancelResult(bool Succeeded, int StatusCode, CancelGameResponse? Response, string? ErrorMessage);

public sealed class GameSession
{
    public string Id { get; }
    public Board Board { get; }
    public Turn Turn { get; }
    public OpponentKind Opponent { get; }
    public bool IsPublic { get; }
    public bool IsQuickMatch { get; }
    public TimeControlSpec? TimeControl { get; }
    public long? WhiteRemainingMs { get; set; }
    public long? BlackRemainingMs { get; set; }
    public bool WhiteFirstMoveDone { get; set; }
    public bool BlackFirstMoveDone { get; set; }
    public DateTimeOffset? FirstMoveDeadline { get; set; }
    public DateTimeOffset? ClockStartedAt { get; set; }
    public string? EndReason { get; set; }
    public DateTimeOffset CreatedAt { get; }
    public long CreatedSequence { get; }
    public GameStatus Status { get; set; }
    public string WhiteToken { get; }
    public string? BlackToken { get; set; }
    public string? InviteCode { get; }
    public bool BlackJoined { get; set; }
    public string WhiteName { get; set; }
    public string? BlackName { get; set; }
    public DateTimeOffset LastWhiteHeartbeatAt { get; set; }
    public bool IsCanceled { get; set; }
    public PlayerColor? Winner { get; set; }
    public bool IsDraw { get; set; }
    public string? DrawReason { get; set; }
    public PlayerColor? ResignedBy { get; set; }
    public MoveRecord? LastMove { get; set; }
    public int MoveCount { get; set; }

    /// <summary>手番の側の合法手。着手のたびに計算し直す。</summary>
    public IReadOnlyList<MoveRecord> LegalMoves { get; set; }

    /// <summary>手番の側のキングが攻撃されているか。</summary>
    public bool InCheck { get; set; }

    public DateTimeOffset LastStateChangedAt { get; private set; }

    /// <summary>応答に出る状態が変わるたびに増える番号。ETag と変更通知に使う。</summary>
    public long Version { get; private set; } = 1;

    public GameChangeFeed Changes { get; } = new();
    public List<RecordedGameMove> History { get; } = new();
    public bool StatsRecorded { get; set; }
    public object SyncRoot { get; } = new();

    public bool IsGameOver => Status == GameStatus.GameOver;

    /// <summary><see cref="SyncRoot"/> を持ったまま呼ぶ。通知を受けた側の読み取りは、変更が終わるまで待たされる。</summary>
    public void MarkChanged(DateTimeOffset at)
    {
        LastStateChangedAt = at;
        Version++;
        Changes.Publish(Version);
    }

    public GameSession(
        string id,
        Board board,
        Turn turn,
        OpponentKind opponent,
        GameStatus status,
        string whiteToken,
        string? inviteCode,
        bool blackJoined,
        DateTimeOffset createdAt,
        bool isPublic = false,
        string whiteName = GameManager.DefaultPlayerName,
        string? blackName = null,
        long createdSequence = 0,
        bool isQuickMatch = false,
        TimeControlSpec? timeControl = null)
    {
        Id = id;
        Board = board;
        Turn = turn;
        Opponent = opponent;
        IsPublic = isPublic;
        IsQuickMatch = isQuickMatch;
        TimeControl = timeControl;
        WhiteRemainingMs = timeControl?.InitialMs;
        BlackRemainingMs = timeControl?.InitialMs;
        CreatedAt = createdAt;
        CreatedSequence = createdSequence;
        Status = status;
        WhiteToken = whiteToken;
        InviteCode = inviteCode;
        BlackJoined = blackJoined;
        WhiteName = whiteName;
        BlackName = blackName;
        LastWhiteHeartbeatAt = createdAt;
        LastStateChangedAt = createdAt;
        LegalMoves = ChessRulesHelper.EnumerateLegalMoves(board, turn.CurrentPlayer);
        InCheck = board.IsInCheck(turn.CurrentPlayer);
    }
}

public sealed class GameManager
{
    public const int DefaultMaxGames = 1000;
    public const string DefaultPlayerName = "ゲスト";
    public const int MaxPlayerNameLength = 20;
    public const string DefaultTimeControl = "10+0";
    public static readonly TimeSpan FirstMoveTimeout = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan QuickMatchSearchTimeout = TimeSpan.FromMinutes(3);
    // Chrome は裏に回ったタブのタイマーを 5 分後から 1 分に 1 回まで絞るため、
    // 30 秒だと裏で待っている人が一覧と自動マッチングから断続的に消えるのを防ぐ目的で 75 秒にする。
    public static readonly TimeSpan LobbyPresenceTimeout = TimeSpan.FromSeconds(75);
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
    private long _nextCreatedSequence;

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

    public static bool TryParseTimeControl(string? raw, out TimeControlSpec spec)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            spec = TimeControlSpec.TenZero;
            return true;
        }

        switch (raw.Trim())
        {
            case "5+0":
                spec = TimeControlSpec.FiveZero;
                return true;
            case "10+0":
                spec = TimeControlSpec.TenZero;
                return true;
            case "15+10":
                spec = TimeControlSpec.FifteenTen;
                return true;
            default:
                spec = default;
                return false;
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

    public static string NormalizePlayerName(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return DefaultPlayerName;
        }

        var filtered = new StringBuilder(raw.Length);
        int i = 0;
        while (i < raw.Length)
        {
            if (Rune.TryGetRuneAt(raw, i, out Rune rune))
            {
                if (!Rune.IsControl(rune))
                {
                    filtered.Append(rune.ToString());
                }

                i += rune.Utf16SequenceLength;
            }
            else
            {
                // Skip unpaired UTF-16 surrogates
                i++;
            }
        }

        string trimmed = filtered.ToString().Trim();
        if (trimmed.Length == 0)
        {
            return DefaultPlayerName;
        }

        var truncated = new StringBuilder(Math.Min(trimmed.Length, MaxPlayerNameLength * 2));
        int count = 0;
        foreach (Rune rune in trimmed.EnumerateRunes())
        {
            if (count >= MaxPlayerNameLength)
            {
                break;
            }

            truncated.Append(rune.ToString());
            count++;
        }

        string result = truncated.ToString().Trim();
        return result.Length == 0 ? DefaultPlayerName : result;
    }

    public CreateGameResponse CreateGame(OpponentKind opponent = OpponentKind.Human, string? playerName = null, TimeControlSpec? timeControl = null)
    {
        var board = new Board(ChessRulesHelper.CreatePiece);
        board.Initialize();
        var turn = new Turn();
        string id = Guid.NewGuid().ToString("N");
        string whiteToken = GenerateSecretToken(32);
        string? inviteCode = opponent == OpponentKind.Human ? GenerateSecretToken(16) : null;
        GameStatus status = opponent == OpponentKind.Human ? GameStatus.WaitingForOpponent : GameStatus.InProgress;
        bool blackJoined = opponent != OpponentKind.Human;
        string whiteName = NormalizePlayerName(playerName);
        string? blackName = FormatAiBlackName(opponent);
        TimeControlSpec? resolvedTimeControl = opponent == OpponentKind.Human
            ? (timeControl ?? TimeControlSpec.TenZero)
            : null;

        GameSession session;
        GameStateDto dto;
        lock (_storeLock)
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            PurgeExpiredGamesLocked(now);
            session = new GameSession(
                id,
                board,
                turn,
                opponent,
                status,
                whiteToken,
                inviteCode,
                blackJoined,
                now,
                isPublic: false,
                whiteName: whiteName,
                blackName: blackName,
                createdSequence: ++_nextCreatedSequence,
                isQuickMatch: false,
                timeControl: resolvedTimeControl);

            LinkedListNode<GameSession> node = _lruOrder.AddLast(session);
            _games[id] = node;
            EvictOverflowLocked();
            dto = ToDto(session, PlayerColor.White, now);
        }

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
            inviteCode,
            dto.IsPublic,
            dto.WhiteName,
            dto.BlackName,
            dto.CreatedAt,
            dto.TimeControl,
            dto.WhiteRemainingMs,
            dto.BlackRemainingMs,
            dto.ClockRunningFor,
            dto.FirstMoveDeadline,
            dto.ServerNow,
            dto.EndReason,
            dto.InCheck,
            dto.LegalMoves,
            dto.Version);
    }

    public JoinResult JoinGame(string gameId, string? inviteCode, string? playerName = null)
    {
        string normalizedName = NormalizePlayerName(playerName);

        if (!TryGetSession(gameId, out GameSession? session))
        {
            return new JoinResult(false, StatusCodes.Status404NotFound, null, "指定されたゲームが見つかりません。");
        }

        lock (session.SyncRoot)
        {
            if (session.IsCanceled)
            {
                return new JoinResult(false, StatusCodes.Status404NotFound, null, "指定されたゲームが見つかりません。");
            }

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

            DateTimeOffset now = _timeProvider.GetUtcNow();
            string blackToken = GenerateSecretToken(32);
            session.BlackToken = blackToken;
            session.BlackJoined = true;
            session.BlackName = normalizedName;
            session.Status = GameStatus.InProgress;
            session.MarkChanged(now);
            session.FirstMoveDeadline = now + FirstMoveTimeout;
            session.ClockStartedAt = null;

            GameStateDto dto = ToDto(session, PlayerColor.Black, now);
            return new JoinResult(true, StatusCodes.Status200OK, ToJoinGameResponse(dto, blackToken), null);
        }
    }

    public QuickMatchResponse QuickMatch(string? playerName = null, TimeControlSpec? timeControl = null)
    {
        string normalizedName = NormalizePlayerName(playerName);
        TimeControlSpec resolvedTimeControl = timeControl ?? TimeControlSpec.TenZero;

        lock (_storeLock)
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            PurgeExpiredGamesLocked(now);

            var candidates = new List<LinkedListNode<GameSession>>();
            for (LinkedListNode<GameSession>? current = _lruOrder.First; current is not null; current = current.Next)
            {
                if (current.Value.IsPublic)
                {
                    candidates.Add(current);
                }
            }

            candidates.Sort(static (a, b) =>
            {
                int cmp = a.Value.CreatedAt.CompareTo(b.Value.CreatedAt);
                return cmp != 0 ? cmp : a.Value.CreatedSequence.CompareTo(b.Value.CreatedSequence);
            });

            foreach (LinkedListNode<GameSession> candidate in candidates)
            {
                GameSession session = candidate.Value;
                lock (session.SyncRoot)
                {
                    if (!IsJoinablePublicWaitingLocked(session, now))
                    {
                        continue;
                    }

                    if (session.TimeControl?.Name != resolvedTimeControl.Name)
                    {
                        continue;
                    }

                    string blackToken = GenerateSecretToken(32);
                    session.BlackToken = blackToken;
                    session.BlackJoined = true;
                    session.BlackName = normalizedName;
                    session.Status = GameStatus.InProgress;
                    session.MarkChanged(now);
                    session.FirstMoveDeadline = now + FirstMoveTimeout;
                    session.ClockStartedAt = null;

                    _lruOrder.Remove(candidate);
                    _lruOrder.AddLast(candidate);

                    GameStateDto dto = ToDto(session, PlayerColor.Black, now);
                    return ToQuickMatchResponse(dto, PlayerColor.Black.ToString(), blackToken);
                }
            }

            var board = new Board(ChessRulesHelper.CreatePiece);
            board.Initialize();
            var turn = new Turn();
            string id = Guid.NewGuid().ToString("N");
            string whiteToken = GenerateSecretToken(32);
            var newSession = new GameSession(
                id,
                board,
                turn,
                OpponentKind.Human,
                GameStatus.WaitingForOpponent,
                whiteToken,
                inviteCode: null,
                blackJoined: false,
                createdAt: now,
                isPublic: true,
                whiteName: normalizedName,
                blackName: null,
                createdSequence: ++_nextCreatedSequence,
                isQuickMatch: true,
                timeControl: resolvedTimeControl);

            LinkedListNode<GameSession> node = _lruOrder.AddLast(newSession);
            _games[id] = node;
            EvictOverflowLocked();

            GameStateDto createdDto = ToDto(newSession, PlayerColor.White, now);
            return ToQuickMatchResponse(createdDto, PlayerColor.White.ToString(), whiteToken);
        }
    }

    public IReadOnlyList<LobbyGameDto> GetLobbyGames()
    {
        lock (_storeLock)
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            PurgeExpiredGamesLocked(now);

            var entries = new List<(DateTimeOffset CreatedAt, long CreatedSequence, LobbyGameDto Dto)>();
            for (LinkedListNode<GameSession>? current = _lruOrder.First; current is not null; current = current.Next)
            {
                GameSession session = current.Value;
                if (!session.IsPublic)
                {
                    continue;
                }

                lock (session.SyncRoot)
                {
                    if (!IsJoinablePublicWaitingLocked(session, now))
                    {
                        continue;
                    }

                    long waitingSeconds = Math.Max(0L, (long)(now - session.CreatedAt).TotalSeconds);
                    entries.Add((
                        session.CreatedAt,
                        session.CreatedSequence,
                        new LobbyGameDto(
                            session.Id,
                            session.WhiteName,
                            waitingSeconds,
                            session.CreatedAt,
                            session.TimeControl?.Name ?? DefaultTimeControl)));
                }
            }

            entries.Sort(static (a, b) =>
            {
                int cmp = a.CreatedAt.CompareTo(b.CreatedAt);
                return cmp != 0 ? cmp : a.CreatedSequence.CompareTo(b.CreatedSequence);
            });

            var result = new List<LobbyGameDto>(entries.Count);
            foreach (var entry in entries)
            {
                result.Add(entry.Dto);
            }

            return result;
        }
    }

    public JoinResult JoinLobbyGame(string gameId, string? playerName = null)
    {
        string normalizedName = NormalizePlayerName(playerName);

        lock (_storeLock)
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            PurgeExpiredGamesLocked(now);

            if (!_games.TryGetValue(gameId, out LinkedListNode<GameSession>? node) || !node.Value.IsPublic)
            {
                return new JoinResult(false, StatusCodes.Status404NotFound, null, "指定されたゲームが見つかりません。");
            }

            GameSession session = node.Value;
            lock (session.SyncRoot)
            {
                if (session.IsCanceled)
                {
                    return new JoinResult(false, StatusCodes.Status404NotFound, null, "指定されたゲームが見つかりません。");
                }

                if (IsQuickMatchExpiredLocked(session, now))
                {
                    session.IsCanceled = true;
                    _lruOrder.Remove(node);
                    RemoveGameLocked(session);
                    return new JoinResult(false, StatusCodes.Status404NotFound, null, "指定されたゲームが見つかりません。");
                }

                if (session.IsGameOver)
                {
                    return new JoinResult(false, StatusCodes.Status409Conflict, null, "このゲームはすでに終了しています。");
                }

                if (session.BlackJoined || session.Status != GameStatus.WaitingForOpponent)
                {
                    return new JoinResult(false, StatusCodes.Status409Conflict, null, "黒の席はすでに埋まっています。");
                }

                if (!IsPresenceActiveLocked(session, now))
                {
                    return new JoinResult(false, StatusCodes.Status409Conflict, null, "作成者が離席しているため参加できません。");
                }

                string blackToken = GenerateSecretToken(32);
                session.BlackToken = blackToken;
                session.BlackJoined = true;
                session.BlackName = normalizedName;
                session.Status = GameStatus.InProgress;
                session.MarkChanged(now);
                session.FirstMoveDeadline = now + FirstMoveTimeout;
                session.ClockStartedAt = null;

                _lruOrder.Remove(node);
                _lruOrder.AddLast(node);

                GameStateDto dto = ToDto(session, PlayerColor.Black, now);
                return new JoinResult(true, StatusCodes.Status200OK, ToJoinGameResponse(dto, blackToken), null);
            }
        }
    }

    public CancelResult CancelGame(string gameId, string? seatToken)
    {
        lock (_storeLock)
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            PurgeExpiredGamesLocked(now);

            if (!_games.TryGetValue(gameId, out LinkedListNode<GameSession>? node))
            {
                return new CancelResult(false, StatusCodes.Status404NotFound, null, "指定されたゲームが見つかりません。");
            }

            if (string.IsNullOrWhiteSpace(seatToken))
            {
                return new CancelResult(false, StatusCodes.Status401Unauthorized, null, "X-Seat-Token ヘッダが必要です。");
            }

            GameSession session = node.Value;
            lock (session.SyncRoot)
            {
                if (session.IsCanceled)
                {
                    return new CancelResult(false, StatusCodes.Status404NotFound, null, "指定されたゲームが見つかりません。");
                }

                if (IsQuickMatchExpiredLocked(session, now))
                {
                    session.IsCanceled = true;
                    _lruOrder.Remove(node);
                    RemoveGameLocked(session);
                    return new CancelResult(false, StatusCodes.Status404NotFound, null, "指定されたゲームが見つかりません。");
                }

                if (!ConstantTimeEquals(seatToken.Trim(), session.WhiteToken))
                {
                    return new CancelResult(false, StatusCodes.Status403Forbidden, null, "有効な席トークンではありません。");
                }

                if (session.Status != GameStatus.WaitingForOpponent || session.BlackJoined)
                {
                    return new CancelResult(false, StatusCodes.Status409Conflict, null, "すでに対局が開始または終了しているため取り消せません。");
                }

                session.IsCanceled = true;
                _lruOrder.Remove(node);
                RemoveGameLocked(session);

                return new CancelResult(true, StatusCodes.Status200OK, new CancelGameResponse(gameId, true), null);
            }
        }
    }

    public GameStateDto? GetGame(string gameId, string? seatToken = null)
    {
        return GetGameIfChanged(gameId, seatToken, isKnownVersion: null, out _);
    }

    /// <summary>
    /// 盤面を返す。<paramref name="isKnownVersion"/> が今の番号を知っていれば、盤面を組み立てずに
    /// <paramref name="unchangedVersion"/> へ番号を入れて <c>null</c> を返す。在席の記録と時間切れの判定はどちらでも行う。
    /// </summary>
    public GameStateDto? GetGameIfChanged(
        string gameId,
        string? seatToken,
        Func<long, bool>? isKnownVersion,
        out long? unchangedVersion)
    {
        unchangedVersion = null;
        if (!TryGetSession(gameId, out GameSession? session))
        {
            return null;
        }

        lock (session.SyncRoot)
        {
            if (session.IsCanceled)
            {
                return null;
            }

            DateTimeOffset now = _timeProvider.GetUtcNow();
            if (IsQuickMatchExpiredLocked(session, now))
            {
                return null;
            }

            EvaluateTimeoutsLocked(session, now);

            PlayerColor? yourColor = ResolveSeatColor(session, seatToken);
            if (yourColor == PlayerColor.White)
            {
                session.LastWhiteHeartbeatAt = now;
            }

            if (isKnownVersion?.Invoke(session.Version) == true)
            {
                unchangedVersion = session.Version;
                return null;
            }

            return ToDto(session, yourColor, now);
        }
    }

    /// <summary>対局の変更番号を購読する。対局がなければ <c>null</c>。</summary>
    public GameChangeFeed.Subscription? SubscribeChanges(string gameId)
    {
        if (!TryGetSession(gameId, out GameSession? session))
        {
            return null;
        }

        lock (session.SyncRoot)
        {
            return session.IsCanceled || IsQuickMatchExpiredLocked(session, _timeProvider.GetUtcNow())
                ? null
                : session.Changes.Subscribe(session.Version);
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
            if (session.IsCanceled)
            {
                return null;
            }

            DateTimeOffset now = _timeProvider.GetUtcNow();
            EvaluateTimeoutsLocked(session, now);

            if (session.IsGameOver)
            {
                return Array.Empty<MoveRecord>();
            }

            return session.LegalMoves;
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
            if (session.IsCanceled)
            {
                return new OperationResult(false, StatusCodes.Status404NotFound, null, "指定されたゲームが見つかりません。");
            }

            PlayerColor? callerColor = ResolveSeatColor(session, seatToken);
            if (callerColor is null)
            {
                return new OperationResult(false, StatusCodes.Status403Forbidden, null, "有効な席トークンではありません。");
            }

            if (session.Status == GameStatus.WaitingForOpponent)
            {
                return new OperationResult(false, StatusCodes.Status409Conflict, null, "対戦相手の参加を待っています。");
            }

            DateTimeOffset now = _timeProvider.GetUtcNow();
            EvaluateTimeoutsLocked(session, now);

            if (session.IsGameOver)
            {
                if (session.EndReason is "Timeout" or "TimeoutVsInsufficientMaterial" or "Aborted")
                {
                    string message = session.EndReason == "Aborted"
                        ? "初手の時間切れにより対局は中止されました。"
                        : "時間切れのため着手できません。";
                    return new OperationResult(false, StatusCodes.Status409Conflict, ToDto(session, callerColor, now), message);
                }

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

            if (!ChessRulesHelper.TryParsePromotion(request.Promotion, out _))
            {
                return new OperationResult(false, StatusCodes.Status400BadRequest, null, "昇格先は Queen, Rook, Bishop, Knight のいずれかを指定してください。");
            }

            // 昇格する手で昇格先の指定がなければクイーンにする。
            MoveRecord? move = session.LegalMoves.FirstOrDefault(m =>
                m.FromX == from.X && m.FromY == from.Y && m.ToX == to.X && m.ToY == to.Y &&
                m.Promotion == (m.Promotion is null ? request.Promotion : request.Promotion ?? "Queen"));
            if (move is null)
            {
                return new OperationResult(
                    false,
                    StatusCodes.Status400BadRequest,
                    null,
                    session.InCheck ? "王手がかかっています。王手を防ぐ手を指してください。" : "その移動はできません。");
            }

            if (session.Opponent == OpponentKind.Human && session.TimeControl.HasValue)
            {
                if (!session.WhiteFirstMoveDone)
                {
                    session.WhiteFirstMoveDone = true;
                    ApplyMoveAndEvaluateLocked(session, move, callerColor.Value, now);
                    if (!session.IsGameOver)
                    {
                        session.FirstMoveDeadline = now + FirstMoveTimeout;
                        session.ClockStartedAt = null;
                    }
                    else
                    {
                        session.FirstMoveDeadline = null;
                        session.ClockStartedAt = null;
                    }
                }
                else if (!session.BlackFirstMoveDone)
                {
                    session.BlackFirstMoveDone = true;
                    ApplyMoveAndEvaluateLocked(session, move, callerColor.Value, now);
                    if (!session.IsGameOver)
                    {
                        session.FirstMoveDeadline = null;
                        session.ClockStartedAt = now;
                    }
                    else
                    {
                        session.FirstMoveDeadline = null;
                        session.ClockStartedAt = null;
                    }
                }
                else
                {
                    long elapsedMs = Math.Max(0L, (long)(now - session.ClockStartedAt!.Value).TotalMilliseconds);
                    if (callerColor.Value == PlayerColor.White)
                    {
                        session.WhiteRemainingMs = Math.Max(0L, (session.WhiteRemainingMs ?? 0L) - elapsedMs) + session.TimeControl.Value.IncrementMs;
                    }
                    else
                    {
                        session.BlackRemainingMs = Math.Max(0L, (session.BlackRemainingMs ?? 0L) - elapsedMs) + session.TimeControl.Value.IncrementMs;
                    }

                    ApplyMoveAndEvaluateLocked(session, move, callerColor.Value, now);
                    if (!session.IsGameOver)
                    {
                        session.ClockStartedAt = now;
                    }
                    else
                    {
                        session.FirstMoveDeadline = null;
                        session.ClockStartedAt = null;
                    }
                }
            }
            else
            {
                ApplyMoveAndEvaluateLocked(session, move, callerColor.Value, now);
            }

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

                // 合法手がなければ直前の着手で終局しているので、ここでは必ず手がある。
                if (aiMove is not null)
                {
                    ApplyMoveAndEvaluateLocked(session, aiMove, PlayerColor.Black, now);
                }
            }

            return new OperationResult(true, StatusCodes.Status200OK, ToDto(session, callerColor, now), null);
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
            if (session.IsCanceled)
            {
                return new OperationResult(false, StatusCodes.Status404NotFound, null, "指定されたゲームが見つかりません。");
            }

            PlayerColor? callerColor = ResolveSeatColor(session, seatToken);
            if (callerColor is null)
            {
                return new OperationResult(false, StatusCodes.Status403Forbidden, null, "有効な席トークンではありません。");
            }

            DateTimeOffset now = _timeProvider.GetUtcNow();
            EvaluateTimeoutsLocked(session, now);

            if (session.IsGameOver)
            {
                return new OperationResult(false, StatusCodes.Status400BadRequest, null, "このゲームはすでに終了しています。");
            }

            if (session.ClockStartedAt.HasValue)
            {
                long elapsedMs = Math.Max(0L, (long)(now - session.ClockStartedAt.Value).TotalMilliseconds);
                if (session.Turn.CurrentPlayer == PlayerColor.White)
                {
                    session.WhiteRemainingMs = Math.Max(0L, (session.WhiteRemainingMs ?? 0L) - elapsedMs);
                }
                else
                {
                    session.BlackRemainingMs = Math.Max(0L, (session.BlackRemainingMs ?? 0L) - elapsedMs);
                }
            }

            session.FirstMoveDeadline = null;
            session.ClockStartedAt = null;
            session.EndReason = "Resign";
            PlayerColor loser = callerColor.Value;
            session.ResignedBy = loser;
            session.Winner = Judge.Resign(loser);
            session.Status = GameStatus.GameOver;
            session.MarkChanged(now);
            RecordGameOutcomeOnceLocked(session);

            return new OperationResult(true, StatusCodes.Status200OK, ToDto(session, callerColor, now), null);
        }
    }

    public int SweepTimeouts()
    {
        lock (_storeLock)
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            int affected = 0;
            LinkedListNode<GameSession>? current = _lruOrder.First;
            while (current is not null)
            {
                LinkedListNode<GameSession>? next = current.Next;
                GameSession session = current.Value;

                bool lockTaken = false;
                bool remove = false;
                bool transitioned = false;
                try
                {
                    Monitor.TryEnter(session.SyncRoot, ref lockTaken);
                    if (!lockTaken)
                    {
                        current = next;
                        continue;
                    }

                    if (IsQuickMatchExpiredLocked(session, now))
                    {
                        session.IsCanceled = true;
                        remove = true;
                    }
                    else
                    {
                        transitioned = EvaluateTimeoutsLocked(session, now);
                    }
                }
                finally
                {
                    if (lockTaken)
                    {
                        Monitor.Exit(session.SyncRoot);
                    }
                }

                if (remove)
                {
                    _lruOrder.Remove(current);
                    RemoveGameLocked(session);
                    affected++;
                }
                else if (transitioned)
                {
                    affected++;
                }

                current = next;
            }

            return affected;
        }
    }

    public int PurgeExpiredGames()
    {
        lock (_storeLock)
        {
            return PurgeExpiredGamesLocked(_timeProvider.GetUtcNow());
        }
    }

    private void ApplyMoveAndEvaluateLocked(GameSession session, MoveRecord move, PlayerColor mover, DateTimeOffset now)
    {
        string positionKey = ChessRulesHelper.BuildPositionKey(session.Board, mover);
        string moveKey = ChessRulesHelper.ToMoveKey(move);
        session.History.Add(new RecordedGameMove(positionKey, moveKey, mover));

        ChessRulesHelper.TryParsePromotion(move.Promotion, out PieceKind? promotion);
        session.Board.CommitMove(
            new Square(move.FromX, move.FromY),
            new Square(move.ToX, move.ToY),
            promotion);
        session.LastMove = move;
        session.MoveCount++;
        session.Turn.NextTurn();
        session.MarkChanged(now);

        PlayerColor next = session.Turn.CurrentPlayer;
        session.LegalMoves = ChessRulesHelper.EnumerateLegalMoves(session.Board, next);
        session.InCheck = session.Board.IsInCheck(next);
        if (session.LegalMoves.Count > 0)
        {
            return;
        }

        if (session.InCheck)
        {
            session.Winner = ChessRules.Opponent(next);
            session.EndReason = "Checkmate";
            session.Status = GameStatus.GameOver;
            RecordGameOutcomeOnceLocked(session);
            return;
        }

        MarkDrawLocked(session, "Stalemate", now);
    }

    private void MarkDrawLocked(GameSession session, string reason, DateTimeOffset now)
    {
        session.IsDraw = true;
        session.DrawReason = reason;
        session.EndReason = reason;
        session.Status = GameStatus.GameOver;
        session.MarkChanged(now);
        RecordGameOutcomeOnceLocked(session);
    }

    private bool EvaluateTimeoutsLocked(GameSession session, DateTimeOffset now)
    {
        if (session.IsCanceled || session.Status != GameStatus.InProgress || session.Opponent != OpponentKind.Human)
        {
            return false;
        }

        if (session.FirstMoveDeadline.HasValue)
        {
            if (now >= session.FirstMoveDeadline.Value)
            {
                DateTimeOffset endedAt = session.FirstMoveDeadline.Value;
                session.Status = GameStatus.GameOver;
                session.Winner = null;
                session.IsDraw = false;
                session.DrawReason = null;
                session.ResignedBy = null;
                session.EndReason = "Aborted";
                session.FirstMoveDeadline = null;
                session.ClockStartedAt = null;
                session.MarkChanged(endedAt);
                return true;
            }

            return false;
        }

        if (session.ClockStartedAt.HasValue && session.TimeControl.HasValue)
        {
            PlayerColor activeColor = session.Turn.CurrentPlayer;
            long baseRemaining = (activeColor == PlayerColor.White ? session.WhiteRemainingMs : session.BlackRemainingMs) ?? 0L;
            long elapsedMs = Math.Max(0L, (long)(now - session.ClockStartedAt.Value).TotalMilliseconds);
            if (elapsedMs >= baseRemaining)
            {
                DateTimeOffset endedAt = session.ClockStartedAt.Value.AddMilliseconds(baseRemaining);
                if (activeColor == PlayerColor.White)
                {
                    session.WhiteRemainingMs = 0L;
                }
                else
                {
                    session.BlackRemainingMs = 0L;
                }

                session.ClockStartedAt = null;
                session.FirstMoveDeadline = null;
                session.Status = GameStatus.GameOver;
                session.MarkChanged(endedAt);

                PlayerColor opponent = activeColor == PlayerColor.White ? PlayerColor.Black : PlayerColor.White;
                if (ChessRulesHelper.HasOnlyKing(session.Board, opponent))
                {
                    session.Winner = null;
                    session.IsDraw = true;
                    session.DrawReason = "TimeoutVsInsufficientMaterial";
                    session.EndReason = "TimeoutVsInsufficientMaterial";
                }
                else
                {
                    session.Winner = opponent;
                    session.IsDraw = false;
                    session.DrawReason = null;
                    session.EndReason = "Timeout";
                }

                RecordGameOutcomeOnceLocked(session);
                return true;
            }
        }

        return false;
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

                if (IsQuickMatchExpiredLocked(session, now))
                {
                    session.IsCanceled = true;
                    expired = true;
                }
                else
                {
                    EvaluateTimeoutsLocked(session, now);
                    TimeSpan ttl = session.Status switch
                    {
                        GameStatus.WaitingForOpponent => WaitingTtl,
                        GameStatus.InProgress => InProgressTtl,
                        GameStatus.GameOver => GameOverTtl,
                        _ => InProgressTtl
                    };
                    expired = now - session.LastStateChangedAt >= ttl;
                }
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
                RemoveGameLocked(session);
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

    private void RemoveGameLocked(GameSession session)
    {
        _games.Remove(session.Id);
        session.Changes.Close();
    }

    private void EvictOverflowLocked()
    {
        while (_games.Count > _maxGames && _lruOrder.First is LinkedListNode<GameSession> oldest)
        {
            _lruOrder.RemoveFirst();
            RemoveGameLocked(oldest.Value);
        }
    }

    private static bool IsQuickMatchExpiredLocked(GameSession session, DateTimeOffset now)
    {
        return session.IsQuickMatch &&
               !session.IsCanceled &&
               session.Status == GameStatus.WaitingForOpponent &&
               !session.BlackJoined &&
               now - session.CreatedAt >= QuickMatchSearchTimeout;
    }

    private static bool IsPresenceActiveLocked(GameSession session, DateTimeOffset now)
    {
        return now - session.LastWhiteHeartbeatAt <= LobbyPresenceTimeout;
    }

    private static bool IsJoinablePublicWaitingLocked(GameSession session, DateTimeOffset now)
    {
        return session.IsPublic &&
               !session.IsCanceled &&
               session.Status == GameStatus.WaitingForOpponent &&
               !session.BlackJoined &&
               !IsQuickMatchExpiredLocked(session, now) &&
               IsPresenceActiveLocked(session, now);
    }

    private static string? FormatAiBlackName(OpponentKind opponent)
    {
        return opponent switch
        {
            OpponentKind.Random => "AI (ランダム)",
            OpponentKind.Db => "AI (DB統計)",
            _ => null
        };
    }

    private static JoinGameResponse ToJoinGameResponse(GameStateDto dto, string blackToken)
    {
        return new JoinGameResponse(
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
            blackToken,
            dto.IsPublic,
            dto.WhiteName,
            dto.BlackName,
            dto.CreatedAt,
            dto.TimeControl,
            dto.WhiteRemainingMs,
            dto.BlackRemainingMs,
            dto.ClockRunningFor,
            dto.FirstMoveDeadline,
            dto.ServerNow,
            dto.EndReason,
            dto.InCheck,
            dto.LegalMoves,
            dto.Version);
    }

    private static QuickMatchResponse ToQuickMatchResponse(GameStateDto dto, string yourColor, string seatToken)
    {
        return new QuickMatchResponse(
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
            yourColor,
            dto.LastMove,
            dto.Board,
            seatToken,
            dto.IsPublic,
            dto.WhiteName,
            dto.BlackName,
            dto.CreatedAt,
            dto.TimeControl,
            dto.WhiteRemainingMs,
            dto.BlackRemainingMs,
            dto.ClockRunningFor,
            dto.FirstMoveDeadline,
            dto.ServerNow,
            dto.EndReason,
            dto.InCheck,
            dto.LegalMoves,
            dto.Version);
    }

    private static GameStateDto ToDto(GameSession session, PlayerColor? yourColor, DateTimeOffset now)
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

        long? whiteRemainingMs = session.WhiteRemainingMs;
        long? blackRemainingMs = session.BlackRemainingMs;
        string? clockRunningFor = null;
        if (session.Status == GameStatus.InProgress && session.ClockStartedAt.HasValue)
        {
            long elapsedMs = Math.Max(0L, (long)(now - session.ClockStartedAt.Value).TotalMilliseconds);
            PlayerColor active = session.Turn.CurrentPlayer;
            clockRunningFor = active.ToString();
            if (active == PlayerColor.White && whiteRemainingMs.HasValue)
            {
                whiteRemainingMs = Math.Max(0L, whiteRemainingMs.Value - elapsedMs);
            }
            else if (active == PlayerColor.Black && blackRemainingMs.HasValue)
            {
                blackRemainingMs = Math.Max(0L, blackRemainingMs.Value - elapsedMs);
            }
        }

        bool isYourTurn = session.Status == GameStatus.InProgress && yourColor == session.Turn.CurrentPlayer;

        DateTimeOffset? firstMoveDeadline = session.Status == GameStatus.InProgress
            ? session.FirstMoveDeadline
            : null;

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
            boardRows,
            session.IsPublic,
            session.WhiteName,
            session.BlackName,
            session.CreatedAt,
            session.TimeControl?.Name,
            whiteRemainingMs,
            blackRemainingMs,
            clockRunningFor,
            firstMoveDeadline,
            now,
            session.EndReason,
            session.InCheck,
            isYourTurn ? session.LegalMoves : Array.Empty<MoveRecord>(),
            session.Version);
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
