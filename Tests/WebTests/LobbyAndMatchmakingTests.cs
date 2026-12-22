using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ChessGame.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ChessGame.WebTests;

public sealed class LobbyAndMatchmakingTests
{
    [Fact]
    public async Task QuickMatch_FirstWaitsAsWhite_SecondJoinsAsBlack_AndMovesSucceed()
    {
        using var env = await IsolatedLobbyApp.StartAsync();

        HttpResponseMessage firstRes = await env.Client.PostAsJsonAsync(
            "/api/matchmaking/quick",
            new QuickMatchRequest("アリス"));
        Assert.Equal(HttpStatusCode.OK, firstRes.StatusCode);
        QuickMatchResponse? white = await firstRes.Content.ReadFromJsonAsync<QuickMatchResponse>();
        Assert.NotNull(white);
        Assert.Equal("White", white.YourColor);
        Assert.Equal("WaitingForOpponent", white.Status);
        Assert.Equal("human", white.Opponent);
        Assert.True(white.IsPublic);
        Assert.False(white.BlackJoined);
        Assert.Equal("アリス", white.WhiteName);
        Assert.Null(white.BlackName);
        Assert.False(string.IsNullOrWhiteSpace(white.SeatToken));

        HttpResponseMessage secondRes = await env.Client.PostAsJsonAsync(
            "/api/matchmaking/quick",
            new QuickMatchRequest("ボブ"));
        Assert.Equal(HttpStatusCode.OK, secondRes.StatusCode);
        QuickMatchResponse? black = await secondRes.Content.ReadFromJsonAsync<QuickMatchResponse>();
        Assert.NotNull(black);
        Assert.Equal(white.GameId, black.GameId);
        Assert.Equal("Black", black.YourColor);
        Assert.Equal("InProgress", black.Status);
        Assert.True(black.IsPublic);
        Assert.True(black.BlackJoined);
        Assert.Equal("アリス", black.WhiteName);
        Assert.Equal("ボブ", black.BlackName);
        Assert.False(string.IsNullOrWhiteSpace(black.SeatToken));
        Assert.NotEqual(white.SeatToken, black.SeatToken);

        // White e2->e4
        HttpResponseMessage wMoveRes = await PostMoveAsync(env.Client, white.GameId, white.SeatToken, new MoveRequest(4, 1, 4, 3));
        Assert.Equal(HttpStatusCode.OK, wMoveRes.StatusCode);
        GameStateDto? afterWhite = await wMoveRes.Content.ReadFromJsonAsync<GameStateDto>();
        Assert.NotNull(afterWhite);
        Assert.Equal("Black", afterWhite.CurrentTurn);
        Assert.Equal(1, afterWhite.MoveCount);
        Assert.Equal("アリス", afterWhite.WhiteName);
        Assert.Equal("ボブ", afterWhite.BlackName);
        Assert.True(afterWhite.IsPublic);

        // Black e7->e5
        HttpResponseMessage bMoveRes = await PostMoveAsync(env.Client, white.GameId, black.SeatToken, new MoveRequest(4, 6, 4, 4));
        Assert.Equal(HttpStatusCode.OK, bMoveRes.StatusCode);
        GameStateDto? afterBlack = await bMoveRes.Content.ReadFromJsonAsync<GameStateDto>();
        Assert.NotNull(afterBlack);
        Assert.Equal("White", afterBlack.CurrentTurn);
        Assert.Equal(2, afterBlack.MoveCount);
    }

