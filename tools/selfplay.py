#!/usr/bin/env python3
"""Self-play driver for ChessGame Web API (random and Haiku 5.5 modes)."""

from __future__ import annotations

import argparse
import concurrent.futures
import datetime as dt
import http.client
import json
import random
import re
import subprocess
import sys
import threading
import time
import urllib.parse
from pathlib import Path
from typing import Any

DEFAULT_BASE_URL = "http://192.168.50.153:30808"
DEFAULT_RESULTS_DIR = Path(__file__).resolve().parent / "selfplay-results"

PIECE_CHARS = {
    "King": "K",
    "Queen": "Q",
    "Rook": "R",
    "Bishop": "B",
    "Knight": "N",
    "Pawn": "P",
}

HAIKU_SYSTEM_PROMPT = (
    "You are playing a chess game. "
    "Respond with ONLY one legal move in coordinate notation "
    "(e.g. e2e4, or e7e8q for a promotion) chosen strictly from the provided legal moves list. "
    "Do not include any explanation or extra text."
)

MOVE_PATTERN = re.compile(r"\b([a-h][1-8])[-\s]?([a-h][1-8])([qrbn]?)\b", re.IGNORECASE)


class ApiClient:
    """Thread-local HTTP/1.1 keep-alive client using Python stdlib only."""

    def __init__(self, base_url: str, timeout: float = 30.0) -> None:
        parsed = urllib.parse.urlsplit(base_url)
        if parsed.scheme != "http" or not parsed.hostname:
            raise ValueError(f"Unsupported base URL (expected http://host:port): {base_url}")
        self.host = parsed.hostname
        self.port = parsed.port or 80
        self.base_path = parsed.path.rstrip("/")
        self.timeout = timeout
        self._local = threading.local()

    def _get_conn(self) -> http.client.HTTPConnection:
        conn = getattr(self._local, "conn", None)
        if conn is None:
            conn = http.client.HTTPConnection(self.host, self.port, timeout=self.timeout)
            self._local.conn = conn
        return conn

    def _reset_conn(self) -> None:
        conn = getattr(self._local, "conn", None)
        if conn is not None:
            try:
                conn.close()
            except Exception:
                pass
            self._local.conn = None

    def request_json(
        self,
        method: str,
        path: str,
        body: dict[str, Any] | None = None,
        headers: dict[str, str] | None = None,
        retries: int = 2,
    ) -> Any:
        full_path = f"{self.base_path}{path}"
        req_headers = {"Accept": "application/json"}
        payload: bytes | None = None
        if body is not None:
            payload = json.dumps(body).encode("utf-8")
            req_headers["Content-Type"] = "application/json"
        if headers:
            req_headers.update(headers)

        last_err: Exception | None = None
        for attempt in range(retries + 1):
            conn = self._get_conn()
            try:
                conn.request(method, full_path, body=payload, headers=req_headers)
                resp = conn.getresponse()
                raw = resp.read()
                if resp.status >= 400:
                    text = raw.decode("utf-8", errors="replace")
                    raise RuntimeError(f"{method} {full_path} -> HTTP {resp.status}: {text}")
                if not raw:
                    return None
                return json.loads(raw.decode("utf-8"))
            except (http.client.HTTPException, OSError) as err:
                last_err = err
                self._reset_conn()
                if attempt < retries:
                    time.sleep(0.1 * (attempt + 1))
                    continue
                raise RuntimeError(f"{method} {full_path} failed: {err}") from err

        raise RuntimeError(f"{method} {full_path} failed: {last_err}")


PROMOTION_SUFFIX = {"Queen": "q", "Rook": "r", "Bishop": "b", "Knight": "n"}


def to_move_key(move: dict[str, Any]) -> str:
    return (
        f"{chr(ord('a') + move['fromX'])}{move['fromY'] + 1}"
        f"{chr(ord('a') + move['toX'])}{move['toY'] + 1}"
        f"{PROMOTION_SUFFIX.get(move.get('promotion'), '')}"
    )


