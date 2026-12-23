using System.Text.Json;
using System.Threading.Channels;
using ChessGame.Web;
using Microsoft.Net.Http.Headers;

var app = ChessGameWebApp.BuildApp(args);
app.Run();

public static class ChessGameWebApp
{
    public const string SeatTokenHeader = "X-Seat-Token";
    private static readonly TimeSpan EventStreamKeepAlive = TimeSpan.FromSeconds(15);

    public static WebApplication BuildApp(
        string[]? args = null,
        string? contentRootPath = null,
        string? dbPath = null,
        TimeProvider? timeProvider = null,
        IRandomSource? randomSource = null,
        int? seedGames = null)
    {
        var options = new WebApplicationOptions
        {
            Args = args ?? Array.Empty<string>(),
            ContentRootPath = contentRootPath ?? ResolveContentRoot()
        };

        var builder = WebApplication.CreateBuilder(options);
        TimeProvider resolvedTimeProvider = timeProvider ?? TimeProvider.System;
        IRandomSource resolvedRandom = randomSource ?? SharedRandomSource.Instance;
        int resolvedSeedGames = DbSeederHostedService.ResolveSeedGameCount(seedGames);

        builder.Services.AddSingleton(resolvedTimeProvider);
        builder.Services.AddSingleton(resolvedRandom);
        builder.Services.AddSingleton(new SeedOptions(resolvedSeedGames));
        builder.Services.AddSingleton(sp =>
            new MoveStatsStore(dbPath, sp.GetRequiredService<ILogger<MoveStatsStore>>()));
        builder.Services.AddSingleton(sp => new GameManager(
            GameManager.DefaultMaxGames,
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<MoveStatsStore>(),
            sp.GetRequiredService<IRandomSource>(),
            sp.GetRequiredService<ILogger<GameManager>>()));
        builder.Services.AddHostedService<GameCleanupHostedService>();
        builder.Services.AddHostedService<DbSeederHostedService>();

        var app = builder.Build();

        app.UseDefaultFiles();
        app.UseStaticFiles();

        app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));

        app.MapPost("/api/games", async (HttpRequest httpRequest, GameManager manager) =>
        {
            CreateGameRequest? request = null;
            if (httpRequest.ContentLength is > 0 || httpRequest.HasJsonContentType())
            {
                try
                {
                    if (httpRequest.ContentLength != 0)
                    {
                        request = await httpRequest.ReadFromJsonAsync<CreateGameRequest>(httpRequest.HttpContext.RequestAborted);
                    }
                }
                catch (JsonException)
                {
                    return Results.BadRequest(new ErrorResponse("対局作成リクエストの JSON が不正です。"));
                }
            }

            if (!GameManager.TryParseOpponent(request?.Opponent, out OpponentKind opponent))
            {
                return Results.BadRequest(new ErrorResponse("opponent は human, random, db のいずれかを指定してください。"));
            }

            TimeControlSpec? timeControl = null;
            if (!string.IsNullOrWhiteSpace(request?.TimeControl))
            {
                if (!GameManager.TryParseTimeControl(request.TimeControl, out TimeControlSpec parsedTc))
                {
                    return Results.BadRequest(new ErrorResponse("timeControl は 5+0, 10+0, 15+10 のいずれかを指定してください。"));
                }

                if (opponent == OpponentKind.Human)
                {
                    timeControl = parsedTc;
                }
            }
            else if (opponent == OpponentKind.Human)
            {
                timeControl = TimeControlSpec.TenZero;
            }

            CreateGameResponse game = manager.CreateGame(opponent, request?.PlayerName, timeControl);
            return Results.Created($"/api/games/{game.GameId}", game);
        });

        app.MapPost("/api/matchmaking/quick", async (HttpRequest httpRequest, GameManager manager) =>
        {
            QuickMatchRequest? request = null;
            if (httpRequest.ContentLength is > 0 || httpRequest.HasJsonContentType())
            {
                try
                {
                    if (httpRequest.ContentLength != 0)
                    {
                        request = await httpRequest.ReadFromJsonAsync<QuickMatchRequest>(httpRequest.HttpContext.RequestAborted);
                    }
                }
                catch (JsonException)
                {
                    return Results.BadRequest(new ErrorResponse("クイックマッチリクエストの JSON が不正です。"));
                }
            }

            if (!GameManager.TryParseTimeControl(request?.TimeControl, out TimeControlSpec timeControl))
            {
                return Results.BadRequest(new ErrorResponse("timeControl は 5+0, 10+0, 15+10 のいずれかを指定してください。"));
            }

            QuickMatchResponse response = manager.QuickMatch(request?.PlayerName, timeControl);
            return Results.Ok(response);
        });

        app.MapGet("/api/lobby", (GameManager manager) =>
        {
            IReadOnlyList<LobbyGameDto> lobbyGames = manager.GetLobbyGames();
            return Results.Ok(lobbyGames);
        });

        app.MapPost("/api/lobby/{id}/join", async (string id, HttpRequest httpRequest, GameManager manager) =>
        {
            JoinLobbyRequest? request = null;
            if (httpRequest.ContentLength is > 0 || httpRequest.HasJsonContentType())
            {
                try
                {
                    if (httpRequest.ContentLength != 0)
                    {
                        request = await httpRequest.ReadFromJsonAsync<JoinLobbyRequest>(httpRequest.HttpContext.RequestAborted);
                    }
                }
                catch (JsonException)
                {
                    return Results.BadRequest(new ErrorResponse("ロビー参加リクエストの JSON が不正です。"));
                }
            }

            JoinResult result = manager.JoinLobbyGame(id, request?.PlayerName);
            if (!result.Succeeded)
            {
                return Results.Json(
                    new ErrorResponse(result.ErrorMessage ?? "ロビーの対局への参加に失敗しました。"),
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Response);
        });

        app.MapPost("/api/games/{id}/join", async (string id, HttpRequest httpRequest, GameManager manager) =>
        {
            JoinGameRequest? request = null;
            if (httpRequest.ContentLength is > 0 || httpRequest.HasJsonContentType())
            {
                try
                {
                    if (httpRequest.ContentLength != 0)
                    {
                        request = await httpRequest.ReadFromJsonAsync<JoinGameRequest>(httpRequest.HttpContext.RequestAborted);
                    }
                }
                catch (JsonException)
                {
                    return Results.BadRequest(new ErrorResponse("参加リクエストの JSON が不正です。"));
                }
            }

            JoinResult result = manager.JoinGame(id, request?.InviteCode, request?.PlayerName);
            if (!result.Succeeded)
            {
                return Results.Json(
                    new ErrorResponse(result.ErrorMessage ?? "対局への参加に失敗しました。"),
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Response);
        });

        app.MapPost("/api/games/{id}/cancel", (string id, HttpRequest httpRequest, GameManager manager) =>
        {
            string? seatToken = ReadSeatToken(httpRequest);
            CancelResult result = manager.CancelGame(id, seatToken);
            if (!result.Succeeded)
            {
                return Results.Json(
                    new ErrorResponse(result.ErrorMessage ?? "対局の取り消しに失敗しました。"),
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Response);
        });

        app.MapGet("/api/games/{id}", (string id, HttpRequest httpRequest, GameManager manager) =>
        {
            string? seatToken = ReadSeatToken(httpRequest);
            IList<EntityTagHeaderValue> known = httpRequest.GetTypedHeaders().IfNoneMatch;
            GameStateDto? game = manager.GetGameIfChanged(
                id,
                seatToken,
                version => known.Any(tag => tag.Compare(StateETag(version), useStrongComparison: false)),
                out long? unchangedVersion);

            // 残り時間は番号が同じでも変わるので、ブラウザのキャッシュには残させない。
            HttpResponse response = httpRequest.HttpContext.Response;
            response.Headers.CacheControl = "no-store";
            if (unchangedVersion is long version)
            {
                response.GetTypedHeaders().ETag = StateETag(version);
                return Results.StatusCode(StatusCodes.Status304NotModified);
            }

            if (game is null)
            {
                return Results.NotFound(new ErrorResponse("指定されたゲームが見つかりません。"));
            }

            response.GetTypedHeaders().ETag = StateETag(game.Version);
            return Results.Ok(game);
        });

        // 変更番号だけを流す。席トークンは不要で、盤面は受け手が GET /api/games/{id} で取る。
        app.MapGet("/api/games/{id}/events", async (string id, HttpContext context, GameManager manager, IHostApplicationLifetime lifetime) =>
        {
            using GameChangeFeed.Subscription? subscription = manager.SubscribeChanges(id);
            if (subscription is null)
            {
                await Results.NotFound(new ErrorResponse("指定されたゲームが見つかりません。")).ExecuteAsync(context);
                return;
            }

            context.Response.ContentType = "text/event-stream";
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers["X-Accel-Buffering"] = "no";

            // 停止時に待たされないよう、アプリの停止でも接続を終える。
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(
                context.RequestAborted, lifetime.ApplicationStopping);
            try
            {
                await WriteVersionEventsAsync(context.Response, subscription.Reader, stop.Token);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                // 切断または停止
            }
        });

        app.MapGet("/api/games/{id}/legal-moves", (string id, GameManager manager) =>
        {
            IReadOnlyList<MoveRecord>? moves = manager.GetLegalMoves(id);
            return moves is null
                ? Results.NotFound(new ErrorResponse("指定されたゲームが見つかりません。"))
                : Results.Ok(moves);
        });

        app.MapPost("/api/games/{id}/move", (string id, HttpRequest httpRequest, MoveRequest? request, GameManager manager) =>
        {
            if (request is null)
            {
                return Results.BadRequest(new ErrorResponse("移動リクエストが不正です。"));
            }

            string? seatToken = ReadSeatToken(httpRequest);
            OperationResult result = manager.MakeMove(id, seatToken, request);
            if (!result.Succeeded)
            {
                return Results.Json(
                    new ErrorResponse(result.ErrorMessage ?? "移動に失敗しました。", result.State),
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.State);
        });

        app.MapPost("/api/games/{id}/resign", (string id, HttpRequest httpRequest, GameManager manager) =>
        {
            string? seatToken = ReadSeatToken(httpRequest);
            OperationResult result = manager.Resign(id, seatToken);
            if (!result.Succeeded)
            {
                return Results.Json(
                    new ErrorResponse(result.ErrorMessage ?? "投了に失敗しました。"),
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.State);
        });

        return app;
    }

    private static EntityTagHeaderValue StateETag(long version) => new($"\"{version}\"", isWeak: true);

    private static async Task WriteVersionEventsAsync(
        HttpResponse response, ChannelReader<long> versions, CancellationToken cancellationToken)
    {
        Task<bool> next = versions.WaitToReadAsync(cancellationToken).AsTask();
        while (true)
        {
            string message;
            try
            {
                if (!await next.WaitAsync(EventStreamKeepAlive, cancellationToken))
                {
                    return;
                }

                if (!versions.TryRead(out long version))
                {
                    next = versions.WaitToReadAsync(cancellationToken).AsTask();
                    continue;
                }

                message = $"data: {version}\n\n";
                next = versions.WaitToReadAsync(cancellationToken).AsTask();
            }
            catch (TimeoutException)
            {
                // 途中の proxy に無通信で切られないためのコメント行
                message = ":\n\n";
            }

            await response.WriteAsync(message, cancellationToken);
            await response.Body.FlushAsync(cancellationToken);
        }
    }

    private static string? ReadSeatToken(HttpRequest httpRequest)
    {
        return httpRequest.Headers.TryGetValue(SeatTokenHeader, out var values)
            ? values.FirstOrDefault()
            : null;
    }

    private static string ResolveContentRoot()
    {
        string current = Directory.GetCurrentDirectory();
        if (Directory.Exists(Path.Combine(current, "wwwroot")))
        {
            return current;
        }

        if (Directory.Exists(Path.Combine(AppContext.BaseDirectory, "wwwroot")))
        {
            return AppContext.BaseDirectory;
        }

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string candidate = Path.Combine(dir.FullName, "Web");
            if (Directory.Exists(Path.Combine(candidate, "wwwroot")))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        return current;
    }
}

public partial class Program { }
