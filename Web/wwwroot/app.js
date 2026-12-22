(() => {
  const PIECE_SYMBOLS = {
    White: {
      King: "\u2654",
      Queen: "\u2655",
      Rook: "\u2656",
      Bishop: "\u2657",
      Knight: "\u2658",
      Pawn: "\u2659"
    },
    Black: {
      King: "\u265A",
      Queen: "\u265B",
      Rook: "\u265C",
      Bishop: "\u265D",
      Knight: "\u265E",
      Pawn: "\u265F"
    }
  };

  const FILES = ["a", "b", "c", "d", "e", "f", "g", "h"];
  const GAME_POLL_INTERVAL_MS = 2000;
  const LOBBY_POLL_INTERVAL_MS = 3000;
  const ELAPSED_TIMER_INTERVAL_MS = 1000;
  const LAST_GAME_KEY = "chessgame:lastGameId";
  const PLAYER_NAME_KEY = "chessgame:playerName";
  const EMPTY_LOBBY_MESSAGE = "現在、対局待ちはありません。「すぐ対戦」を押すと対戦相手を待つことができます。";

  const headerSubtitleEl = document.getElementById("header-subtitle");
  const errorBannerEl = document.getElementById("error-banner");

  const lobbyViewEl = document.getElementById("lobby-view");
  const resumeGameBannerEl = document.getElementById("resume-game-banner");
  const resumeGameTextEl = document.getElementById("resume-game-text");
  const resumeGameBtn = document.getElementById("resume-game-btn");
  const playerNameInputEl = document.getElementById("player-name-input");
  const quickMatchBtn = document.getElementById("quick-match-btn");
  const inviteFriendBtn = document.getElementById("invite-friend-btn");
  const opponentSelectEl = document.getElementById("opponent-select");
  const lobbyCountEl = document.getElementById("lobby-count");
  const lobbyListEl = document.getElementById("lobby-list");

  const gameViewEl = document.getElementById("game-view");
  const boardEl = document.getElementById("chess-board");
  const rankLabelsEl = document.getElementById("rank-labels");
  const fileLabelsEl = document.getElementById("file-labels");
  const turnEl = document.getElementById("turn-indicator");
  const seatEl = document.getElementById("seat-indicator");
  const opponentBadgeEl = document.getElementById("opponent-badge");
  const opponentNameEl = document.getElementById("opponent-name");
  const backToLobbyBtn = document.getElementById("back-to-lobby-btn");
  const resignBtn = document.getElementById("resign-btn");
  const waitingPanelEl = document.getElementById("waiting-panel");
  const waitingTitleEl = document.getElementById("waiting-title");
  const waitingElapsedEl = document.getElementById("waiting-elapsed");
  const inviteBoxEl = document.getElementById("invite-box");
  const inviteInputEl = document.getElementById("invite-link-input");
  const copyInviteBtn = document.getElementById("copy-invite-btn");
  const copyFeedbackEl = document.getElementById("copy-feedback");
  const cancelWaitingBtn = document.getElementById("cancel-waiting-btn");
  const winnerBannerEl = document.getElementById("winner-banner");
  const gameIdEl = document.getElementById("game-id");
  const selectionInfoEl = document.getElementById("selection-info");

  let currentView = "lobby";
  let gameState = null;
  let seatToken = null;
  let inviteCode = null;
  let selectedSquare = null;
  let busy = false;
  let stateEpoch = 0;
  let mutationVersion = 0;
  let gamePollTimerId = null;
  let lobbyPollTimerId = null;
  let elapsedTimerId = null;
  let lastPerspectiveFlipped = null;
  let lobbyGames = [];
  let resumeGameInfo = null;

  function seatStorageKey(gameId) {
    return `chessgame:seat:${gameId}`;
  }

  function savePlayerName(value) {
    try {
      const trimmed = (value ?? "").trim();
      if (trimmed) {
        localStorage.setItem(PLAYER_NAME_KEY, trimmed);
      } else {
        localStorage.removeItem(PLAYER_NAME_KEY);
      }
    } catch {
      // Ignore storage errors
    }
  }

  function loadPlayerName() {
    try {
      return localStorage.getItem(PLAYER_NAME_KEY) ?? "";
    } catch {
      return "";
    }
  }

  function currentPlayerName() {
    return (playerNameInputEl.value ?? "").trim();
  }

  function saveSeatToStorage(gameId, token, color, invite) {
    try {
      localStorage.setItem(LAST_GAME_KEY, gameId);
      if (token) {
        localStorage.setItem(
          seatStorageKey(gameId),
          JSON.stringify({
            seatToken: token,
            color: color ?? null,
            inviteCode: invite ?? null
          })
        );
      }
    } catch {
      // Ignore storage quota/privacy mode errors
    }
  }

  function loadSeatFromStorage(gameId) {
    try {
      const raw = localStorage.getItem(seatStorageKey(gameId));
      if (!raw) {
        return null;
      }
      return JSON.parse(raw);
    } catch {
      return null;
    }
  }

  function clearSeatStorage(gameId) {
    try {
      if (gameId) {
        localStorage.removeItem(seatStorageKey(gameId));
        if (localStorage.getItem(LAST_GAME_KEY) === gameId) {
          localStorage.removeItem(LAST_GAME_KEY);
        }
      }
    } catch {
      // Ignore
    }
  }

  function clearLastGameKey(expectedGameId) {
    try {
      if (!expectedGameId || localStorage.getItem(LAST_GAME_KEY) === expectedGameId) {
        localStorage.removeItem(LAST_GAME_KEY);
      }
    } catch {
      // Ignore
    }
  }

  function colorLabel(color) {
    return color === "White" ? "白 (White)" : "黒 (Black)";
  }

  function opponentLabel(opponent) {
    switch (opponent) {
      case "human":
        return "対人";
      case "random":
        return "AI: ランダム";
      case "db":
        return "AI: DB統計";
      default:
        return opponent ?? "-";
    }
  }

  function formatOpponentName(state) {
    if (!state) {
      return "-";
    }

    const seatColor = state.yourColor ?? null;
    if (seatColor === "White") {
      if (state.blackJoined && state.blackName) {
        return state.blackName;
      }
      if (state.opponent === "random") {
        return "AI (ランダム)";
      }
      if (state.opponent === "db") {
        return "AI (DB統計)";
      }
      return "相手待ち";
    }

    if (seatColor === "Black") {
      return state.whiteName || "ゲスト";
    }

    const white = state.whiteName || "ゲスト";
    const black = state.blackJoined ? (state.blackName || "ゲスト") : "相手待ち";
    return `${white} vs ${black}`;
  }

  function formatElapsedAgo(seconds) {
    const safeSec = Number.isFinite(seconds) ? Math.max(0, Math.floor(seconds)) : 0;
    if (safeSec < 60) {
      return `${safeSec}秒前`;
    }
    const minutes = Math.floor(safeSec / 60);
    if (minutes < 60) {
      return `${minutes}分前`;
    }
    const hours = Math.floor(minutes / 60);
    return `${hours}時間前`;
  }

  function formatWaitingElapsed(createdAtIso) {
    const createdMs = Date.parse(createdAtIso ?? "");
    if (!Number.isFinite(createdMs)) {
      return "0秒";
    }
    const sec = Math.max(0, Math.floor((Date.now() - createdMs) / 1000));
    if (sec < 60) {
      return `${sec}秒`;
    }
    const minutes = Math.floor(sec / 60);
    const remSec = sec % 60;
    return `${minutes}分${remSec}秒`;
  }

  function squareNotation(x, y) {
    return `${FILES[x]}${y + 1}`;
  }

  function showError(message) {
    if (!message) {
      errorBannerEl.hidden = true;
      errorBannerEl.textContent = "";
      return;
    }
    errorBannerEl.textContent = message;
    errorBannerEl.hidden = false;
  }

  function buildInviteUrl(gameId, code) {
    return `${window.location.origin}/?game=${encodeURIComponent(gameId)}&invite=${encodeURIComponent(code)}`;
  }

  function updateUrlGameParam(gameId) {
    try {
      const target = gameId ? `/?game=${encodeURIComponent(gameId)}` : "/";
      window.history.replaceState(null, "", target);
    } catch {
      // Ignore
    }
  }

  function mySeatColor() {
    return gameState?.yourColor ?? null;
  }

  function isBoardFlipped() {
    return mySeatColor() === "Black";
  }

  function stopGamePolling() {
    if (gamePollTimerId !== null) {
      clearTimeout(gamePollTimerId);
      gamePollTimerId = null;
    }
  }

  function stopLobbyPolling() {
    if (lobbyPollTimerId !== null) {
      clearTimeout(lobbyPollTimerId);
      lobbyPollTimerId = null;
    }
  }

  function stopElapsedTimer() {
    if (elapsedTimerId !== null) {
      clearInterval(elapsedTimerId);
      elapsedTimerId = null;
    }
  }

  function stopAllTimers() {
    stopGamePolling();
    stopLobbyPolling();
    stopElapsedTimer();
  }

  function updateBusyControls() {
    quickMatchBtn.disabled = busy;
    inviteFriendBtn.disabled = busy;
    opponentSelectEl.disabled = busy;
    resumeGameBtn.disabled = busy;
    backToLobbyBtn.disabled = busy;
    cancelWaitingBtn.disabled = busy;
    copyInviteBtn.disabled = busy;

    const joinButtons = lobbyListEl.querySelectorAll("button.lobby-join-btn");
    for (const btn of joinButtons) {
      btn.disabled = busy;
    }

    const seatColor = mySeatColor();
    resignBtn.disabled = !seatColor || !gameState || gameState.isGameOver || busy;
  }

  function setView(view) {
    currentView = view;
    if (view === "lobby") {
      lobbyViewEl.hidden = false;
      gameViewEl.hidden = true;
      headerSubtitleEl.textContent = "ロビーから対戦相手を見つけるか、AIと対戦してください";
      stopGamePolling();
      stopElapsedTimer();
    } else {
      lobbyViewEl.hidden = true;
      gameViewEl.hidden = false;
      headerSubtitleEl.textContent = "駒をクリックしてから移動先をクリックして指してください";
      stopLobbyPolling();
    }
  }

  function renderResumeBanner() {
    if (!resumeGameInfo || currentView !== "lobby") {
      resumeGameBannerEl.hidden = true;
      resumeGameTextEl.textContent = "";
      return;
    }

    if (resumeGameInfo.status === "WaitingForOpponent") {
      resumeGameTextEl.textContent = resumeGameInfo.isPublic
        ? "公開の対局待ちがあります。"
        : "招待リンクの対局待ちがあります。";
    } else {
      resumeGameTextEl.textContent = `進行中の対局があります（相手: ${resumeGameInfo.opponentName}）`;
    }
    resumeGameBannerEl.hidden = false;
  }

  function renderLobby() {
    renderResumeBanner();
    const games = Array.isArray(lobbyGames) ? lobbyGames : [];
    lobbyCountEl.textContent = String(games.length);
    lobbyListEl.innerHTML = "";

    if (games.length === 0) {
      const empty = document.createElement("p");
      empty.className = "lobby-empty";
      empty.textContent = EMPTY_LOBBY_MESSAGE;
      lobbyListEl.appendChild(empty);
      return;
    }

    for (const item of games) {
      const row = document.createElement("div");
      row.className = "lobby-item";

      const info = document.createElement("div");
      info.className = "lobby-item-info";

      const nameEl = document.createElement("span");
      nameEl.className = "lobby-item-name";
      nameEl.textContent = item.whiteName || "ゲスト";

      const waitEl = document.createElement("span");
      waitEl.className = "lobby-item-wait";
      waitEl.textContent = formatElapsedAgo(item.waitingSeconds);

      info.appendChild(nameEl);
      info.appendChild(waitEl);

      const joinBtn = document.createElement("button");
      joinBtn.type = "button";
      joinBtn.className = "btn btn-primary lobby-join-btn";
      joinBtn.textContent = "参加";
      joinBtn.disabled = busy;
      joinBtn.addEventListener("click", () => joinLobbyGame(item.gameId));

      row.appendChild(info);
      row.appendChild(joinBtn);
      lobbyListEl.appendChild(row);
    }
  }

  function renderAxisLabels(flipped) {
    if (lastPerspectiveFlipped === flipped) {
      return;
    }
    lastPerspectiveFlipped = flipped;

    rankLabelsEl.innerHTML = "";
    for (let i = 0; i < 8; i++) {
      const y = flipped ? i : 7 - i;
      const span = document.createElement("span");
      span.textContent = String(y + 1);
      rankLabelsEl.appendChild(span);
    }

    fileLabelsEl.innerHTML = "";
    for (let i = 0; i < 8; i++) {
      const x = flipped ? 7 - i : i;
      const span = document.createElement("span");
      span.textContent = FILES[x];
      fileLabelsEl.appendChild(span);
    }
  }

  function syncElapsedTimer() {
    const shouldRun =
      currentView === "game" &&
      gameState !== null &&
      gameState.status === "WaitingForOpponent" &&
      Boolean(gameState.isPublic);

    if (!shouldRun) {
      stopElapsedTimer();
      return;
    }

    waitingElapsedEl.textContent = `経過: ${formatWaitingElapsed(gameState.createdAt)}`;
    if (elapsedTimerId === null) {
      elapsedTimerId = setInterval(() => {
        if (
          currentView !== "game" ||
          !gameState ||
          gameState.status !== "WaitingForOpponent" ||
          !gameState.isPublic
        ) {
          stopElapsedTimer();
          return;
        }
        waitingElapsedEl.textContent = `経過: ${formatWaitingElapsed(gameState.createdAt)}`;
      }, ELAPSED_TIMER_INTERVAL_MS);
    }
  }

  function renderGame() {
    const flipped = isBoardFlipped();
    renderAxisLabels(flipped);

    if (!gameState) {
      gameIdEl.textContent = "-";
      turnEl.textContent = "-";
      turnEl.className = "turn-value";
      seatEl.textContent = "-";
      seatEl.className = "seat-value";
      opponentBadgeEl.textContent = "-";
      opponentNameEl.textContent = "-";
      waitingPanelEl.hidden = true;
      waitingElapsedEl.hidden = true;
      inviteBoxEl.hidden = true;
      winnerBannerEl.hidden = true;
      selectionInfoEl.textContent = "選択中: なし";
      boardEl.innerHTML = "";
      stopElapsedTimer();
      return;
    }

    gameIdEl.textContent = gameState.gameId;
    opponentBadgeEl.textContent = opponentLabel(gameState.opponent);
    opponentNameEl.textContent = formatOpponentName(gameState);

    const seatColor = mySeatColor();
    seatEl.className = "seat-value";
    if (seatColor) {
      seatEl.textContent = colorLabel(seatColor);
      seatEl.classList.add(seatColor.toLowerCase());
    } else {
      seatEl.textContent = "観戦";
    }

    if (gameState.isGameOver) {
      turnEl.textContent = "終了";
      turnEl.className = "turn-value";
    } else if (gameState.status === "WaitingForOpponent") {
      turnEl.textContent = "相手待ち";
      turnEl.className = "turn-value";
    } else {
      turnEl.textContent = colorLabel(gameState.currentTurn);
      turnEl.className = `turn-value ${gameState.currentTurn.toLowerCase()}`;
    }

    if (gameState.status === "WaitingForOpponent") {
      waitingPanelEl.hidden = false;
      if (gameState.isPublic) {
        waitingTitleEl.textContent = "相手を探しています...";
        waitingElapsedEl.hidden = false;
        inviteBoxEl.hidden = true;
        inviteInputEl.value = "";
        copyFeedbackEl.textContent = "";
      } else {
        waitingTitleEl.textContent = "相手の参加を待っています...";
        waitingElapsedEl.hidden = true;
        waitingElapsedEl.textContent = "";
        if (inviteCode && !gameState.blackJoined) {
          inviteBoxEl.hidden = false;
          inviteInputEl.value = buildInviteUrl(gameState.gameId, inviteCode);
        } else {
          inviteBoxEl.hidden = true;
          inviteInputEl.value = "";
        }
      }
      cancelWaitingBtn.hidden = seatColor !== "White";
    } else {
      waitingPanelEl.hidden = true;
      waitingElapsedEl.hidden = true;
      waitingElapsedEl.textContent = "";
      inviteBoxEl.hidden = true;
      copyFeedbackEl.textContent = "";
    }

    syncElapsedTimer();

    if (gameState.isGameOver) {
      if (gameState.isDraw) {
        winnerBannerEl.textContent = "引き分け (Draw)";
      } else if (gameState.winner) {
        const reason = gameState.resignedBy
          ? `（${colorLabel(gameState.resignedBy)} が投了）`
          : "";
        winnerBannerEl.textContent = `勝者: ${colorLabel(gameState.winner)} ${reason}`;
      }
      winnerBannerEl.hidden = false;
    } else {
      winnerBannerEl.hidden = true;
      winnerBannerEl.textContent = "";
    }

    selectionInfoEl.textContent = selectedSquare
      ? `選択中: ${squareNotation(selectedSquare.x, selectedSquare.y)}`
      : "選択中: なし";

    boardEl.innerHTML = "";
    for (let rowIdx = 0; rowIdx < 8; rowIdx++) {
      const y = flipped ? rowIdx : 7 - rowIdx;
      for (let colIdx = 0; colIdx < 8; colIdx++) {
        const x = flipped ? 7 - colIdx : colIdx;
        const sqBtn = document.createElement("button");
        sqBtn.type = "button";
        const isLight = (x + y) % 2 === 1;
        sqBtn.className = `square ${isLight ? "light" : "dark"}`;
        sqBtn.dataset.x = String(x);
        sqBtn.dataset.y = String(y);
        sqBtn.setAttribute("aria-label", squareNotation(x, y));

        if (
          gameState.lastMove &&
          ((gameState.lastMove.fromX === x && gameState.lastMove.fromY === y) ||
            (gameState.lastMove.toX === x && gameState.lastMove.toY === y))
        ) {
          sqBtn.classList.add("last-move");
        }

        if (selectedSquare && selectedSquare.x === x && selectedSquare.y === y) {
          sqBtn.classList.add("selected");
        }

        const piece = gameState.board[y][x];
        if (piece) {
          const span = document.createElement("span");
          span.className = piece.color === "White" ? "piece-white" : "piece-black";
          span.textContent = PIECE_SYMBOLS[piece.color]?.[piece.kind] ?? "?";
          sqBtn.appendChild(span);
          sqBtn.setAttribute(
            "aria-label",
            `${squareNotation(x, y)} ${piece.color} ${piece.kind}`
          );
        }

        sqBtn.addEventListener("click", () => onSquareClick(x, y));
        boardEl.appendChild(sqBtn);
      }
    }
  }

  function render() {
    if (currentView === "lobby") {
      renderLobby();
    } else {
      renderGame();
    }
    updateBusyControls();
  }

  function stateSignature(state) {
    if (!state) {
      return "";
    }
    return [
      state.gameId,
      state.status,
      state.blackJoined,
      state.moveCount,
      state.currentTurn,
      state.isGameOver,
      state.winner ?? "",
      state.isDraw,
      state.yourColor ?? "",
      state.whiteName ?? "",
      state.blackName ?? "",
      state.isPublic ? "1" : "0"
    ].join("|");
  }

  function scheduleGamePolling() {
    stopGamePolling();
    if (
      currentView !== "game" ||
      !gameState ||
      gameState.isGameOver ||
      gameState.opponent !== "human"
    ) {
      return;
    }

    const scheduledEpoch = stateEpoch;
    gamePollTimerId = setTimeout(async () => {
      const shouldContinue = await pollGameState(scheduledEpoch);
      if (shouldContinue && scheduledEpoch === stateEpoch && currentView === "game") {
        scheduleGamePolling();
      }
    }, GAME_POLL_INTERVAL_MS);
  }

  function scheduleLobbyPolling() {
    stopLobbyPolling();
    if (currentView !== "lobby") {
      return;
    }

    const scheduledEpoch = stateEpoch;
    lobbyPollTimerId = setTimeout(async () => {
      await fetchLobbyGames(scheduledEpoch);
      if (scheduledEpoch === stateEpoch && currentView === "lobby") {
        scheduleLobbyPolling();
      }
    }, LOBBY_POLL_INTERVAL_MS);
  }

  async function fetchLobbyGames(expectedEpoch) {
    if (expectedEpoch !== stateEpoch || currentView !== "lobby") {
      return;
    }

    const startedMutation = mutationVersion;
    try {
      const res = await fetch("/api/lobby");
      if (expectedEpoch !== stateEpoch || currentView !== "lobby") {
        return;
      }
      if (startedMutation !== mutationVersion) {
        return;
      }
      if (!res.ok) {
        return;
      }

      const data = await res.json();
      if (expectedEpoch !== stateEpoch || currentView !== "lobby") {
        return;
      }
      if (startedMutation !== mutationVersion) {
        return;
      }

      lobbyGames = Array.isArray(data) ? data : [];
      renderLobby();
      updateBusyControls();
    } catch {
      // Transient lobby polling errors are ignored until next tick
    }
  }

  async function pollGameState(expectedEpoch) {
    if (
      expectedEpoch !== stateEpoch ||
      currentView !== "game" ||
      !gameState ||
      gameState.isGameOver
    ) {
      return false;
    }
    if (busy) {
      return true;
    }

    const gameId = gameState.gameId;
    const startedMutation = mutationVersion;
    const headers = {};
    if (seatToken) {
      headers["X-Seat-Token"] = seatToken;
    }

    try {
      const res = await fetch(`/api/games/${encodeURIComponent(gameId)}`, { headers });
      if (expectedEpoch !== stateEpoch || currentView !== "game") {
        return false;
      }
      if (startedMutation !== mutationVersion || busy) {
        return true;
      }

      if (res.status === 404) {
        stopGamePolling();
        clearSeatStorage(gameId);
        if (resumeGameInfo?.gameId === gameId) {
          resumeGameInfo = null;
        }
        await enterLobby("対局が取り消されたか期限切れになりました。");
        return false;
      }

      if (!res.ok) {
        return true;
      }

      const nextState = await res.json();
      if (expectedEpoch !== stateEpoch || currentView !== "game") {
        return false;
      }
      if (startedMutation !== mutationVersion || busy) {
        return true;
      }

      if (nextState.blackJoined) {
        inviteCode = null;
        if (seatToken) {
          saveSeatToStorage(nextState.gameId, seatToken, nextState.yourColor, null);
        }
      }

      if (stateSignature(nextState) === stateSignature(gameState)) {
        return !gameState.isGameOver;
      }

      gameState = nextState;

      if (selectedSquare) {
        const piece = gameState.board[selectedSquare.y]?.[selectedSquare.x];
        const seatColor = mySeatColor();
        if (
          !piece ||
          !seatColor ||
          piece.color !== seatColor ||
          gameState.currentTurn !== seatColor ||
          gameState.isGameOver
        ) {
          selectedSquare = null;
        }
      }

      render();
      if (gameState.isGameOver) {
        stopGamePolling();
        return false;
      }
      return true;
    } catch {
      return (
        expectedEpoch === stateEpoch &&
        currentView === "game" &&
        Boolean(gameState) &&
        !gameState.isGameOver
      );
    }
  }

  async function enterLobby(errorMessage = "") {
    stateEpoch++;
    mutationVersion++;
    stopAllTimers();
    gameState = null;
    seatToken = null;
    inviteCode = null;
    selectedSquare = null;
    updateUrlGameParam(null);
    setView("lobby");
    showError(errorMessage);
    render();
    const epoch = stateEpoch;
    await fetchLobbyGames(epoch);
    if (epoch === stateEpoch && currentView === "lobby") {
      scheduleLobbyPolling();
    }
  }

  function enterGame(data, token, code) {
    gameState = data;
    seatToken = token ?? null;
    inviteCode = code ?? null;
    selectedSquare = null;
    resumeGameInfo = null;
    if (seatToken) {
      saveSeatToStorage(data.gameId, seatToken, data.yourColor, inviteCode);
    }
    updateUrlGameParam(data.gameId);
    setView("game");
  }

  async function onSquareClick(x, y) {
    if (!gameState || busy || gameState.isGameOver || currentView !== "game") {
      return;
    }

    if (gameState.status === "WaitingForOpponent") {
      showError("対戦相手の参加を待っています。");
      return;
    }

    const seatColor = mySeatColor();
    if (!seatColor) {
      showError("この対局の席トークンがありません（観戦モード）。");
      return;
    }

    if (gameState.currentTurn !== seatColor) {
      showError("相手の手番です。");
      return;
    }

    const clickedPiece = gameState.board[y][x];

    if (!selectedSquare) {
      if (!clickedPiece) {
        showError("移動元に駒がありません。");
        return;
      }
      if (clickedPiece.color !== seatColor) {
        showError("自分の駒を選択してください。");
        return;
      }
      showError("");
      selectedSquare = { x, y };
      render();
      return;
    }

    if (selectedSquare.x === x && selectedSquare.y === y) {
      selectedSquare = null;
      showError("");
      render();
      return;
    }

    if (clickedPiece && clickedPiece.color === seatColor) {
      selectedSquare = { x, y };
      showError("");
      render();
      return;
    }

    await sendMove(selectedSquare.x, selectedSquare.y, x, y);
  }

  function confirmReplaceResumeGame() {
    if (!resumeGameInfo) {
      return true;
    }
    return window.confirm("元の対局に戻れなくなります。新しい対局を始めますか？");
  }

  async function quickMatch() {
    if (busy || !confirmReplaceResumeGame()) {
      return;
    }

    const playerName = currentPlayerName();
    savePlayerName(playerName);

    stateEpoch++;
    mutationVersion++;
    stopAllTimers();
    busy = true;
    showError("");
    updateBusyControls();

    const opEpoch = stateEpoch;
    try {
      const res = await fetch("/api/matchmaking/quick", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ playerName })
      });
      if (opEpoch !== stateEpoch) {
        return;
      }

      const data = await res.json();
      if (opEpoch !== stateEpoch) {
        return;
      }

      if (!res.ok) {
        showError(data.error ?? "クイックマッチの開始に失敗しました。");
        return;
      }

      enterGame(data, data.seatToken ?? null, null);
    } catch {
      if (opEpoch === stateEpoch) {
        showError("サーバーとの通信に失敗しました。");
      }
    } finally {
      if (opEpoch === stateEpoch) {
        busy = false;
        render();
        if (currentView === "game") {
          scheduleGamePolling();
        } else if (currentView === "lobby") {
          scheduleLobbyPolling();
        }
      }
    }
  }

  async function createGameWithOpponent(opponent) {
    if (busy || !confirmReplaceResumeGame()) {
      return;
    }

    const playerName = currentPlayerName();
    savePlayerName(playerName);

    stateEpoch++;
    mutationVersion++;
    stopAllTimers();
    busy = true;
    copyFeedbackEl.textContent = "";
    showError("");
    updateBusyControls();

    const opEpoch = stateEpoch;
    try {
      const res = await fetch("/api/games", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ opponent, playerName })
      });
      if (opEpoch !== stateEpoch) {
        return;
      }

      const data = await res.json();
      if (opEpoch !== stateEpoch) {
        return;
      }

      if (!res.ok) {
        showError(data.error ?? "新規ゲームの作成に失敗しました。");
        return;
      }

      enterGame(data, data.seatToken ?? null, data.inviteCode ?? null);
    } catch {
      if (opEpoch === stateEpoch) {
        showError("サーバーとの通信に失敗しました。");
      }
    } finally {
      if (opEpoch === stateEpoch) {
        busy = false;
        render();
        if (currentView === "game") {
          scheduleGamePolling();
        } else if (currentView === "lobby") {
          scheduleLobbyPolling();
        }
      }
    }
  }

  async function joinLobbyGame(gameId) {
    if (busy || !confirmReplaceResumeGame()) {
      return;
    }

    const playerName = currentPlayerName();
    savePlayerName(playerName);

    stateEpoch++;
    mutationVersion++;
    stopAllTimers();
    busy = true;
    showError("");
    updateBusyControls();

    const opEpoch = stateEpoch;
    let shouldRefreshLobby = false;

    try {
      const res = await fetch(`/api/lobby/${encodeURIComponent(gameId)}/join`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ playerName })
      });
      if (opEpoch !== stateEpoch) {
        return;
      }

      const data = await res.json();
      if (opEpoch !== stateEpoch) {
        return;
      }

      if (res.ok) {
        enterGame(data, data.seatToken ?? null, null);
        return;
      }

      showError(data.error ?? "対局への参加に失敗しました。");
      if (res.status === 409 || res.status === 404) {
        shouldRefreshLobby = true;
      }
    } catch {
      if (opEpoch === stateEpoch) {
        showError("サーバーとの通信に失敗しました。");
      }
    } finally {
      if (opEpoch === stateEpoch) {
        busy = false;
        render();
        if (currentView === "game") {
          scheduleGamePolling();
        } else if (shouldRefreshLobby) {
          await fetchLobbyGames(opEpoch);
          if (opEpoch === stateEpoch && currentView === "lobby") {
            scheduleLobbyPolling();
          }
        } else if (currentView === "lobby") {
          scheduleLobbyPolling();
        }
      }
    }
  }

  async function joinExistingGame(gameId, code) {
    stateEpoch++;
    mutationVersion++;
    stopAllTimers();
    busy = true;
    selectedSquare = null;
    inviteCode = null;
    showError("");
    setView("game");
    render();

    const opEpoch = stateEpoch;
    const existingStored = loadSeatFromStorage(gameId);
    const playerName = currentPlayerName();

    try {
      updateUrlGameParam(gameId);

      if (existingStored?.seatToken) {
        const restored = await fetchGameById(gameId, existingStored.seatToken, false, opEpoch);
        if (opEpoch !== stateEpoch) {
          return;
        }
        if (!restored) {
          return;
        }
        if (gameState?.yourColor) {
          return;
        }
        clearSeatStorage(gameId);
      }

      const res = await fetch(`/api/games/${encodeURIComponent(gameId)}/join`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ inviteCode: code, playerName })
      });
      if (opEpoch !== stateEpoch) {
        return;
      }

      const data = await res.json();
      if (opEpoch !== stateEpoch) {
        return;
      }

      if (res.ok) {
        enterGame(data, data.seatToken ?? null, null);
        return;
      }

      showError(data.error ?? "対局への参加に失敗しました。");
      await fetchGameById(gameId, null, true, opEpoch);
    } catch {
      if (opEpoch === stateEpoch) {
        updateUrlGameParam(gameId);
        showError("サーバーとの通信に失敗しました。");
      }
    } finally {
      if (opEpoch === stateEpoch) {
        busy = false;
        render();
        if (currentView === "game") {
          scheduleGamePolling();
        } else if (currentView === "lobby") {
          await fetchLobbyGames(opEpoch);
          if (opEpoch === stateEpoch && currentView === "lobby") {
            scheduleLobbyPolling();
          }
        }
      }
    }
  }

  async function fetchGameById(gameId, token, preserveError = false, expectedEpoch = stateEpoch) {
    const headers = {};
    if (token) {
      headers["X-Seat-Token"] = token;
    }

    try {
      const res = await fetch(`/api/games/${encodeURIComponent(gameId)}`, { headers });
      if (expectedEpoch !== stateEpoch) {
        return false;
      }

      if (res.status === 404) {
        clearSeatStorage(gameId);
        if (resumeGameInfo?.gameId === gameId) {
          resumeGameInfo = null;
        }
        gameState = null;
        seatToken = null;
        inviteCode = null;
        updateUrlGameParam(null);
        setView("lobby");
        showError("指定された対局が見つからないか期限切れです。");
        return false;
      }

      const data = await res.json();
      if (expectedEpoch !== stateEpoch) {
        return false;
      }

      if (!res.ok) {
        showError(data.error ?? "対局の取得に失敗しました。");
        return false;
      }

      gameState = data;
      if (data.yourColor && token) {
        seatToken = token;
        const stored = loadSeatFromStorage(gameId);
        inviteCode = data.blackJoined ? null : stored?.inviteCode ?? null;
        saveSeatToStorage(data.gameId, seatToken, data.yourColor, inviteCode);
      } else {
        seatToken = null;
        inviteCode = null;
      }

      if (!preserveError) {
        showError("");
      }
      return true;
    } catch {
      if (expectedEpoch === stateEpoch) {
        showError("サーバーとの通信に失敗しました。");
      }
      return false;
    }
  }

  async function onBackToLobbyClick() {
    if (busy) {
      return;
    }

    if (gameState) {
      const seatColor = mySeatColor();
      if (seatColor && gameState.status === "InProgress") {
        const ok = window.confirm(
          "ロビーに戻りますか？（対局は投了扱いにならず、あとから戻ることができます）"
        );
        if (!ok) {
          return;
        }
        resumeGameInfo = {
          gameId: gameState.gameId,
          seatToken,
          yourColor: seatColor,
          opponentName: formatOpponentName(gameState),
          status: gameState.status,
          isPublic: Boolean(gameState.isPublic)
        };
      } else if (seatColor && gameState.status === "WaitingForOpponent") {
        if (gameState.isPublic) {
          const ok = window.confirm("対戦相手の募集を取り消してロビーに戻りますか？");
          if (!ok) {
            return;
          }
          await cancelWaitingGame();
          return;
        }
        const ok = window.confirm(
          "ロビーに戻りますか？（待ちをやめる場合は「キャンセル」を使ってください）"
        );
        if (!ok) {
          return;
        }
        resumeGameInfo = {
          gameId: gameState.gameId,
          seatToken,
          yourColor: seatColor,
          opponentName: formatOpponentName(gameState),
          status: gameState.status,
          isPublic: Boolean(gameState.isPublic)
        };
      } else {
        if (gameState.isGameOver) {
          clearLastGameKey(gameState.gameId);
        }
        resumeGameInfo = null;
      }
    }

    await enterLobby("");
  }

  async function onResumeGameClick() {
    if (busy || !resumeGameInfo?.gameId) {
      return;
    }

    const info = resumeGameInfo;
    stateEpoch++;
    mutationVersion++;
    stopAllTimers();
    busy = true;
    showError("");
    updateBusyControls();

    const opEpoch = stateEpoch;
    try {
      const ok = await fetchGameById(info.gameId, info.seatToken, false, opEpoch);
      if (opEpoch !== stateEpoch) {
        return;
      }

      if (ok && gameState) {
        resumeGameInfo = null;
        updateUrlGameParam(gameState.gameId);
        setView("game");
      }
    } finally {
      if (opEpoch === stateEpoch) {
        busy = false;
        render();
        if (currentView === "game") {
          scheduleGamePolling();
        } else if (currentView === "lobby") {
          await fetchLobbyGames(opEpoch);
          if (opEpoch === stateEpoch && currentView === "lobby") {
            scheduleLobbyPolling();
          }
        }
      }
    }
  }

  async function cancelWaitingGame() {
    if (!gameState || busy || !seatToken || gameState.status !== "WaitingForOpponent") {
      return;
    }

    const gameId = gameState.gameId;
    const token = seatToken;
    stateEpoch++;
    mutationVersion++;
    stopAllTimers();
    busy = true;
    showError("");
    updateBusyControls();

    const opEpoch = stateEpoch;
    let shouldEnterLobby = false;
    let lobbyErrorMessage = "";

    try {
      const res = await fetch(`/api/games/${encodeURIComponent(gameId)}/cancel`, {
        method: "POST",
        headers: { "X-Seat-Token": token }
      });
      if (opEpoch !== stateEpoch) {
        return;
      }

      if (res.ok) {
        clearSeatStorage(gameId);
        if (resumeGameInfo?.gameId === gameId) {
          resumeGameInfo = null;
        }
        shouldEnterLobby = true;
        return;
      }

      let message = "";
      try {
        const errData = await res.json();
        message = errData?.error ?? "";
      } catch {
        message = "";
      }

      if (opEpoch !== stateEpoch) {
        return;
      }

      if (res.status === 409) {
        showError(message || "すでに対局が開始されているため取り消せませんでした。");
        await fetchGameById(gameId, token, true, opEpoch);
        return;
      }

      if (res.status === 404) {
        clearSeatStorage(gameId);
        if (resumeGameInfo?.gameId === gameId) {
          resumeGameInfo = null;
        }
        lobbyErrorMessage = message || "指定された対局が見つからないか取り消されています。";
        shouldEnterLobby = true;
        return;
      }

      showError(message || "対局の取り消しに失敗しました。");
    } catch {
      if (opEpoch === stateEpoch) {
        showError("サーバーとの通信に失敗しました。");
      }
    } finally {
      if (opEpoch === stateEpoch) {
        busy = false;
        if (shouldEnterLobby) {
          await enterLobby(lobbyErrorMessage);
        } else {
          render();
          if (currentView === "game") {
            scheduleGamePolling();
          }
        }
      }
    }
  }

  async function sendMove(fromX, fromY, toX, toY) {
    mutationVersion++;
    busy = true;
    render();

    const opEpoch = stateEpoch;
    const headers = { "Content-Type": "application/json" };
    if (seatToken) {
      headers["X-Seat-Token"] = seatToken;
    }

    try {
      const res = await fetch(`/api/games/${encodeURIComponent(gameState.gameId)}/move`, {
        method: "POST",
        headers,
        body: JSON.stringify({ fromX, fromY, toX, toY })
      });
      if (opEpoch !== stateEpoch) {
        return;
      }

      const data = await res.json();
      if (opEpoch !== stateEpoch) {
        return;
      }

      if (!res.ok) {
        selectedSquare = null;
        showError(data.error ?? "その移動はできません。");
        return;
      }
      selectedSquare = null;
      showError("");
      gameState = data;
    } catch {
      if (opEpoch === stateEpoch) {
        selectedSquare = null;
        showError("サーバーとの通信に失敗しました。");
      }
    } finally {
      if (opEpoch === stateEpoch) {
        busy = false;
        render();
        if (gameState?.isGameOver) {
          stopGamePolling();
        }
      }
    }
  }

  async function resignGame() {
    if (!gameState || busy || gameState.isGameOver || !seatToken) {
      return;
    }

    mutationVersion++;
    busy = true;
    selectedSquare = null;
    showError("");
    render();

    const opEpoch = stateEpoch;
    try {
      const res = await fetch(`/api/games/${encodeURIComponent(gameState.gameId)}/resign`, {
        method: "POST",
        headers: { "X-Seat-Token": seatToken }
      });
      if (opEpoch !== stateEpoch) {
        return;
      }

      const data = await res.json();
      if (opEpoch !== stateEpoch) {
        return;
      }

      if (!res.ok) {
        showError(data.error ?? "投了処理に失敗しました。");
        return;
      }
      gameState = data;
    } catch {
      if (opEpoch === stateEpoch) {
        showError("サーバーとの通信に失敗しました。");
      }
    } finally {
      if (opEpoch === stateEpoch) {
        busy = false;
        render();
        if (gameState?.isGameOver) {
          stopGamePolling();
        }
      }
    }
  }

  async function copyInviteLink() {
    const text = inviteInputEl.value;
    if (!text) {
      return;
    }

    if (navigator.clipboard && window.isSecureContext) {
      try {
        await navigator.clipboard.writeText(text);
        copyFeedbackEl.textContent = "招待リンクをコピーしました。";
        return;
      } catch {
        // Fall through to execCommand fallback
      }
    }

    try {
      inviteInputEl.focus();
      inviteInputEl.select();
      inviteInputEl.setSelectionRange(0, text.length);
      const copied = document.execCommand("copy");
      if (copied) {
        copyFeedbackEl.textContent = "招待リンクをコピーしました。";
        return;
      }
    } catch {
      // Fall through to manual copy instruction
    }

    inviteInputEl.focus();
    inviteInputEl.select();
    copyFeedbackEl.textContent = "自動コピーできないため選択しました。Ctrl/Cmd+C でコピーしてください。";
  }

  async function initializeApp() {
    renderAxisLabels(false);
    playerNameInputEl.value = loadPlayerName();

    const params = new URLSearchParams(window.location.search);
    const urlGameId = params.get("game");
    const urlInvite = params.get("invite");

    if (urlGameId && urlInvite) {
      await joinExistingGame(urlGameId, urlInvite);
      return;
    }

    if (urlGameId) {
      stateEpoch++;
      busy = true;
      setView("game");
      render();
      const opEpoch = stateEpoch;
      const stored = loadSeatFromStorage(urlGameId);
      const ok = await fetchGameById(urlGameId, stored?.seatToken ?? null, false, opEpoch);
      if (opEpoch !== stateEpoch) {
        return;
      }
      busy = false;
      if (ok && gameState) {
        setView("game");
        render();
        scheduleGamePolling();
      } else {
        setView("lobby");
        render();
        await fetchLobbyGames(opEpoch);
        if (opEpoch === stateEpoch && currentView === "lobby") {
          scheduleLobbyPolling();
        }
      }
      return;
    }

    let lastGameId = null;
    try {
      lastGameId = localStorage.getItem(LAST_GAME_KEY);
    } catch {
      lastGameId = null;
    }

    if (lastGameId) {
      const stored = loadSeatFromStorage(lastGameId);
      if (stored?.seatToken) {
        stateEpoch++;
        const opEpoch = stateEpoch;
        const ok = await fetchGameById(lastGameId, stored.seatToken, false, opEpoch);
        if (opEpoch !== stateEpoch) {
          return;
        }
        if (ok && gameState && gameState.yourColor && !gameState.isGameOver) {
          updateUrlGameParam(gameState.gameId);
          setView("game");
          render();
          scheduleGamePolling();
          return;
        }
        clearLastGameKey(lastGameId);
        gameState = null;
        seatToken = null;
        inviteCode = null;
      } else {
        clearLastGameKey(lastGameId);
      }
    }

    await enterLobby("");
  }

  playerNameInputEl.addEventListener("input", () => savePlayerName(playerNameInputEl.value));
  playerNameInputEl.addEventListener("change", () => savePlayerName(playerNameInputEl.value));
  quickMatchBtn.addEventListener("click", quickMatch);
  inviteFriendBtn.addEventListener("click", () => createGameWithOpponent("human"));
  opponentSelectEl.addEventListener("change", () => {
    const selected = opponentSelectEl.value;
    if (selected === "random" || selected === "db") {
      opponentSelectEl.value = "";
      createGameWithOpponent(selected);
    }
  });
  resumeGameBtn.addEventListener("click", onResumeGameClick);
  backToLobbyBtn.addEventListener("click", onBackToLobbyClick);
  cancelWaitingBtn.addEventListener("click", cancelWaitingGame);
  resignBtn.addEventListener("click", resignGame);
  copyInviteBtn.addEventListener("click", copyInviteLink);

  initializeApp();
})();