def render_board(board: list[list[dict[str, str] | None]]) -> str:
    lines = ["  a b c d e f g h"]
    for y in range(7, -1, -1):
        row = board[y]
        cells: list[str] = []
        for x in range(8):
            piece = row[x]
            if piece is None:
                cells.append(".")
            else:
                ch = PIECE_CHARS.get(piece["kind"], "?")
                if piece["color"] == "Black":
                    ch = ch.lower()
                cells.append(ch)
        lines.append(f"{y + 1} {' '.join(cells)}")
    return "\n".join(lines)


def build_haiku_prompt(state: dict[str, Any], sorted_legal_keys: list[str]) -> str:
    board_text = render_board(state["board"])
    turn = state["currentTurn"]
    move_count = state["moveCount"]
    last_move = state.get("lastMove")
    last_move_str = to_move_key(last_move) if last_move else "none"
    legal_str = " ".join(sorted_legal_keys)
    return (
        f"Turn: {turn} (ply {move_count}, last move: {last_move_str})\n"
        f"Board (White=UPPERCASE, Black=lowercase, .=empty):\n"
        f"{board_text}\n\n"
        f"Legal moves ({len(sorted_legal_keys)}): {legal_str}\n\n"
        f"Pick one move from the Legal moves list above and reply with ONLY that move (e.g. {sorted_legal_keys[0]})."
    )


def parse_move(text: str, legal_keys: set[str]) -> str | None:
    cleaned = text.strip().strip("`\"'.,!?:;").lower()
    if cleaned in legal_keys:
        return cleaned

    matches = MOVE_PATTERN.findall(text)
    found = [f"{a}{b}{p}".lower() for a, b, p in matches]
    unique = set(found)
    if len(unique) == 1:
        only = next(iter(unique))
        if only in legal_keys:
            return only
        if f"{only}q" in legal_keys:
            return f"{only}q"
    return None


def call_claude_haiku(prompt: str, timeout_sec: float) -> tuple[bool, str]:
    cmd = [
        "claude",
        "-p",
        "--model",
        "claude-haiku-5-5",
        "--tools",
        "",
        "--no-session-persistence",
        "--setting-sources",
        "",
        "--disable-slash-commands",
        "--system-prompt",
        HAIKU_SYSTEM_PROMPT,
    ]
    try:
        proc = subprocess.run(
            cmd,
            input=prompt,
            capture_output=True,
            text=True,
            timeout=timeout_sec,
            check=False,
        )
    except (subprocess.TimeoutExpired, OSError) as err:
        return False, str(err)

    if proc.returncode != 0:
        return False, proc.stderr.strip() or f"exit {proc.returncode}"
    return True, proc.stdout.strip()


def choose_haiku_move(
    state: dict[str, Any],
    legal_moves: list[dict[str, int]],
    timeout_sec: float,
    rng: random.Random,
) -> tuple[dict[str, int], int, int, int]:
    legal_map = {to_move_key(m): m for m in legal_moves}
    legal_keys = set(legal_map.keys())
    sorted_keys = sorted(legal_keys)
    base_prompt = build_haiku_prompt(state, sorted_keys)

    calls = 0
    invalid = 0

    for attempt in range(2):
        calls += 1
        prompt = base_prompt
        if attempt == 1:
            prompt = (
                f"{base_prompt}\n\n"
                "Your previous response was invalid or not in the Legal moves list. "
                f"Reply with ONLY one exact move from the list (e.g. {sorted_keys[0]})."
            )
        ok, output = call_claude_haiku(prompt, timeout_sec)
        if ok:
            move_key = parse_move(output, legal_keys)
            if move_key is not None:
                return legal_map[move_key], calls, invalid, 0
        invalid += 1

    return rng.choice(legal_moves), calls, invalid, 1