    [Fact]
    public async Task QuickMatch_MatchesOldestCreatedPublicGameEvenAfterPolling()
    {
        using var env = await IsolatedLobbyApp.StartAsync();

        // Create A
        QuickMatchResponse gameA = await QuickMatchAsync(env.Client, "PlayerA");
        Assert.Equal("White", gameA.YourColor);

        // Advance 76 seconds so A temporarily goes stale
        env.TimeProvider.Advance(TimeSpan.FromSeconds(76));

        // Create B (newer than A)
        QuickMatchResponse gameB = await QuickMatchAsync(env.Client, "PlayerB");
        Assert.Equal("White", gameB.YourColor);
        Assert.NotEqual(gameA.GameId, gameB.GameId);

        // White polls A -> revives A and moves A to the tail of _lruOrder
        HttpResponseMessage reviveRes = await GetGameWithTokenAsync(env.Client, gameA.GameId, gameA.SeatToken);
        Assert.Equal(HttpStatusCode.OK, reviveRes.StatusCode);

        // Next quickmatch must pair with A (oldest CreatedAt), NOT B (older in _lruOrder)
        QuickMatchResponse matched = await QuickMatchAsync(env.Client, "Joiner");
        Assert.Equal("Black", matched.YourColor);
        Assert.Equal(gameA.GameId, matched.GameId);
        Assert.Equal("InProgress", matched.Status);

        // B must still be waiting in lobby
        List<LobbyGameDto>? lobby = await env.Client.GetFromJsonAsync<List<LobbyGameDto>>("/api/lobby");
        Assert.NotNull(lobby);
        Assert.Single(lobby);
        Assert.Equal(gameB.GameId, lobby[0].GameId);
    }

    [Fact]
    public async Task QuickMatch_Concurrent40Callers_Creates20MatchedGamesAndZeroWaiting()
    {
        using var env = await IsolatedLobbyApp.StartAsync();

        Task<QuickMatchResponse>[] tasks = Enumerable.Range(0, 40)
            .Select(i => QuickMatchAsync(env.Client, $"Player{i}"))
            .ToArray();

        QuickMatchResponse[] responses = await Task.WhenAll(tasks);
        Assert.Equal(40, responses.Length);

        var groups = responses.GroupBy(r => r.GameId).ToList();
        Assert.Equal(20, groups.Count);

        foreach (IGrouping<string, QuickMatchResponse> group in groups)
        {
            List<QuickMatchResponse> seats = group.ToList();
            Assert.Equal(2, seats.Count);
            Assert.Single(seats, s => s.YourColor == "White");
            Assert.Single(seats, s => s.YourColor == "Black");
            Assert.NotEqual(seats[0].SeatToken, seats[1].SeatToken);
            Assert.False(string.IsNullOrWhiteSpace(seats[0].SeatToken));
            Assert.False(string.IsNullOrWhiteSpace(seats[1].SeatToken));

            GameStateDto? state = await env.Client.GetFromJsonAsync<GameStateDto>($"/api/games/{group.Key}");
            Assert.NotNull(state);
            Assert.Equal("InProgress", state.Status);
            Assert.True(state.BlackJoined);
        }

        List<LobbyGameDto>? lobby = await env.Client.GetFromJsonAsync<List<LobbyGameDto>>("/api/lobby");
        Assert.NotNull(lobby);
        Assert.Empty(lobby);
    }

