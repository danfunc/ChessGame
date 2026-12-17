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

  const boardEl = document.getElementById("chess-board");
  const rankLabelsEl = document.getElementById("rank-labels");
  const fileLabelsEl = document.getElementById("file-labels");
  const turnEl = document.getElementById("turn-indicator");
  const winnerBannerEl = document.getElementById("winner-banner");
  const errorBannerEl = document.getElementById("error-banner");
  const gameIdEl = document.getElementById("game-id");
  const selectionInfoEl = document.getElementById("selection-info");
  const resignBtn = document.getElementById("resign-btn");
  const newGameBtn = document.getElementById("new-game-btn");

  let gameState = null;
  let selectedSquare = null;
  let busy = false;

  function colorLabel(color) {
    return color === "White" ? "白 (White)" : "黒 (Black)";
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

  function renderAxisLabels() {
    rankLabelsEl.innerHTML = "";
    for (let y = 7; y >= 0; y--) {
      const span = document.createElement("span");
      span.textContent = String(y + 1);
      rankLabelsEl.appendChild(span);
    }

    fileLabelsEl.innerHTML = "";
    for (let x = 0; x < 8; x++) {
      const span = document.createElement("span");
      span.textContent = FILES[x];
      fileLabelsEl.appendChild(span);
    }
  }

  function render() {
    if (!gameState) {
      return;
    }

    gameIdEl.textContent = gameState.gameId;

    turnEl.textContent = gameState.isGameOver
      ? "終了"
      : colorLabel(gameState.currentTurn);
    turnEl.className = "turn-value";
    if (!gameState.isGameOver) {
      turnEl.classList.add(gameState.currentTurn.toLowerCase());
    }

    resignBtn.disabled = gameState.isGameOver || busy;

    if (gameState.winner) {
      const reason = gameState.resignedBy
        ? `（${colorLabel(gameState.resignedBy)} が投了）`
        : "";
      winnerBannerEl.textContent = `勝者: ${colorLabel(gameState.winner)} ${reason}`;
      winnerBannerEl.hidden = false;
    } else {
      winnerBannerEl.hidden = true;
      winnerBannerEl.textContent = "";
    }

    selectionInfoEl.textContent = selectedSquare
      ? `選択中: ${squareNotation(selectedSquare.x, selectedSquare.y)}`
      : "選択中: なし";

    boardEl.innerHTML = "";
    for (let y = 7; y >= 0; y--) {
      for (let x = 0; x < 8; x++) {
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

  async function onSquareClick(x, y) {
    if (!gameState || busy || gameState.isGameOver) {
      return;
    }

    const clickedPiece = gameState.board[y][x];

    if (!selectedSquare) {
      if (!clickedPiece) {
        showError("移動元に駒がありません。");
        return;
      }
      if (clickedPiece.color !== gameState.currentTurn) {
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

    if (clickedPiece && clickedPiece.color === gameState.currentTurn) {
      selectedSquare = { x, y };
      showError("");
      render();
      return;
    }

    await sendMove(selectedSquare.x, selectedSquare.y, x, y);
  }

  async function createNewGame() {
    busy = true;
    selectedSquare = null;
    showError("");
    render();

    try {
      const res = await fetch("/api/games", { method: "POST" });
      const data = await res.json();
      if (!res.ok) {
        showError(data.error ?? "新規ゲームの作成に失敗しました。");
        return;
      }
      gameState = data;
    } catch {
      showError("サーバーとの通信に失敗しました。");
    } finally {
      busy = false;
      render();
    }
  }

  async function sendMove(fromX, fromY, toX, toY) {
    busy = true;
    render();

    try {
      const res = await fetch(`/api/games/${encodeURIComponent(gameState.gameId)}/move`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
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
    }
  }

  async function resignGame() {
    if (!gameState || busy || gameState.isGameOver) {
      return;
    }

    busy = true;
    selectedSquare = null;
    showError("");
    render();

    try {
      const res = await fetch(`/api/games/${encodeURIComponent(gameState.gameId)}/resign`, {
        method: "POST"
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
    }
  }

  resignBtn.addEventListener("click", resignGame);
  newGameBtn.addEventListener("click", createNewGame);

  renderAxisLabels();
  createNewGame();
})();