def play_random_game(client: ApiClient, max_plies: int, rng: random.Random) -> dict[str, Any]:
    started = time.monotonic()
    created = client.request_json("POST", "/api/games", body={"opponent": "random"})
    game_id = created["gameId"]
    white_token = created["seatToken"]
    state = created

    while not state["isGameOver"]:
        if state["moveCount"] >= max_plies:
            state = client.request_json(
                "POST",
                f"/api/games/{game_id}/resign",
                headers={"X-Seat-Token": white_token},
            )
            break

        legal_moves = client.request_json("GET", f"/api/games/{game_id}/legal-moves")
        if not legal_moves:
            state = client.request_json("GET", f"/api/games/{game_id}")
            break

        chosen = rng.choice(legal_moves)
        state = client.request_json(
            "POST",
            f"/api/games/{game_id}/move",
            body=chosen,
            headers={"X-Seat-Token": white_token},
        )

    elapsed = round(time.monotonic() - started, 3)
    return {
        "mode": "random",
        "gameId": game_id,
        "winner": state.get("winner"),
        "isDraw": state.get("isDraw"),
        "drawReason": state.get("drawReason"),
        "resignedBy": state.get("resignedBy"),
        "moveCount": state.get("moveCount"),
        "haikuCalls": 0,
        "haikuInvalidResponses": 0,
        "haikuFallbacks": 0,
        "durationSeconds": elapsed,
        "timestamp": dt.datetime.now(dt.timezone.utc).isoformat(),
    }


def play_haiku_game(
    client: ApiClient,
    max_plies: int,
    claude_timeout: float,
    rng: random.Random,
) -> dict[str, Any]:
    started = time.monotonic()
    created = client.request_json("POST", "/api/games", body={"opponent": "human"})
    game_id = created["gameId"]
    white_token = created["seatToken"]
    invite_code = created["inviteCode"]

    joined = client.request_json(
        "POST",
        f"/api/games/{game_id}/join",
        body={"inviteCode": invite_code},
    )
    black_token = joined["seatToken"]
    state = joined

    haiku_calls = 0
    haiku_invalid = 0
    haiku_fallbacks = 0

    while not state["isGameOver"]:
        turn_token = white_token if state["currentTurn"] == "White" else black_token

        if state["moveCount"] >= max_plies:
            state = client.request_json(
                "POST",
                f"/api/games/{game_id}/resign",
                headers={"X-Seat-Token": turn_token},
            )
            break

        legal_moves = client.request_json("GET", f"/api/games/{game_id}/legal-moves")
        if not legal_moves:
            state = client.request_json("GET", f"/api/games/{game_id}")
            break

        chosen, calls, invalid, fallbacks = choose_haiku_move(state, legal_moves, claude_timeout, rng)
        haiku_calls += calls
        haiku_invalid += invalid
        haiku_fallbacks += fallbacks

        state = client.request_json(
            "POST",
            f"/api/games/{game_id}/move",
            body=chosen,
            headers={"X-Seat-Token": turn_token},
        )

    elapsed = round(time.monotonic() - started, 3)
    return {
        "mode": "haiku",
        "gameId": game_id,
        "winner": state.get("winner"),
        "isDraw": state.get("isDraw"),
        "drawReason": state.get("drawReason"),
        "resignedBy": state.get("resignedBy"),
        "moveCount": state.get("moveCount"),
        "haikuCalls": haiku_calls,
        "haikuInvalidResponses": haiku_invalid,
        "haikuFallbacks": haiku_fallbacks,
        "durationSeconds": elapsed,
        "timestamp": dt.datetime.now(dt.timezone.utc).isoformat(),
    }


