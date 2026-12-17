using ChessGame.Web;

var app = ChessGameWebApp.BuildApp(args);
app.Run();

public static class ChessGameWebApp
{
    public static WebApplication BuildApp(string[]? args = null, string? contentRootPath = null)
    {
        var options = new WebApplicationOptions
        {
            Args = args ?? Array.Empty<string>(),
            ContentRootPath = contentRootPath ?? ResolveContentRoot()
        };

        var builder = WebApplication.CreateBuilder(options);
        builder.Services.AddSingleton<GameManager>();

        var app = builder.Build();

        app.UseDefaultFiles();
        app.UseStaticFiles();

        app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));

        app.MapPost("/api/games", (GameManager manager) =>
        {
            GameStateDto game = manager.CreateGame();
            return Results.Created($"/api/games/{game.GameId}", game);
        });

        app.MapGet("/api/games/{id}", (string id, GameManager manager) =>
        {
            GameStateDto? game = manager.GetGame(id);
            return game is null
                ? Results.NotFound(new ErrorResponse("指定されたゲームが見つかりません。"))
                : Results.Ok(game);
        });

        app.MapPost("/api/games/{id}/move", (string id, MoveRequest? request, GameManager manager) =>
        {
            if (request is null)
            {
                return Results.BadRequest(new ErrorResponse("移動リクエストが不正です。"));
            }

            OperationResult result = manager.MakeMove(id, request);
            if (!result.Succeeded)
            {
                return Results.Json(
                    new ErrorResponse(result.ErrorMessage ?? "移動に失敗しました。"),
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.State);
        });

        app.MapPost("/api/games/{id}/resign", (string id, GameManager manager) =>
        {
            OperationResult result = manager.Resign(id);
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
