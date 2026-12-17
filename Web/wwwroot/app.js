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
  const POLL_INTERVAL_MS = 2000;
  const LAST_GAME_KEY = "chessgame:lastGameId";

  const boardEl = document.getElementById("chess-board");
  const rankLabelsEl = document.getElementById("rank-labels");
  const fileLabelsEl = document.getElementById("file-labels");
  const turnEl = document.getElementById("turn-indicator");
  const seatEl = document.getElementById("seat-indicator");
  const opponentBadgeEl = document.getElementById("opponent-badge");
  const opponentSelectEl = document.getElementById("opponent-select");
  const waitingPanelEl = document.getElementById("waiting-panel");
  const inviteBoxEl = document.getElementById("invite-box");
  const inviteInputEl = document.getElementById("invite-link-input");
  const copyInviteBtn = document.getElementById("copy-invite-btn");
  const copyFeedbackEl = document.getElementById("copy-feedback");
  const winnerBannerEl = document.getElementById("winner-banner");
  const errorBannerEl = document.getElementById("error-banner");
  const gameIdEl = document.getElementById("game-id");
  const selectionInfoEl = document.getElementById("selection-info");
  const resignBtn = document.getElementById("resign-btn");
  const newGameBtn = document.getElementById("new-game-btn");

  let gameState = null;
  let seatToken = null;
  let inviteCode = null;
  let selectedSquare = null;
  let busy = false;
  let stateEpoch = 0;
  let mutationVersion = 0;
  let pollTimerId = null;
  let lastPerspectiveFlipped = null;

  function seatStorageKey(gameId) {
    return `chessgame:seat:${gameId}`;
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

  function render() {
    const flipped = isBoardFlipped();
    renderAxisLabels(flipped);

    if (!gameState) {
      gameIdEl.textContent = "-";
      turnEl.textContent = "-";
      turnEl.className = "turn-value";
      seatEl.textContent = "-";
      seatEl.className = "seat-value";
      opponentBadgeEl.textContent = "-";
      waitingPanelEl.hidden = true;
      winnerBannerEl.hidden = true;
      resignBtn.disabled = true;
      selectionInfoEl.textContent = "選択中: なし";
      boardEl.innerHTML = "";
      return;
    }

    gameIdEl.textContent = gameState.gameId;
    opponentBadgeEl.textContent = opponentLabel(gameState.opponent);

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

    const canResign = Boolean(seatColor && !gameState.isGameOver && !busy);
    resignBtn.disabled = !canResign;

    if (gameState.status === "WaitingForOpponent") {
      waitingPanelEl.hidden = false;
      if (inviteCode && !gameState.blackJoined) {
        inviteBoxEl.hidden = false;
        inviteInputEl.value = buildInviteUrl(gameState.gameId, inviteCode);
      } else {
        inviteBoxEl.hidden = true;
        inviteInputEl.value = "";
      }
    } else {
      waitingPanelEl.hidden = true;
      inviteBoxEl.hidden = true;
      copyFeedbackEl.textContent = "";
    }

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
      state.yourColor ?? ""
    ].join("|");
  }

  function stopPolling() {
    if (pollTimerId !== null) {
      clearTimeout(pollTimerId);
      pollTimerId = null;
    }
  }

  function schedulePolling() {
    stopPolling();
    if (!gameState || gameState.isGameOver || gameState.opponent !== "human") {
      return;
    }

    const scheduledEpoch = stateEpoch;
    pollTimerId = setTimeout(async () => {
      const shouldContinue = await pollGameState(scheduledEpoch);
      if (shouldContinue && scheduledEpoch === stateEpoch) {
        schedulePolling();
      }
    }, POLL_INTERVAL_MS);
  }

  async function pollGameState(expectedEpoch) {
    if (expectedEpoch !== stateEpoch || !gameState || gameState.isGameOver) {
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
      if (expectedEpoch !== stateEpoch) {
        return false;
      }
      if (startedMutation !== mutationVersion || busy) {
        return true;
      }

      if (res.status === 404) {
        stopPolling();
        clearSeatStorage(gameId);
        showError("対局が期限切れまたは破棄されました。");
        return false;
      }

      if (!res.ok) {
        return true;
      }

      const nextState = await res.json();
      if (expectedEpoch !== stateEpoch) {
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
        stopPolling();
        return false;
      }
      return true;
    } catch {
      // Transient polling errors are ignored silently until next tick
      return expectedEpoch === stateEpoch && Boolean(gameState) && !gameState.isGameOver;
    }
  }

  async function onSquareClick(x, y) {
    if (!gameState || busy || gameState.isGameOver) {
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

  async function createNewGame() {
    stateEpoch++;
    mutationVersion++;
    stopPolling();
    busy = true;
    selectedSquare = null;
    seatToken = null;
    inviteCode = null;
    copyFeedbackEl.textContent = "";
    showError("");
    render();

    const opponent = opponentSelectEl.value || "human";

    try {
      const res = await fetch("/api/games", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ opponent })
      });
      const data = await res.json();
      if (!res.ok) {
        showError(data.error ?? "新規ゲームの作成に失敗しました。");
        return;
      }

      gameState = data;
      seatToken = data.seatToken ?? null;
      inviteCode = data.inviteCode ?? null;
      saveSeatToStorage(data.gameId, seatToken, data.yourColor, inviteCode);
      updateUrlGameParam(data.gameId);
    } catch {
      showError("サーバーとの通信に失敗しました。");
    } finally {
      busy = false;
      render();
      schedulePolling();
    }
  }

  async function joinExistingGame(gameId, code) {
    stateEpoch++;
    mutationVersion++;
    stopPolling();
    busy = true;
    selectedSquare = null;
    inviteCode = null;
    showError("");

    const existingStored = loadSeatFromStorage(gameId);

    try {
      updateUrlGameParam(gameId);

      if (existingStored?.seatToken) {
        const restored = await fetchGameById(gameId, existingStored.seatToken);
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
        body: JSON.stringify({ inviteCode: code })
      });
      const data = await res.json();

      if (res.ok) {
        gameState = data;
        seatToken = data.seatToken ?? null;
        saveSeatToStorage(data.gameId, seatToken, data.yourColor, null);
        return;
      }

      showError(data.error ?? "対局への参加に失敗しました。");
      await fetchGameById(gameId, null, true);
    } catch {
      updateUrlGameParam(gameId);
      showError("サーバーとの通信に失敗しました。");
    } finally {
      busy = false;
      render();
      schedulePolling();
    }
  }

  async function fetchGameById(gameId, token, preserveError = false) {
    const headers = {};
    if (token) {
      headers["X-Seat-Token"] = token;
    }

    try {
      const res = await fetch(`/api/games/${encodeURIComponent(gameId)}`, { headers });
      if (res.status === 404) {
        clearSeatStorage(gameId);
        gameState = null;
        seatToken = null;
        inviteCode = null;
        showError("指定された対局が見つからないか期限切れです。新規ゲームを開始してください。");
        return false;
      }

      const data = await res.json();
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

      if (opponentSelectEl && data.opponent) {
        opponentSelectEl.value = data.opponent;
      }
      if (!preserveError) {
        showError("");
      }
      return true;
    } catch {
      showError("サーバーとの通信に失敗しました。");
      return false;
    }
  }

  async function sendMove(fromX, fromY, toX, toY) {
    mutationVersion++;
    busy = true;
    render();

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
      const data = await res.json();
      if (!res.ok) {
        selectedSquare = null;
        showError(data.error ?? "その移動はできません。");
        return;
      }
      selectedSquare = null;
      showError("");
      gameState = data;
    } catch {
      selectedSquare = null;
      showError("サーバーとの通信に失敗しました。");
    } finally {
      busy = false;
      render();
      if (gameState?.isGameOver) {
        stopPolling();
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

    try {
      const res = await fetch(`/api/games/${encodeURIComponent(gameState.gameId)}/resign`, {
        method: "POST",
        headers: { "X-Seat-Token": seatToken }
      });
      const data = await res.json();
      if (!res.ok) {
        showError(data.error ?? "投了処理に失敗しました。");
        return;
      }
      gameState = data;
    } catch {
      showError("サーバーとの通信に失敗しました。");
    } finally {
      busy = false;
      render();
      if (gameState?.isGameOver) {
        stopPolling();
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
      render();
      const stored = loadSeatFromStorage(urlGameId);
      await fetchGameById(urlGameId, stored?.seatToken ?? null);
      busy = false;
      render();
      schedulePolling();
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
        busy = true;
        render();
        const restored = await fetchGameById(lastGameId, stored.seatToken);
        busy = false;
        if (restored && gameState && !gameState.isGameOver) {
          updateUrlGameParam(gameState.gameId);
          render();
          schedulePolling();
          return;
        }
      }
    }

    await createNewGame();
  }

  resignBtn.addEventListener("click", resignGame);
  newGameBtn.addEventListener("click", createNewGame);
  copyInviteBtn.addEventListener("click", copyInviteLink);

  initializeApp();
})();