def parse_args(argv: list[str] | None = None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Run ChessGame self-play against the Web API.")
    parser.add_argument("--mode", required=True, choices=["random", "haiku"], help="Self-play mode.")
    parser.add_argument("--games", required=True, type=int, help="Number of games to play.")
    parser.add_argument(
        "--concurrency",
        type=int,
        default=None,
        help="Number of concurrent games (defaults: 8 for random, 4 for haiku).",
    )
    parser.add_argument("--base-url", default=DEFAULT_BASE_URL, help=f"Base URL (default: {DEFAULT_BASE_URL}).")
    parser.add_argument(
        "--max-plies",
        type=int,
        default=None,
        help="Ply cap before resignation (defaults: 300 for random, 200 for haiku).",
    )
    parser.add_argument(
        "--claude-timeout",
        type=float,
        default=60.0,
        help="Timeout in seconds for each claude CLI invocation (default: 60).",
    )
    parser.add_argument(
        "--results-dir",
        type=Path,
        default=DEFAULT_RESULTS_DIR,
        help=f"Directory for JSONL results (default: {DEFAULT_RESULTS_DIR}).",
    )
    return parser.parse_args(argv)


def main(argv: list[str] | None = None) -> int:
    args = parse_args(argv)
    if args.games <= 0:
        print("--games must be > 0", file=sys.stderr)
        return 2

    concurrency = args.concurrency if args.concurrency is not None else (8 if args.mode == "random" else 4)
    if concurrency <= 0:
        print("--concurrency must be > 0", file=sys.stderr)
        return 2

    max_plies = args.max_plies if args.max_plies is not None else (300 if args.mode == "random" else 200)

    args.results_dir.mkdir(parents=True, exist_ok=True)
    out_path = args.results_dir / f"{args.mode}.jsonl"

    client = ApiClient(args.base_url)
    write_lock = threading.Lock()
    stats_lock = threading.Lock()

    summary: dict[str, int] = {
        "completed": 0,
        "failed": 0,
        "White": 0,
        "Black": 0,
        "Draw": 0,
        "resigned": 0,
        "totalPlies": 0,
        "haikuCalls": 0,
        "haikuInvalid": 0,
        "haikuFallbacks": 0,
    }

    run_start = time.monotonic()

    def run_one(idx: int) -> None:
        rng = random.Random()
        if args.mode == "random":
            record = play_random_game(client, max_plies, rng)
        else:
            record = play_haiku_game(client, max_plies, args.claude_timeout, rng)

        line = json.dumps(record, ensure_ascii=False)
        with write_lock:
            with out_path.open("a", encoding="utf-8") as fh:
                fh.write(line + "\n")
                fh.flush()

        with stats_lock:
            summary["completed"] += 1
            winner = record["winner"]
            if winner == "White":
                summary["White"] += 1
            elif winner == "Black":
                summary["Black"] += 1
            else:
                summary["Draw"] += 1
            if record["resignedBy"] is not None:
                summary["resigned"] += 1
            summary["totalPlies"] += int(record["moveCount"] or 0)
            summary["haikuCalls"] += int(record["haikuCalls"] or 0)
            summary["haikuInvalid"] += int(record["haikuInvalidResponses"] or 0)
            summary["haikuFallbacks"] += int(record["haikuFallbacks"] or 0)

            done = summary["completed"]
            if args.mode == "haiku" or done % 200 == 0 or done == args.games:
                elapsed = time.monotonic() - run_start
                print(
                    f"[{args.mode}] {done}/{args.games} done "
                    f"(W:{summary['White']} B:{summary['Black']} D:{summary['Draw']} "
                    f"resign:{summary['resigned']} plies:{summary['totalPlies']} "
                    f"haikuInvalid:{summary['haikuInvalid']}/{summary['haikuCalls']}) "
                    f"{elapsed:.1f}s",
                    flush=True,
                )

    with concurrent.futures.ThreadPoolExecutor(max_workers=concurrency) as executor:
        futures = [executor.submit(run_one, i) for i in range(args.games)]
        for fut in concurrent.futures.as_completed(futures):
            try:
                fut.result()
            except Exception as err:
                with stats_lock:
                    summary["failed"] += 1
                print(f"[{args.mode}] game error: {err}", file=sys.stderr, flush=True)

    total_elapsed = time.monotonic() - run_start
    print(
        f"[{args.mode}] FINISHED completed={summary['completed']} failed={summary['failed']} "
        f"W={summary['White']} B={summary['Black']} D={summary['Draw']} "
        f"resigned={summary['resigned']} totalPlies={summary['totalPlies']} "
        f"haikuCalls={summary['haikuCalls']} haikuInvalid={summary['haikuInvalid']} "
        f"haikuFallbacks={summary['haikuFallbacks']} elapsed={total_elapsed:.2f}s "
        f"output={out_path}",
        flush=True,
    )
    return 1 if summary["failed"] > 0 else 0


if __name__ == "__main__":
    raise SystemExit(main())