    [Fact]
    public async Task PrivateInviteAndAiGames_AreExcludedFromLobbyQuickMatchAndLobbyJoin()
    {
        using var env = await IsolatedLobbyApp.StartAsync();

        CreateGameResponse privateGame = await CreateGameAsync(env.Client, "human", "PrivateHost");
        CreateGameResponse randomAiGame = await CreateGameAsync(env.Client, "random", "HumanVsRand");
        CreateGameResponse dbAiGame = await CreateGameAsync(env.Client, "db", "HumanVsDb");

        Assert.False(privateGame.IsPublic);
        Assert.False(randomAiGame.IsPublic);
        Assert.False(dbAiGame.IsPublic);
        Assert.Equal("AI (ランダム)", randomAiGame.BlackName);
        Assert.Equal("AI (DB統計)", dbAiGame.BlackName);

        // Lobby must be empty
        List<LobbyGameDto>? lobby = await env.Client.GetFromJsonAsync<List<LobbyGameDto>>("/api/lobby");
        Assert.NotNull(lobby);
        Assert.Empty(lobby);

        // QuickMatch must not pair with private/AI games
        QuickMatchResponse qm = await QuickMatchAsync(env.Client, "QuickUser");
        Assert.Equal("White", qm.YourColor);
        Assert.Equal("WaitingForOpponent", qm.Status);
        Assert.NotEqual(privateGame.GameId, qm.GameId);
        Assert.NotEqual(randomAiGame.GameId, qm.GameId);
        Assert.NotEqual(dbAiGame.GameId, qm.GameId);

        // /api/lobby/{id}/join must return 404 for private and AI games
        Assert.Equal(HttpStatusCode.NotFound, (await env.Client.PostAsJsonAsync($"/api/lobby/{privateGame.GameId}/join", new JoinLobbyRequest("Intruder"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await env.Client.PostAsJsonAsync($"/api/lobby/{randomAiGame.GameId}/join", new JoinLobbyRequest("Intruder"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await env.Client.PostAsJsonAsync($"/api/lobby/{dbAiGame.GameId}/join", new JoinLobbyRequest("Intruder"))).StatusCode);

        // Existing invite join still returns 200
        HttpResponseMessage inviteJoinRes = await env.Client.PostAsJsonAsync(
            $"/api/games/{privateGame.GameId}/join",
            new JoinGameRequest(privateGame.InviteCode, "Friend"));
        Assert.Equal(HttpStatusCode.OK, inviteJoinRes.StatusCode);
        JoinGameResponse? joined = await inviteJoinRes.Content.ReadFromJsonAsync<JoinGameResponse>();
        Assert.NotNull(joined);
        Assert.Equal("Black", joined.YourColor);
        Assert.Equal("PrivateHost", joined.WhiteName);
        Assert.Equal("Friend", joined.BlackName);
        Assert.False(joined.IsPublic);
    }

    [Fact]
    public async Task LobbyList_NeverExposesSecrets_AndDoesNotExtendLruOrTtl()
    {
        using var env = await IsolatedLobbyApp.StartAsync();

        CreateGameResponse inviteGame = await CreateGameAsync(env.Client, "human", "SecretHost");
        QuickMatchResponse publicGame = await QuickMatchAsync(env.Client, "PublicHost");

        HttpResponseMessage lobbyRes = await env.Client.GetAsync("/api/lobby");
        Assert.Equal(HttpStatusCode.OK, lobbyRes.StatusCode);
        string rawJson = await lobbyRes.Content.ReadAsStringAsync();

        Assert.DoesNotContain("seatToken", rawJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("inviteCode", rawJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(inviteGame.SeatToken, rawJson, StringComparison.Ordinal);
        Assert.DoesNotContain(inviteGame.InviteCode!, rawJson, StringComparison.Ordinal);
        Assert.DoesNotContain(publicGame.SeatToken, rawJson, StringComparison.Ordinal);

        using JsonDocument doc = JsonDocument.Parse(rawJson);
        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
        Assert.Equal(1, doc.RootElement.GetArrayLength());

        JsonElement item = doc.RootElement[0];
        var keys = item.EnumerateObject().Select(p => p.Name).OrderBy(k => k, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { "createdAt", "gameId", "timeControl", "waitingSeconds", "whiteName" }, keys);

        // Unit test: GetLobbyGames() must NOT extend LRU order
        string lruDb = Path.Combine(env.TempDir, "lru.db");
        var time = new MutableTimeProvider();
        var lruManager = new GameManager(
            maxGames: 2,
            timeProvider: time,
            statsStore: new MoveStatsStore(lruDb),
            randomSource: new SeededRandomSource(1));

        QuickMatchResponse p1 = lruManager.QuickMatch("P1");
        CreateGameResponse p2 = lruManager.CreateGame(OpponentKind.Human, "P2");
        IReadOnlyList<LobbyGameDto> list = lruManager.GetLobbyGames();
        Assert.Single(list);
        Assert.Equal(p1.GameId, list[0].GameId);

        CreateGameResponse p3 = lruManager.CreateGame(OpponentKind.Human, "P3");
        Assert.Null(lruManager.GetGame(p1.GameId));
        Assert.NotNull(lruManager.GetGame(p2.GameId));
        Assert.NotNull(lruManager.GetGame(p3.GameId));

        // Unit test: (a) GetLobbyGames() and White heartbeat must NOT extend 3m QuickMatchSearchTimeout
        string ttlDb = Path.Combine(env.TempDir, "ttl.db");
        var ttlTime = new MutableTimeProvider();
        var ttlManager = new GameManager(
            maxGames: 10,
            timeProvider: ttlTime,
            statsStore: new MoveStatsStore(ttlDb),
            randomSource: new SeededRandomSource(1));

        QuickMatchResponse quickWaiting = ttlManager.QuickMatch("QuickWaiter");
        ttlTime.Advance(TimeSpan.FromMinutes(1));
        Assert.NotNull(ttlManager.GetGame(quickWaiting.GameId, quickWaiting.SeatToken)); // heartbeat only
        Assert.Single(ttlManager.GetLobbyGames());
        ttlTime.Advance(TimeSpan.FromMinutes(1)); // 2m elapsed
        Assert.NotNull(ttlManager.GetGame(quickWaiting.GameId, quickWaiting.SeatToken)); // heartbeat only
        Assert.Single(ttlManager.GetLobbyGames());
        ttlTime.Advance(TimeSpan.FromSeconds(59)); // 2m59s elapsed
        Assert.NotNull(ttlManager.GetGame(quickWaiting.GameId, quickWaiting.SeatToken)); // heartbeat only
        Assert.Single(ttlManager.GetLobbyGames());
        ttlTime.Advance(TimeSpan.FromSeconds(1)); // 3m00s elapsed
        Assert.Empty(ttlManager.GetLobbyGames());
        Assert.Null(ttlManager.GetGame(quickWaiting.GameId, quickWaiting.SeatToken));

        // Unit test: (b) White heartbeat must NOT extend 1h WaitingTtl on a private invite game
        CreateGameResponse privateWaiting = ttlManager.CreateGame(OpponentKind.Human, "Waiter");
        ttlTime.Advance(TimeSpan.FromMinutes(25));
        Assert.NotNull(ttlManager.GetGame(privateWaiting.GameId, privateWaiting.SeatToken)); // heartbeat only
        ttlTime.Advance(TimeSpan.FromMinutes(25)); // 50m elapsed
        Assert.NotNull(ttlManager.GetGame(privateWaiting.GameId, privateWaiting.SeatToken)); // heartbeat only
        ttlTime.Advance(TimeSpan.FromMinutes(9)); // 59m elapsed
        Assert.NotNull(ttlManager.GetGame(privateWaiting.GameId, privateWaiting.SeatToken)); // heartbeat only
        ttlTime.Advance(TimeSpan.FromMinutes(2)); // 61m elapsed
        Assert.Null(ttlManager.GetGame(privateWaiting.GameId, privateWaiting.SeatToken));
    }

    [Fact]
    public async Task LobbyJoin_ConcurrentRequestsForSameGame_OnlyOneSucceedsOthers409()
    {
        using var env = await IsolatedLobbyApp.StartAsync();

        QuickMatchResponse host = await QuickMatchAsync(env.Client, "Host");

        Task<HttpResponseMessage>[] joinTasks = Enumerable.Range(0, 10)
            .Select(i => env.Client.PostAsJsonAsync(
                $"/api/lobby/{host.GameId}/join",
                new JoinLobbyRequest($"Joiner{i}")))
            .ToArray();

        HttpResponseMessage[] responses = await Task.WhenAll(joinTasks);
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(9, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));

        List<LobbyGameDto>? lobby = await env.Client.GetFromJsonAsync<List<LobbyGameDto>>("/api/lobby");
        Assert.NotNull(lobby);
        Assert.Empty(lobby);
    }

    [Fact]
    public async Task PresenceHeartbeat_ExpiresAfter75Seconds_IgnoresAnonGet_AndRevivesOnWhiteTokenGet()
    {
        using var env = await IsolatedLobbyApp.StartAsync();

        // Case 1: expiry at 76s, anon/bad token don't revive, white token revives for lobby + direct join
        QuickMatchResponse g1 = await QuickMatchAsync(env.Client, "Alice");

        // At 75s exactly -> still active
        env.TimeProvider.Advance(TimeSpan.FromSeconds(75));
        List<LobbyGameDto>? at75 = await env.Client.GetFromJsonAsync<List<LobbyGameDto>>("/api/lobby");
        Assert.NotNull(at75);
        Assert.Single(at75);
        Assert.Equal(g1.GameId, at75[0].GameId);
        Assert.Equal(75, at75[0].WaitingSeconds);

        // At 76s -> inactive
        env.TimeProvider.Advance(TimeSpan.FromSeconds(1));
        List<LobbyGameDto>? at76 = await env.Client.GetFromJsonAsync<List<LobbyGameDto>>("/api/lobby");
        Assert.NotNull(at76);
        Assert.Empty(at76);

        HttpResponseMessage staleJoinRes = await env.Client.PostAsJsonAsync(
            $"/api/lobby/{g1.GameId}/join",
            new JoinLobbyRequest("Bob"));
        Assert.Equal(HttpStatusCode.Conflict, staleJoinRes.StatusCode);

        // QuickMatch must skip stale g1 and create a new game
        QuickMatchResponse gSkip = await QuickMatchAsync(env.Client, "Skipper");
        Assert.Equal("White", gSkip.YourColor);
        Assert.NotEqual(g1.GameId, gSkip.GameId);
        // Cancel gSkip to keep lobby clean
        Assert.Equal(HttpStatusCode.OK, (await PostCancelAsync(env.Client, gSkip.GameId, gSkip.SeatToken)).StatusCode);

        // Anonymous GET must NOT revive g1
        Assert.Equal(HttpStatusCode.OK, (await env.Client.GetAsync($"/api/games/{g1.GameId}")).StatusCode);
        Assert.Empty((await env.Client.GetFromJsonAsync<List<LobbyGameDto>>("/api/lobby"))!);
        Assert.Equal(HttpStatusCode.Conflict, (await env.Client.PostAsJsonAsync($"/api/lobby/{g1.GameId}/join", new JoinLobbyRequest("Bob"))).StatusCode);

        // Invalid token GET must NOT revive g1
        Assert.Equal(HttpStatusCode.OK, (await GetGameWithTokenAsync(env.Client, g1.GameId, "invalid-token")).StatusCode);
        Assert.Empty((await env.Client.GetFromJsonAsync<List<LobbyGameDto>>("/api/lobby"))!);
        Assert.Equal(HttpStatusCode.Conflict, (await env.Client.PostAsJsonAsync($"/api/lobby/{g1.GameId}/join", new JoinLobbyRequest("Bob"))).StatusCode);

        // White token GET revives g1
        Assert.Equal(HttpStatusCode.OK, (await GetGameWithTokenAsync(env.Client, g1.GameId, g1.SeatToken)).StatusCode);
        List<LobbyGameDto>? revived = await env.Client.GetFromJsonAsync<List<LobbyGameDto>>("/api/lobby");
        Assert.NotNull(revived);
        Assert.Single(revived);
        Assert.Equal(g1.GameId, revived[0].GameId);

        HttpResponseMessage revivedJoinRes = await env.Client.PostAsJsonAsync(
            $"/api/lobby/{g1.GameId}/join",
            new JoinLobbyRequest("Bob"));
        Assert.Equal(HttpStatusCode.OK, revivedJoinRes.StatusCode);

        // Case 2: after expiring at 76s, White token GET revives and QuickMatch pairs with it
        QuickMatchResponse g2 = await QuickMatchAsync(env.Client, "Carol");
        env.TimeProvider.Advance(TimeSpan.FromSeconds(76));
        Assert.Empty((await env.Client.GetFromJsonAsync<List<LobbyGameDto>>("/api/lobby"))!);

        Assert.Equal(HttpStatusCode.OK, (await GetGameWithTokenAsync(env.Client, g2.GameId, g2.SeatToken)).StatusCode);
        QuickMatchResponse matchedG2 = await QuickMatchAsync(env.Client, "Dave");
        Assert.Equal("Black", matchedG2.YourColor);
        Assert.Equal(g2.GameId, matchedG2.GameId);
    }

    [Fact]
    public async Task CancelGame_ValidatesAuthStateAndDeletesWaitingGame()
    {
        using var env = await IsolatedLobbyApp.StartAsync();

        QuickMatchResponse pubGame = await QuickMatchAsync(env.Client, "Host");
        CreateGameResponse otherGame = await CreateGameAsync(env.Client, "human", "Other");

        // Unknown game -> 404 (even without token)
        Assert.Equal(HttpStatusCode.NotFound, (await PostCancelAsync(env.Client, "no-such-game", null)).StatusCode);

        // Missing token -> 401
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostCancelAsync(env.Client, pubGame.GameId, null)).StatusCode);

        // Wrong token / other game token -> 403
        Assert.Equal(HttpStatusCode.Forbidden, (await PostCancelAsync(env.Client, pubGame.GameId, "wrong-token")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostCancelAsync(env.Client, pubGame.GameId, otherGame.SeatToken)).StatusCode);

        // Valid cancel on public waiting game -> 200
        HttpResponseMessage cancelRes = await PostCancelAsync(env.Client, pubGame.GameId, pubGame.SeatToken);
        Assert.Equal(HttpStatusCode.OK, cancelRes.StatusCode);
        CancelGameResponse? canceled = await cancelRes.Content.ReadFromJsonAsync<CancelGameResponse>();
        Assert.NotNull(canceled);
        Assert.Equal(pubGame.GameId, canceled.GameId);
        Assert.True(canceled.Canceled);

        // Gone from lobby, GET, and double cancel -> 404
        List<LobbyGameDto>? lobby = await env.Client.GetFromJsonAsync<List<LobbyGameDto>>("/api/lobby");
        Assert.NotNull(lobby);
        Assert.DoesNotContain(lobby, g => g.GameId == pubGame.GameId);
        Assert.Equal(HttpStatusCode.NotFound, (await env.Client.GetAsync($"/api/games/{pubGame.GameId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostCancelAsync(env.Client, pubGame.GameId, pubGame.SeatToken)).StatusCode);

        // Valid cancel on private invite waiting game -> 200, then 404
        Assert.Equal(HttpStatusCode.OK, (await PostCancelAsync(env.Client, otherGame.GameId, otherGame.SeatToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await env.Client.GetAsync($"/api/games/{otherGame.GameId}")).StatusCode);

        // Started game: White -> 409, Black -> 403, missing -> 401
        QuickMatchResponse startedWhite = await QuickMatchAsync(env.Client, "WhitePlayer");
        QuickMatchResponse startedBlack = await QuickMatchAsync(env.Client, "BlackPlayer");
        Assert.Equal(startedWhite.GameId, startedBlack.GameId);
        Assert.Equal(HttpStatusCode.Conflict, (await PostCancelAsync(env.Client, startedWhite.GameId, startedWhite.SeatToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostCancelAsync(env.Client, startedWhite.GameId, startedBlack.SeatToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostCancelAsync(env.Client, startedWhite.GameId, null)).StatusCode);

        // Finished game (resigned): White -> 409
        using var resignReq = new HttpRequestMessage(HttpMethod.Post, $"/api/games/{startedWhite.GameId}/resign");
        resignReq.Headers.Add(ChessGameWebApp.SeatTokenHeader, startedBlack.SeatToken);
        Assert.Equal(HttpStatusCode.OK, (await env.Client.SendAsync(resignReq)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await PostCancelAsync(env.Client, startedWhite.GameId, startedWhite.SeatToken)).StatusCode);
    }

    [Fact]
    public async Task PlayerNameSanitization_HandlesEmptyControlCharsLengthAndSurrogatePairs()
    {
        // Unit assertions
        Assert.Equal("ゲスト", GameManager.NormalizePlayerName(null));
        Assert.Equal("ゲスト", GameManager.NormalizePlayerName(""));
        Assert.Equal("ゲスト", GameManager.NormalizePlayerName("   \t\n\r  "));
        Assert.Equal("ゲスト", GameManager.NormalizePlayerName("\0\n\r\t\x1b"));
        Assert.Equal("AliceBob", GameManager.NormalizePlayerName("  \0Alice\n\r\t\u001bBob  "));

        string twentyFive = new string('a', 25);
        Assert.Equal(new string('a', 20), GameManager.NormalizePlayerName(twentyFive));

        string nineteenPlusEmojiZ = new string('a', 19) + "😀z";
        string sanitizedEmojiZ = GameManager.NormalizePlayerName(nineteenPlusEmojiZ);
        Assert.Equal(new string('a', 19) + "😀", sanitizedEmojiZ);
        Assert.Equal(20, sanitizedEmojiZ.EnumerateRunes().Count());
        AssertNoUnpairedSurrogates(sanitizedEmojiZ);

        string twentyFiveEmojis = string.Concat(Enumerable.Repeat("😀", 25));
        string sanitizedEmojis = GameManager.NormalizePlayerName(twentyFiveEmojis);
        Assert.Equal(string.Concat(Enumerable.Repeat("😀", 20)), sanitizedEmojis);
        Assert.Equal(20, sanitizedEmojis.EnumerateRunes().Count());
        AssertNoUnpairedSurrogates(sanitizedEmojis);

        // Lone surrogate must be stripped without throwing
        string withLoneSurrogate = "A\uD83DB";
        string sanitizedLone = GameManager.NormalizePlayerName(withLoneSurrogate);
        Assert.Equal("AB", sanitizedLone);
        AssertNoUnpairedSurrogates(sanitizedLone);

        // HTTP assertions
        using var env = await IsolatedLobbyApp.StartAsync();

        QuickMatchResponse emptyName = await QuickMatchAsync(env.Client, "\0\n\r\t\x1b   ");
        Assert.Equal("ゲスト", emptyName.WhiteName);

        QuickMatchResponse joinedEmoji = await QuickMatchAsync(env.Client, nineteenPlusEmojiZ);
        Assert.Equal(emptyName.GameId, joinedEmoji.GameId);
        Assert.Equal(new string('a', 19) + "😀", joinedEmoji.BlackName);

        CreateGameResponse ctrlGame = await CreateGameAsync(env.Client, "human", "  太郎\0\n\r\t\u001b  ");
        Assert.Equal("太郎", ctrlGame.WhiteName);

        HttpResponseMessage lobbyJoinRes = await env.Client.PostAsJsonAsync(
            "/api/lobby/" + (await QuickMatchAsync(env.Client, twentyFiveEmojis)).GameId + "/join",
            new JoinLobbyRequest(twentyFive));
        Assert.Equal(HttpStatusCode.OK, lobbyJoinRes.StatusCode);
        JoinGameResponse? lobbyJoined = await lobbyJoinRes.Content.ReadFromJsonAsync<JoinGameResponse>();
        Assert.NotNull(lobbyJoined);
        Assert.Equal(string.Concat(Enumerable.Repeat("😀", 20)), lobbyJoined.WhiteName);
        Assert.Equal(new string('a', 20), lobbyJoined.BlackName);
    }

    [Fact]
    public async Task IndexHtml_ContainsLobbyAndBoardElements()
    {
        using var env = await IsolatedLobbyApp.StartAsync();

        HttpResponseMessage res = await env.Client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        string html = await res.Content.ReadAsStringAsync();

        Assert.Contains("quick-match-btn", html);
        Assert.Contains("lobby-list", html);
        Assert.Contains("player-name-input", html);
        Assert.Contains("invite-friend-btn", html);
        Assert.Contains("opponent-select", html);
        Assert.Contains("chess-board", html);
    }

    private static void AssertNoUnpairedSurrogates(string value)
    {
        int i = 0;
        while (i < value.Length)
        {
            Assert.True(Rune.TryGetRuneAt(value, i, out Rune rune), $"Unpaired surrogate at index {i}");
            i += rune.Utf16SequenceLength;
        }
    }

    private static async Task<QuickMatchResponse> QuickMatchAsync(HttpClient client, string? playerName)
    {
        HttpResponseMessage res = await client.PostAsJsonAsync("/api/matchmaking/quick", new QuickMatchRequest(playerName));
        res.EnsureSuccessStatusCode();
        QuickMatchResponse? dto = await res.Content.ReadFromJsonAsync<QuickMatchResponse>();
        Assert.NotNull(dto);
        return dto;
    }

    private static async Task<CreateGameResponse> CreateGameAsync(HttpClient client, string opponent, string? playerName)
    {
        HttpResponseMessage res = await client.PostAsJsonAsync("/api/games", new CreateGameRequest(opponent, playerName));
        res.EnsureSuccessStatusCode();
        CreateGameResponse? dto = await res.Content.ReadFromJsonAsync<CreateGameResponse>();
        Assert.NotNull(dto);
        return dto;
    }

    private static Task<HttpResponseMessage> GetGameWithTokenAsync(HttpClient client, string gameId, string seatToken)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, $"/api/games/{gameId}");
        req.Headers.Add(ChessGameWebApp.SeatTokenHeader, seatToken);
        return client.SendAsync(req);
    }

    private static Task<HttpResponseMessage> PostMoveAsync(HttpClient client, string gameId, string seatToken, MoveRequest move)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, $"/api/games/{gameId}/move");
        req.Headers.Add(ChessGameWebApp.SeatTokenHeader, seatToken);
        req.Content = JsonContent.Create(move);
        return client.SendAsync(req);
    }

    private static Task<HttpResponseMessage> PostCancelAsync(HttpClient client, string gameId, string? seatToken)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, $"/api/games/{gameId}/cancel");
        if (!string.IsNullOrEmpty(seatToken))
        {
            req.Headers.Add(ChessGameWebApp.SeatTokenHeader, seatToken);
        }
        return client.SendAsync(req);
    }

    private sealed class IsolatedLobbyApp : IDisposable
    {
        public string TempDir { get; }
        public WebApplication App { get; }
        public HttpClient Client { get; }
        public MutableTimeProvider TimeProvider { get; }

        private IsolatedLobbyApp(WebApplication app, HttpClient client, MutableTimeProvider timeProvider, string tempDir)
        {
            App = app;
            Client = client;
            TimeProvider = timeProvider;
            TempDir = tempDir;
        }

        public static async Task<IsolatedLobbyApp> StartAsync()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"chess-lobby-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            string dbPath = Path.Combine(tempDir, "chess.db");
            var timeProvider = new MutableTimeProvider();

            WebApplication app = ChessGameWebApp.BuildApp(
                args: new[] { "--urls", "http://127.0.0.1:0" },
                contentRootPath: ChessWebApiServerFixture.ResolveWebDirectory(),
                dbPath: dbPath,
                timeProvider: timeProvider,
                randomSource: new SeededRandomSource(2026),
                seedGames: 0);

            await app.StartAsync();
            var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            return new IsolatedLobbyApp(app, client, timeProvider, tempDir);
        }

        public void Dispose()
        {
            Client.Dispose();
            App.StopAsync().GetAwaiter().GetResult();
            App.DisposeAsync().AsTask().GetAwaiter().GetResult();
            if (Directory.Exists(TempDir))
            {
                try
                {
                    Directory.Delete(TempDir, recursive: true);
                }
                catch
                {
                    // Ignore
                }
            }
        }
    }
}
