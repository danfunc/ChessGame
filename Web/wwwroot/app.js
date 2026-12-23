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

  const PROMOTION_CHOICES = [
    { kind: "Queen", label: "クイーン" },
    { kind: "Rook", label: "ルーク" },
    { kind: "Bishop", label: "ビショップ" },
    { kind: "Knight", label: "ナイト" }
  ];

  const FILES = ["a", "b", "c", "d", "e", "f", "g", "h"];
  // 変更通知 (SSE) がつながっている間の予備の確認。在席の知らせも兼ね、サーバーは 75 秒途絶えると離席とみなす。
  const GAME_POLL_LIVE_INTERVAL_MS = 20000;
  // 変更通知が使えないときの確認。変わっていなければ 304 が返る。
  const GAME_POLL_FALLBACK_INTERVAL_MS = 2000;
  const CHANGE_SOURCE_REOPEN_MS = 30000;
  const LOBBY_POLL_INTERVAL_MS = 3000;
  const ELAPSED_TIMER_INTERVAL_MS = 1000;
  const DRAG_THRESHOLD_PX = 6;
  const CLOCK_TICK_INTERVAL_MS = 200;
  const LOW_TIME_THRESHOLD_MS = 30000;
  const QUICK_MATCH_TIMEOUT_SEC = 180;
  const ALLOWED_TIME_CONTROLS = ["5+0", "10+0", "15+10"];
  const DEFAULT_TIME_CONTROL = "10+0";
  const LAST_GAME_KEY = "chessgame:lastGameId";
  const PLAYER_NAME_KEY = "chessgame:playerName";
  const TIME_CONTROL_KEY = "chessgame:timeControl";
  const EMPTY_LOBBY_MESSAGE = "現在、対局待ちはありません。「すぐ対戦」を押すと対戦相手を待つことができます。";

  const headerSubtitleEl = document.getElementById("header-subtitle");
  const errorBannerEl = document.getElementById("error-banner");

  const lobbyViewEl = document.getElementById("lobby-view");
  const resumeGameBannerEl = document.getElementById("resume-game-banner");
  const resumeGameTextEl = document.getElementById("resume-game-text");
  const resumeGameBtn = document.getElementById("resume-game-btn");
  const playerNameInputEl = document.getElementById("player-name-input");
  const timeControlGroupEl = document.getElementById("time-control-group");
  const quickMatchBtn = document.getElementById("quick-match-btn");
  const inviteFriendBtn = document.getElementById("invite-friend-btn");
  const opponentSelectEl = document.getElementById("opponent-select");
  const lobbyCountEl = document.getElementById("lobby-count");
  const lobbyListEl = document.getElementById("lobby-list");

  const gameViewEl = document.getElementById("game-view");
  const boardEl = document.getElementById("chess-board");
  const rankLabelsEl = document.getElementById("rank-labels");
  const fileLabelsEl = document.getElementById("file-labels");
  const topPlayerBarEl = document.getElementById("top-player-bar");
  const topPlayerDotEl = document.getElementById("top-player-dot");
  const topPlayerNameEl = document.getElementById("top-player-name");
  const topPlayerClockEl = document.getElementById("top-player-clock");
  const bottomPlayerBarEl = document.getElementById("bottom-player-bar");
  const bottomPlayerDotEl = document.getElementById("bottom-player-dot");
  const bottomPlayerNameEl = document.getElementById("bottom-player-name");
  const bottomPlayerClockEl = document.getElementById("bottom-player-clock");
  const turnEl = document.getElementById("turn-indicator");
  const seatEl = document.getElementById("seat-indicator");
  const opponentBadgeEl = document.getElementById("opponent-badge");
  const timeControlBadgeEl = document.getElementById("time-control-badge");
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
  const retryQuickMatchBtn = document.getElementById("retry-quick-match-btn");
  const timeoutPlayAiBtn = document.getElementById("timeout-play-ai-btn");
  const firstMoveBannerEl = document.getElementById("first-move-banner");
  const winnerBannerEl = document.getElementById("winner-banner");
  const gameIdEl = document.getElementById("game-id");
  const selectionInfoEl = document.getElementById("selection-info");
  const promotionDialogEl = document.getElementById("promotion-dialog");
  const promotionOptionsEl = document.getElementById("promotion-options");
  const promotionCancelBtn = document.getElementById("promotion-cancel-btn");

  let currentView = "lobby";
  let gameState = null;
  let seatToken = null;
  let inviteCode = null;
  let selectedSquare = null;
  let pendingPromotion = null;
  let drag = null;
  let suppressClick = false;
  let busy = false;
  let stateEpoch = 0;
  let mutationVersion = 0;
  let gamePollTimerId = null;
  let changeSource = null;
  let changeSourceLive = false;
  let changeSourceOpenedAt = null;
  let notifiedVersion = 0;
  let fetchingEpoch = null;
  let lobbyPollTimerId = null;
  let elapsedTimerId = null;
  let clockTimerId = null;
  let zeroPollTimerId = null;
  let zeroPollKey = null;
  let quickMatchTimedOut = false;
  let quickMatchTimeoutPollSent = false;
  let lastPerspectiveFlipped = null;
  let lobbyGames = [];
  let resumeGameInfo = null;
  let selectedTimeControl = DEFAULT_TIME_CONTROL;
  let serverOffsetMs = 0;
  let clockSnapshot = {
    baseWhiteMs: null,
    baseBlackMs: null,
    snapshotAtServerMs: null,
    clockRunningFor: null,
    firstMoveDeadlineMs: null
  };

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

  function loadTimeControl() {
    try {
      const saved = localStorage.getItem(TIME_CONTROL_KEY);
      if (saved && ALLOWED_TIME_CONTROLS.includes(saved)) {
        return saved;
      }
    } catch {
      // Ignore storage errors
    }
    return DEFAULT_TIME_CONTROL;
  }

  function saveTimeControl(tc) {
    try {
      if (ALLOWED_TIME_CONTROLS.includes(tc)) {
        localStorage.setItem(TIME_CONTROL_KEY, tc);
      }
    } catch {
      // Ignore storage errors
    }
  }

  function renderTimeControlSelector() {
    if (!timeControlGroupEl) {
      return;
    }
    const buttons = timeControlGroupEl.querySelectorAll("button.tc-option");
    for (const btn of buttons) {
      const isSelected = btn.dataset.tc === selectedTimeControl;
      btn.classList.toggle("is-selected", isSelected);
      btn.setAttribute("aria-checked", isSelected ? "true" : "false");
      btn.disabled = busy;
    }
  }

  function selectTimeControl(tc) {
    if (!ALLOWED_TIME_CONTROLS.includes(tc)) {
      return;
    }
    selectedTimeControl = tc;
    saveTimeControl(tc);
    renderTimeControlSelector();
  }

  function currentServerNowMs() {
    return Date.now() + serverOffsetMs;
  }

  function resetClockSnapshot() {
    clockSnapshot = {
      baseWhiteMs: null,
      baseBlackMs: null,
      snapshotAtServerMs: null,
      clockRunningFor: null,
      firstMoveDeadlineMs: null
    };
    zeroPollKey = null;
  }

  function syncClockSnapshot(state) {
    if (!state) {
      resetClockSnapshot();
      return;
    }

    const parsedServerNow = Date.parse(state.serverNow ?? "");
    if (Number.isFinite(parsedServerNow)) {
      serverOffsetMs = parsedServerNow - Date.now();
    }

    const snapshotServerMs = Number.isFinite(parsedServerNow)
      ? parsedServerNow
      : currentServerNowMs();

    const parsedDeadline = Date.parse(state.firstMoveDeadline ?? "");
    const nextRunningFor = state.clockRunningFor ?? null;
    const nextDeadlineMs = Number.isFinite(parsedDeadline) ? parsedDeadline : null;

    if (
      nextRunningFor !== clockSnapshot.clockRunningFor ||
      nextDeadlineMs !== clockSnapshot.firstMoveDeadlineMs ||
      state.isGameOver
    ) {
      zeroPollKey = null;
    }

    clockSnapshot = {
      baseWhiteMs: typeof state.whiteRemainingMs === "number" ? state.whiteRemainingMs : null,
      baseBlackMs: typeof state.blackRemainingMs === "number" ? state.blackRemainingMs : null,
      snapshotAtServerMs: snapshotServerMs,
      clockRunningFor: state.isGameOver ? null : nextRunningFor,
      firstMoveDeadlineMs: state.isGameOver ? null : nextDeadlineMs
    };
  }

  function formatClockMs(ms) {
    if (typeof ms !== "number" || !Number.isFinite(ms)) {
      return "--:--";
    }
    const clampedSec = Math.max(0, Math.ceil(ms / 1000));
    const minutes = Math.floor(clampedSec / 60);
    const seconds = clampedSec % 60;
    return `${String(minutes).padStart(2, "0")}:${String(seconds).padStart(2, "0")}`;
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
      return "0秒 / 3分00秒";
    }
    const sec = Math.max(0, Math.floor((currentServerNowMs() - createdMs) / 1000));
    const cappedSec = Math.min(sec, QUICK_MATCH_TIMEOUT_SEC);
    if (cappedSec < 60) {
      return `${cappedSec}秒 / 3分00秒`;
    }
    const minutes = Math.floor(cappedSec / 60);
    const remSec = cappedSec % 60;
    return `${minutes}分${remSec}秒 / 3分00秒`;
  }

  function waitingElapsedSeconds(createdAtIso) {
    const createdMs = Date.parse(createdAtIso ?? "");
    if (!Number.isFinite(createdMs)) {
      return 0;
    }
    return Math.max(0, Math.floor((currentServerNowMs() - createdMs) / 1000));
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

  // サーバーは自分の手番のときだけ合法手を返す。
  function legalMovesFrom(x, y) {
    return (gameState?.legalMoves ?? []).filter((m) => m.fromX === x && m.fromY === y);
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

  function closeChangeSource() {
    changeSource?.close();
    changeSource = null;
    changeSourceLive = false;
    changeSourceOpenedAt = null;
    notifiedVersion = 0;
  }

  function stopGameSync() {
    stopGamePolling();
    closeChangeSource();
  }

  function openChangeSourceIfNeeded() {
    if (
      changeSource ||
      typeof EventSource === "undefined" ||
      (changeSourceOpenedAt !== null && Date.now() - changeSourceOpenedAt < CHANGE_SOURCE_REOPEN_MS)
    ) {
      return;
    }

    const source = new EventSource(`/api/games/${encodeURIComponent(gameState.gameId)}/events`);
    changeSource = source;
    changeSourceOpenedAt = Date.now();

    source.onmessage = (event) => {
      if (source !== changeSource) {
        return;
      }
      notifiedVersion = Math.max(notifiedVersion, Number(event.data) || 0);
      if (!changeSourceLive) {
        changeSourceLive = true;
        scheduleGamePolling();
      }
      syncToNotifiedVersion();
    };

    source.onerror = () => {
      if (source !== changeSource) {
        return;
      }
      changeSourceLive = false;
      if (source.readyState === EventSource.CLOSED) {
        changeSource = null;
      }
      scheduleGamePolling();
    };
  }

  function isBehindNotification() {
    return Boolean(gameState) && notifiedVersion > gameState.version;
  }

  // 通知された番号に追いつくまで盤面を取る。取れなければ予備の確認に任せる。
  async function syncToNotifiedVersion() {
    const epoch = stateEpoch;
    while (epoch === stateEpoch && !busy && isBehindNotification()) {
      const before = gameState.version;
      const shouldContinue = await pollGameState(epoch);
      if (!shouldContinue || epoch !== stateEpoch) {
        return;
      }
      if (gameState.version === before) {
        scheduleGamePolling();
        return;
      }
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

  function stopClockTimer() {
    if (clockTimerId !== null) {
      clearInterval(clockTimerId);
      clockTimerId = null;
    }
    if (zeroPollTimerId !== null) {
      clearTimeout(zeroPollTimerId);
      zeroPollTimerId = null;
    }
  }

  function stopAllTimers() {
    stopGameSync();
    stopLobbyPolling();
    stopElapsedTimer();
    stopClockTimer();
  }

  function updateBusyControls() {
    quickMatchBtn.disabled = busy;
    inviteFriendBtn.disabled = busy;
    opponentSelectEl.disabled = busy;
    resumeGameBtn.disabled = busy;
    backToLobbyBtn.disabled = busy;
    cancelWaitingBtn.disabled = busy;
    retryQuickMatchBtn.disabled = busy;
    timeoutPlayAiBtn.disabled = busy;
    copyInviteBtn.disabled = busy;
    renderTimeControlSelector();

    const abortedLobbyBtn = document.getElementById("aborted-lobby-btn");
    if (abortedLobbyBtn) {
      abortedLobbyBtn.disabled = busy;
    }

    const joinButtons = lobbyListEl.querySelectorAll("button.lobby-join-btn");
    for (const btn of joinButtons) {
      btn.disabled = busy;
    }

    const seatColor = mySeatColor();
    resignBtn.disabled = !seatColor || !gameState || gameState.isGameOver || quickMatchTimedOut || busy;
  }

  function setView(view) {
    currentView = view;
    closePromotionDialog();
    endDrag();
    if (view === "lobby") {
      lobbyViewEl.hidden = false;
      gameViewEl.hidden = true;
      headerSubtitleEl.textContent = "ロビーから対戦相手を見つけるか、AIと対戦してください";
      stopGameSync();
      stopElapsedTimer();
      stopClockTimer();
    } else {
      lobbyViewEl.hidden = true;
      gameViewEl.hidden = false;
      headerSubtitleEl.textContent = "駒をクリックして移動先を選ぶか、駒をドラッグして指してください";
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

      const tcEl = document.createElement("span");
      tcEl.className = "tc-badge";
      tcEl.textContent = item.timeControl || DEFAULT_TIME_CONTROL;

      const waitEl = document.createElement("span");
      waitEl.className = "lobby-item-wait";
      waitEl.textContent = formatElapsedAgo(item.waitingSeconds);

      info.appendChild(nameEl);
      info.appendChild(tcEl);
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
      !quickMatchTimedOut &&
      gameState.status === "WaitingForOpponent" &&
      Boolean(gameState.isPublic);

    if (!shouldRun) {
      stopElapsedTimer();
      return;
    }

    const updateWaiting = () => {
      waitingElapsedEl.textContent = `経過: ${formatWaitingElapsed(gameState.createdAt)}`;
      if (!quickMatchTimeoutPollSent && waitingElapsedSeconds(gameState.createdAt) >= QUICK_MATCH_TIMEOUT_SEC) {
        quickMatchTimeoutPollSent = true;
        const scheduledEpoch = stateEpoch;
        pollGameState(scheduledEpoch).then(syncToNotifiedVersion);
      }
    };

    updateWaiting();
    if (elapsedTimerId === null) {
      elapsedTimerId = setInterval(() => {
        if (
          currentView !== "game" ||
          !gameState ||
          quickMatchTimedOut ||
          gameState.status !== "WaitingForOpponent" ||
          !gameState.isPublic
        ) {
          stopElapsedTimer();
          return;
        }
        updateWaiting();
      }, ELAPSED_TIMER_INTERVAL_MS);
    }
  }

  function scheduleZeroPoll(key) {
    if (zeroPollKey === key || zeroPollTimerId !== null || busy || !gameState || gameState.isGameOver) {
      return;
    }
    zeroPollKey = key;
    const scheduledEpoch = stateEpoch;
    zeroPollTimerId = setTimeout(async () => {
      zeroPollTimerId = null;
      if (scheduledEpoch !== stateEpoch || currentView !== "game" || !gameState || gameState.isGameOver) {
        return;
      }
      await pollGameState(scheduledEpoch);
      syncToNotifiedVersion();
    }, 250);
  }

  function updateClockDisplay() {
    if (!gameState || !gameState.timeControl) {
      topPlayerBarEl.hidden = true;
      bottomPlayerBarEl.hidden = true;
      firstMoveBannerEl.hidden = true;
      firstMoveBannerEl.textContent = "";
      return;
    }

    const flipped = isBoardFlipped();
    const topColor = flipped ? "White" : "Black";
    const bottomColor = flipped ? "Black" : "White";

    const whiteDisplayName = gameState.whiteName || "ゲスト";
    const blackDisplayName = gameState.blackJoined ? (gameState.blackName || "ゲスト") : "相手待ち";

    topPlayerBarEl.hidden = false;
    bottomPlayerBarEl.hidden = false;

    topPlayerDotEl.className = `color-dot ${topColor.toLowerCase()}`;
    bottomPlayerDotEl.className = `color-dot ${bottomColor.toLowerCase()}`;
    topPlayerNameEl.textContent = topColor === "White" ? whiteDisplayName : blackDisplayName;
    bottomPlayerNameEl.textContent = bottomColor === "White" ? whiteDisplayName : blackDisplayName;

    const nowServerMs = currentServerNowMs();
    const elapsedSinceSnap =
      clockSnapshot.snapshotAtServerMs !== null
        ? Math.max(0, nowServerMs - clockSnapshot.snapshotAtServerMs)
        : 0;

    let whiteMs = clockSnapshot.baseWhiteMs;
    let blackMs = clockSnapshot.baseBlackMs;
    if (gameState.status === "InProgress" && !gameState.isGameOver && clockSnapshot.clockRunningFor) {
      if (clockSnapshot.clockRunningFor === "White" && typeof whiteMs === "number") {
        whiteMs = Math.max(0, whiteMs - elapsedSinceSnap);
      } else if (clockSnapshot.clockRunningFor === "Black" && typeof blackMs === "number") {
        blackMs = Math.max(0, blackMs - elapsedSinceSnap);
      }
    }

    const topMs = topColor === "White" ? whiteMs : blackMs;
    const bottomMs = bottomColor === "White" ? whiteMs : blackMs;
    const topActive =
      gameState.status === "InProgress" && !gameState.isGameOver && clockSnapshot.clockRunningFor === topColor;
    const bottomActive =
      gameState.status === "InProgress" && !gameState.isGameOver && clockSnapshot.clockRunningFor === bottomColor;

    topPlayerClockEl.textContent = formatClockMs(topMs);
    topPlayerClockEl.classList.toggle("is-active", topActive);
    topPlayerClockEl.classList.toggle("is-low-time", typeof topMs === "number" && topMs < LOW_TIME_THRESHOLD_MS);

    bottomPlayerClockEl.textContent = formatClockMs(bottomMs);
    bottomPlayerClockEl.classList.toggle("is-active", bottomActive);
    bottomPlayerClockEl.classList.toggle("is-low-time", typeof bottomMs === "number" && bottomMs < LOW_TIME_THRESHOLD_MS);

    if (
      gameState.status === "InProgress" &&
      !gameState.isGameOver &&
      !quickMatchTimedOut &&
      clockSnapshot.firstMoveDeadlineMs !== null
    ) {
      const remMs = Math.max(0, clockSnapshot.firstMoveDeadlineMs - nowServerMs);
      const remSec = Math.ceil(remMs / 1000);
      const seatColor = mySeatColor();
      if (seatColor && gameState.currentTurn === seatColor) {
        firstMoveBannerEl.textContent = `初手を指してください（残り ${remSec}秒）`;
      } else if (seatColor) {
        firstMoveBannerEl.textContent = `相手の初手待ち（残り ${remSec}秒）`;
      } else {
        firstMoveBannerEl.textContent = `初手待ち（残り ${remSec}秒）`;
      }
      firstMoveBannerEl.classList.toggle("is-urgent", remSec <= 10);
      firstMoveBannerEl.hidden = false;

      if (remMs <= 0) {
        scheduleZeroPoll(`fm:${gameState.gameId}:${gameState.moveCount}:${clockSnapshot.firstMoveDeadlineMs}`);
      }
    } else {
      firstMoveBannerEl.hidden = true;
      firstMoveBannerEl.textContent = "";
      firstMoveBannerEl.classList.remove("is-urgent");
    }

    if (
      gameState.status === "InProgress" &&
      !gameState.isGameOver &&
      !quickMatchTimedOut &&
      clockSnapshot.clockRunningFor
    ) {
      const activeMs = clockSnapshot.clockRunningFor === "White" ? whiteMs : blackMs;
      if (typeof activeMs === "number" && activeMs <= 0) {
        scheduleZeroPoll(`clk:${gameState.gameId}:${gameState.moveCount}:${clockSnapshot.clockRunningFor}`);
      }
    }
  }

  function syncClockTimer() {
    const shouldRun =
      currentView === "game" &&
      gameState !== null &&
      !gameState.isGameOver &&
      !quickMatchTimedOut &&
      Boolean(clockSnapshot.clockRunningFor || clockSnapshot.firstMoveDeadlineMs !== null);

    updateClockDisplay();

    if (!shouldRun) {
      stopClockTimer();
      return;
    }

    if (clockTimerId === null) {
      clockTimerId = setInterval(() => {
        if (
          currentView !== "game" ||
          !gameState ||
          gameState.isGameOver ||
          quickMatchTimedOut ||
          (!clockSnapshot.clockRunningFor && clockSnapshot.firstMoveDeadlineMs === null)
        ) {
          stopClockTimer();
          return;
        }
        updateClockDisplay();
      }, CLOCK_TICK_INTERVAL_MS);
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
      timeControlBadgeEl.hidden = true;
      timeControlBadgeEl.textContent = "";
      opponentNameEl.textContent = "-";
      waitingPanelEl.hidden = true;
      waitingPanelEl.classList.remove("is-timeout");
      waitingElapsedEl.hidden = true;
      inviteBoxEl.hidden = true;
      retryQuickMatchBtn.hidden = true;
      timeoutPlayAiBtn.hidden = true;
      firstMoveBannerEl.hidden = true;
      winnerBannerEl.hidden = true;
      winnerBannerEl.className = "banner banner-winner";
      topPlayerBarEl.hidden = true;
      bottomPlayerBarEl.hidden = true;
      selectionInfoEl.textContent = "選択中: なし";
      boardEl.innerHTML = "";
      stopElapsedTimer();
      stopClockTimer();
      return;
    }

    gameIdEl.textContent = gameState.gameId;
    opponentBadgeEl.textContent = opponentLabel(gameState.opponent);
    if (gameState.timeControl) {
      timeControlBadgeEl.textContent = gameState.timeControl;
      timeControlBadgeEl.hidden = false;
    } else {
      timeControlBadgeEl.textContent = "";
      timeControlBadgeEl.hidden = true;
    }
    opponentNameEl.textContent = formatOpponentName(gameState);

    const seatColor = mySeatColor();
    seatEl.className = "seat-value";
    if (seatColor) {
      seatEl.textContent = colorLabel(seatColor);
      seatEl.classList.add(seatColor.toLowerCase());
    } else {
      seatEl.textContent = "観戦";
    }

    if (quickMatchTimedOut) {
      turnEl.textContent = "タイムアウト";
      turnEl.className = "turn-value";
    } else if (gameState.isGameOver) {
      turnEl.textContent = gameState.endReason === "Aborted" ? "中止" : "終了";
      turnEl.className = "turn-value";
    } else if (gameState.status === "WaitingForOpponent") {
      turnEl.textContent = "相手待ち";
      turnEl.className = "turn-value";
    } else {
      turnEl.textContent = `${colorLabel(gameState.currentTurn)}${gameState.inCheck ? " 王手" : ""}`;
      turnEl.className = `turn-value ${gameState.currentTurn.toLowerCase()}`;
    }

    if (quickMatchTimedOut) {
      waitingPanelEl.hidden = false;
      waitingPanelEl.classList.add("is-timeout");
      waitingTitleEl.textContent = "相手が見つかりませんでした";
      waitingElapsedEl.hidden = false;
      waitingElapsedEl.textContent = "経過: 3分00秒 / 3分00秒";
      inviteBoxEl.hidden = true;
      inviteInputEl.value = "";
      copyFeedbackEl.textContent = "";
      cancelWaitingBtn.hidden = true;
      retryQuickMatchBtn.hidden = false;
      timeoutPlayAiBtn.hidden = false;
    } else if (gameState.status === "WaitingForOpponent") {
      waitingPanelEl.hidden = false;
      waitingPanelEl.classList.remove("is-timeout");
      retryQuickMatchBtn.hidden = true;
      timeoutPlayAiBtn.hidden = true;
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
      waitingPanelEl.classList.remove("is-timeout");
      waitingElapsedEl.hidden = true;
      waitingElapsedEl.textContent = "";
      inviteBoxEl.hidden = true;
      copyFeedbackEl.textContent = "";
      retryQuickMatchBtn.hidden = true;
      timeoutPlayAiBtn.hidden = true;
    }

    syncElapsedTimer();
    syncClockTimer();

    winnerBannerEl.innerHTML = "";
    winnerBannerEl.className = "banner banner-winner";
    if (gameState.isGameOver && !quickMatchTimedOut) {
      const textSpan = document.createElement("span");
      if (gameState.endReason === "Aborted") {
        winnerBannerEl.classList.add("banner-aborted");
        if (seatColor && gameState.currentTurn === seatColor) {
          textSpan.textContent = "初手の時間切れで対局を中止しました";
        } else if (seatColor) {
          textSpan.textContent = "相手が初手を指さなかったため対局を中止しました";
        } else {
          textSpan.textContent = "初手の時間切れにより対局を中止しました";
        }
        winnerBannerEl.appendChild(textSpan);

        const lobbyBtn = document.createElement("button");
        lobbyBtn.id = "aborted-lobby-btn";
        lobbyBtn.type = "button";
        lobbyBtn.className = "btn btn-secondary";
        lobbyBtn.textContent = "ロビーに戻る";
        lobbyBtn.addEventListener("click", () => onBackToLobbyClick());
        winnerBannerEl.appendChild(lobbyBtn);
      } else if (gameState.endReason === "TimeoutVsInsufficientMaterial") {
        textSpan.textContent = "引き分け（時間切れ・相手の駒不足）";
        winnerBannerEl.appendChild(textSpan);
      } else if (gameState.endReason === "Timeout" && gameState.winner) {
        textSpan.textContent = `勝者: ${colorLabel(gameState.winner)}（時間切れ）`;
        winnerBannerEl.appendChild(textSpan);
      } else if (gameState.endReason === "Resign" && gameState.winner) {
        textSpan.textContent = `勝者: ${colorLabel(gameState.winner)}（${colorLabel(gameState.resignedBy)} が投了）`;
        winnerBannerEl.appendChild(textSpan);
      } else if (gameState.endReason === "Checkmate" && gameState.winner) {
        textSpan.textContent = `勝者: ${colorLabel(gameState.winner)}（チェックメイト）`;
        winnerBannerEl.appendChild(textSpan);
      } else if (gameState.endReason === "Stalemate") {
        textSpan.textContent = "引き分け（ステイルメイト）";
        winnerBannerEl.appendChild(textSpan);
      } else if (gameState.isDraw) {
        textSpan.textContent = "引き分け (Draw)";
        winnerBannerEl.appendChild(textSpan);
      } else if (gameState.winner) {
        textSpan.textContent = `勝者: ${colorLabel(gameState.winner)}`;
        winnerBannerEl.appendChild(textSpan);
      }
      winnerBannerEl.hidden = false;
    } else {
      winnerBannerEl.hidden = true;
    }

    selectionInfoEl.textContent = selectedSquare
      ? `選択中: ${squareNotation(selectedSquare.x, selectedSquare.y)}`
      : "選択中: なし";

    syncPromotionDialog();
    if (drag && !canMoveFrom(drag.fromX, drag.fromY)) {
      endDrag();
    }

    const targets = new Set(
      selectedSquare
        ? legalMovesFrom(selectedSquare.x, selectedSquare.y).map((m) => squareNotation(m.toX, m.toY))
        : []
    );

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
          if (gameState.inCheck && piece.kind === "King" && piece.color === gameState.currentTurn) {
            sqBtn.classList.add("in-check");
          }
        }

        if (canMoveFrom(x, y)) {
          sqBtn.classList.add("movable");
        }
        if (drag?.ghost && drag.fromX === x && drag.fromY === y) {
          sqBtn.classList.add("drag-source");
        }

        if (targets.has(squareNotation(x, y))) {
          sqBtn.classList.add(piece ? "legal-capture" : "legal-target");
          sqBtn.setAttribute("aria-label", `${sqBtn.getAttribute("aria-label")} 移動できます`);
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

  function scheduleGamePolling() {
    stopGamePolling();
    if (
      currentView !== "game" ||
      !gameState ||
      gameState.isGameOver ||
      quickMatchTimedOut ||
      gameState.opponent !== "human"
    ) {
      closeChangeSource();
      return;
    }

    openChangeSourceIfNeeded();
    const interval = changeSourceLive && !isBehindNotification()
      ? GAME_POLL_LIVE_INTERVAL_MS
      : GAME_POLL_FALLBACK_INTERVAL_MS;
    const scheduledEpoch = stateEpoch;
    gamePollTimerId = setTimeout(async () => {
      const shouldContinue = await pollGameState(scheduledEpoch);
      if (shouldContinue && scheduledEpoch === stateEpoch && currentView === "game") {
        scheduleGamePolling();
        syncToNotifiedVersion();
      }
    }, interval);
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
    if (fetchingEpoch === expectedEpoch) {
      return true;
    }
    fetchingEpoch = expectedEpoch;
    try {
      return await fetchGameIfChanged(expectedEpoch);
    } finally {
      if (fetchingEpoch === expectedEpoch) {
        fetchingEpoch = null;
      }
    }
  }

  async function fetchGameIfChanged(expectedEpoch) {
    if (
      expectedEpoch !== stateEpoch ||
      currentView !== "game" ||
      !gameState ||
      gameState.isGameOver ||
      quickMatchTimedOut
    ) {
      return false;
    }
    if (busy) {
      return true;
    }

    const gameId = gameState.gameId;
    const startedMutation = mutationVersion;
    const headers = { "If-None-Match": `W/"${gameState.version}"` };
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

      if (res.status === 304) {
        return !gameState.isGameOver;
      }

      if (res.status === 404) {
        if (gameState.status === "WaitingForOpponent" && gameState.isPublic) {
          stopAllTimers();
          clearSeatStorage(gameId);
          if (resumeGameInfo?.gameId === gameId) {
            resumeGameInfo = null;
          }
          updateUrlGameParam(null);
          seatToken = null;
          inviteCode = null;
          quickMatchTimedOut = true;
          showError("");
          render();
          return false;
        }

        stopGameSync();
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

      if (nextState.version < gameState.version) {
        return true;
      }

      if (nextState.blackJoined) {
        inviteCode = null;
        if (seatToken) {
          saveSeatToStorage(nextState.gameId, seatToken, nextState.yourColor, null);
        }
      }

      syncClockSnapshot(nextState);
      updateClockDisplay();

      if (nextState.version === gameState.version) {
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
        stopGameSync();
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
    quickMatchTimedOut = false;
    quickMatchTimeoutPollSent = false;
    resetClockSnapshot();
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
    quickMatchTimedOut = false;
    quickMatchTimeoutPollSent = false;
    syncClockSnapshot(data);
    if (seatToken) {
      saveSeatToStorage(data.gameId, seatToken, data.yourColor, inviteCode);
    }
    updateUrlGameParam(data.gameId);
    setView("game");
  }

  async function onSquareClick(x, y) {
    if (!gameState || busy || gameState.isGameOver || quickMatchTimedOut || currentView !== "game") {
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

    await tryMove(selectedSquare.x, selectedSquare.y, x, y);
  }

  function canMoveFrom(x, y) {
    return (
      Boolean(gameState) &&
      !busy &&
      !gameState.isGameOver &&
      !quickMatchTimedOut &&
      currentView === "game" &&
      legalMovesFrom(x, y).length > 0
    );
  }

  function squareAtPoint(clientX, clientY) {
    const el = document.elementFromPoint(clientX, clientY)?.closest(".square");
    return el && boardEl.contains(el) ? { x: Number(el.dataset.x), y: Number(el.dataset.y) } : null;
  }

  function onBoardPointerDown(event) {
    if (drag || !event.isPrimary || event.button !== 0) {
      return;
    }
    const from = squareAtPoint(event.clientX, event.clientY);
    if (from && canMoveFrom(from.x, from.y)) {
      drag = {
        pointerId: event.pointerId,
        fromX: from.x,
        fromY: from.y,
        startX: event.clientX,
        startY: event.clientY,
        ghost: null
      };
    }
  }

  function onPointerMove(event) {
    if (!drag || event.pointerId !== drag.pointerId) {
      return;
    }
    if (!drag.ghost) {
      if (Math.hypot(event.clientX - drag.startX, event.clientY - drag.startY) < DRAG_THRESHOLD_PX) {
        return;
      }
      startDrag();
    }
    drag.ghost.style.left = `${event.clientX}px`;
    drag.ghost.style.top = `${event.clientY}px`;
  }

  function startDrag() {
    // 描き直しで元のマスが消えても動きを受け取り続けるため、盤全体で捕まえる。
    boardEl.setPointerCapture(drag.pointerId);
    const source = boardEl.querySelector(`.square[data-x="${drag.fromX}"][data-y="${drag.fromY}"]`);
    const ghost = source.querySelector("span").cloneNode(true);
    ghost.classList.add("drag-ghost");
    ghost.style.fontSize = getComputedStyle(source).fontSize;
    document.body.appendChild(ghost);
    drag.ghost = ghost;
    selectedSquare = { x: drag.fromX, y: drag.fromY };
    showError("");
    render();
  }

  function endDrag() {
    drag?.ghost?.remove();
    drag = null;
  }

  function onPointerUp(event) {
    if (!drag || event.pointerId !== drag.pointerId) {
      return;
    }
    const { fromX, fromY, ghost } = drag;
    endDrag();
    if (!ghost) {
      return;
    }

    // ドラッグの終わりに続く click を、マスのクリックとして扱わない。
    suppressClick = true;
    setTimeout(() => {
      suppressClick = false;
    }, 0);

    const to = squareAtPoint(event.clientX, event.clientY);
    if (!to) {
      selectedSquare = null;
    }
    render();
    if (to && (to.x !== fromX || to.y !== fromY)) {
      tryMove(fromX, fromY, to.x, to.y);
    }
  }

  function onPointerCancel(event) {
    if (drag && event.pointerId === drag.pointerId) {
      endDrag();
      render();
    }
  }

  async function tryMove(fromX, fromY, toX, toY) {
    const candidates = legalMovesFrom(fromX, fromY).filter((m) => m.toX === toX && m.toY === toY);
    if (candidates.length === 0) {
      showError(
        gameState.inCheck
          ? "王手がかかっています。王手を防ぐ手を指してください。"
          : "その駒はそこへ動かせません。"
      );
      return;
    }

    showError("");
    if (candidates.some((m) => m.promotion)) {
      openPromotionDialog({ fromX, fromY, toX, toY });
      return;
    }
    await sendMove(fromX, fromY, toX, toY, null);
  }

  function openPromotionDialog(move) {
    const color = mySeatColor();
    pendingPromotion = { ...move, gameId: gameState.gameId, moveCount: gameState.moveCount };
    promotionOptionsEl.innerHTML = "";
    for (const { kind, label } of PROMOTION_CHOICES) {
      const btn = document.createElement("button");
      btn.type = "button";
      btn.className = "promotion-option";
      btn.dataset.kind = kind;
      btn.setAttribute("aria-label", label);
      const symbol = document.createElement("span");
      symbol.className = color === "White" ? "piece-white" : "piece-black";
      symbol.textContent = PIECE_SYMBOLS[color][kind];
      const caption = document.createElement("span");
      caption.className = "promotion-caption";
      caption.textContent = label;
      btn.append(symbol, caption);
      btn.addEventListener("click", () => {
        const chosen = pendingPromotion;
        closePromotionDialog();
        if (chosen && !busy) {
          sendMove(chosen.fromX, chosen.fromY, chosen.toX, chosen.toY, kind);
        }
      });
      promotionOptionsEl.appendChild(btn);
    }
    promotionDialogEl.showModal();
  }

  function closePromotionDialog() {
    pendingPromotion = null;
    if (promotionDialogEl.open) {
      promotionDialogEl.close();
    }
  }

  // 選んでいる間に時間切れなどで局面が変わったら閉じる。
  function syncPromotionDialog() {
    if (
      pendingPromotion &&
      (!gameState ||
        gameState.isGameOver ||
        gameState.gameId !== pendingPromotion.gameId ||
        gameState.moveCount !== pendingPromotion.moveCount)
    ) {
      closePromotionDialog();
    }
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
        body: JSON.stringify({ playerName, timeControl: selectedTimeControl })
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
      const payload = opponent === "human"
        ? { opponent, playerName, timeControl: selectedTimeControl }
        : { opponent, playerName };
      const res = await fetch("/api/games", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(payload)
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
      quickMatchTimedOut = false;
      quickMatchTimeoutPollSent = false;
      syncClockSnapshot(data);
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

    if (quickMatchTimedOut) {
      await enterLobby("");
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

  async function sendMove(fromX, fromY, toX, toY, promotion) {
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
        body: JSON.stringify({ fromX, fromY, toX, toY, promotion })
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
        if (data?.state) {
          gameState = data.state;
          syncClockSnapshot(gameState);
          showError(gameState.isGameOver ? "" : (data.error ?? "その移動はできません。"));
        } else {
          showError(data.error ?? "その移動はできません。");
        }
        return;
      }
      selectedSquare = null;
      showError("");
      gameState = data;
      syncClockSnapshot(data);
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
          stopGameSync();
        } else {
          syncToNotifiedVersion();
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
      syncClockSnapshot(data);
    } catch {
      if (opEpoch === stateEpoch) {
        showError("サーバーとの通信に失敗しました。");
      }
    } finally {
      if (opEpoch === stateEpoch) {
        busy = false;
        render();
        if (gameState?.isGameOver) {
          stopGameSync();
        } else {
          syncToNotifiedVersion();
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
    selectedTimeControl = loadTimeControl();
    renderTimeControlSelector();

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
  if (timeControlGroupEl) {
    timeControlGroupEl.addEventListener("click", (event) => {
      const btn = event.target.closest("button.tc-option");
      if (!btn || busy) {
        return;
      }
      selectTimeControl(btn.dataset.tc);
    });
  }
  quickMatchBtn.addEventListener("click", quickMatch);
  inviteFriendBtn.addEventListener("click", () => createGameWithOpponent("human"));
  retryQuickMatchBtn.addEventListener("click", quickMatch);
  timeoutPlayAiBtn.addEventListener("click", () => createGameWithOpponent("random"));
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
  boardEl.addEventListener("pointerdown", onBoardPointerDown);
  window.addEventListener("pointermove", onPointerMove);
  window.addEventListener("pointerup", onPointerUp);
  window.addEventListener("pointercancel", onPointerCancel);
  boardEl.addEventListener(
    "click",
    (event) => {
      if (suppressClick) {
        event.stopPropagation();
      }
    },
    true
  );
  promotionCancelBtn.addEventListener("click", closePromotionDialog);
  promotionDialogEl.addEventListener("close", () => {
    pendingPromotion = null;
  });

  initializeApp();
})();
