using System.Diagnostics.CodeAnalysis;

namespace ChessGame.Web;

public sealed record MoveRequest(int FromX, int FromY, int ToX, int ToY);

public sealed record MoveRecord(int FromX, int FromY, int ToX, int ToY);

public sealed record SquarePieceDto(string Kind, string Color);

public sealed record GameStateDto(
    string GameId,
    string CurrentTurn,
    string? Winner,
    string? ResignedBy,
    bool IsGameOver,
    MoveRecord? LastMove,
    SquarePieceDto?[][] Board);

public sealed record ErrorResponse(string Error);

public sealed record OperationResult(bool Succeeded, int StatusCode, GameStateDto? State, string? ErrorMessage);

public sealed class GameSession
{
    public string Id { get; }
    public Board Board { get; }
    public Turn Turn { get; }
    public PlayerColor? Winner { get; set; }
    public PlayerColor? ResignedBy { get; set; }
    public MoveRecord? LastMove { get; set; }
    public object SyncRoot { get; } = new();

    public GameSession(string id, Board board, Turn turn)
    {
        Id = id;
        Board = board;
        Turn = turn;
    }
}

public sealed class GameManager
{
    public const int DefaultMaxGames = 1000;

    private readonly int _maxGames;
    private readonly object _storeLock = new();
    private readonly Dictionary<string, LinkedListNode<GameSession>> _games = new();
    private readonly LinkedList<GameSession> _lruOrder = new();

    public GameManager() : this(DefaultMaxGames)
    {
    }

    public GameManager(int maxGames)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxGames, 1);
        _maxGames = maxGames;
    }

    public int MaxGames => _maxGames;

    public int ActiveGameCount
    {
        get
        {
            lock (_storeLock)
            {
                return _games.Count;
            }
        }
    }

    public GameStateDto CreateGame()
    {
        var board = new Board(CreatePiece);
        board.Initialize();
        var turn = new Turn();
        var id = Guid.NewGuid().ToString("N");
        var session = new GameSession(id, board, turn);

        lock (_storeLock)
        {
            var node = _lruOrder.AddLast(session);
            _games[id] = node;

            while (_games.Count > _maxGames && _lruOrder.First is LinkedListNode<GameSession> oldest)
            {
                _lruOrder.RemoveFirst();
                _games.Remove(oldest.Value.Id);
            }
        }

        return ToDto(session);
    }

    public GameStateDto? GetGame(string gameId)
    {
        if (!TryGetSession(gameId, out GameSession? session))
        {
            return null;
        }

        lock (session.SyncRoot)
        {
            return ToDto(session);
        }
    }

    public OperationResult MakeMove(string gameId, MoveRequest request)
    {
        if (!TryGetSession(gameId, out GameSession? session))
        {
            return new OperationResult(false, StatusCodes.Status404NotFound, null, "指定されたゲームが見つかりません。");
        }

        if (!IsCoordinateInRange(request.FromX) ||
            !IsCoordinateInRange(request.FromY) ||
            !IsCoordinateInRange(request.ToX) ||
            !IsCoordinateInRange(request.ToY))
        {
            return new OperationResult(false, StatusCodes.Status400BadRequest, null, "座標は 0 から 7 の範囲で指定してください。");
        }

        lock (session.SyncRoot)
        {
            if (session.Winner is not null)
            {
                return new OperationResult(false, StatusCodes.Status400BadRequest, null, "このゲームはすでに終了しています。");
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

            session.Board.CommitMove(from, to);
            session.LastMove = new MoveRecord(request.FromX, request.FromY, request.ToX, request.ToY);
            session.Turn.NextTurn();

            PlayerColor? winner = Judge.CheckWinner(session.Board);
            if (winner is not null)
            {
                session.Winner = winner;
            }

            return new OperationResult(true, StatusCodes.Status200OK, ToDto(session), null);
        }
    }

    public OperationResult Resign(string gameId)
    {
        if (!TryGetSession(gameId, out GameSession? session))
        {
            return new OperationResult(false, StatusCodes.Status404NotFound, null, "指定されたゲームが見つかりません。");
        }

        lock (session.SyncRoot)
        {
            if (session.Winner is not null)
            {
                return new OperationResult(false, StatusCodes.Status400BadRequest, null, "このゲームはすでに終了しています。");
            }

            PlayerColor loser = session.Turn.CurrentPlayer;
            session.ResignedBy = loser;
            session.Winner = Judge.Resign(loser);

            return new OperationResult(true, StatusCodes.Status200OK, ToDto(session), null);
        }
    }

    private bool TryGetSession(string gameId, [NotNullWhen(true)] out GameSession? session)
    {
        lock (_storeLock)
        {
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

    private static bool IsCoordinateInRange(int value) => value is >= 0 and <= 7;

    private static GameStateDto ToDto(GameSession session)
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
            session.Turn.CurrentPlayer.ToString(),
            session.Winner?.ToString(),
            session.ResignedBy?.ToString(),
            session.Winner is not null,
            session.LastMove,
            boardRows);
    }

    private static Piece CreatePiece(PieceKind kind, PlayerColor color)
    {
        return kind switch
        {
            PieceKind.Pawn => new Pawn(color),
            PieceKind.Rook => new Rook(color),
            PieceKind.Knight => new Knight(color),
            PieceKind.Bishop => new Bishop(color),
            PieceKind.Queen => new Queen(color),
            PieceKind.King => new King(color),
            _ => throw new ArgumentException($"Unknown piece kind: {kind}", nameof(kind))
        };
    }
}
