#!/usr/bin/env python3
"""Concurrent load-testing driver for ChessGame Web API quick-match games."""

from __future__ import annotations

import argparse
import concurrent.futures
import datetime as dt
import http.client
import json
import math
import random
import subprocess
import sys
import threading
import time
import urllib.parse
from pathlib import Path
from typing import Any

DEFAULT_BASE_URL = "http://127.0.0.1:5187"
DEFAULT_PLAYERS = 200
DEFAULT_TIME_CONTROL = "5+0"
TIME_CONTROL_CHOICES = ("5+0", "10+0", "15+10")
DEFAULT_THINK_MIN = 0.5
DEFAULT_THINK_MAX = 2.0
DEFAULT_MAX_PLIES = 80
DEFAULT_POLL_INTERVAL = 2.0
DEFAULT_RAMP_SECONDS = 0.0
DEFAULT_TIMEOUT = 900.0
DEFAULT_HTTP_TIMEOUT = 15.0
DEFAULT_MAX_UNMATCHED = 0
DEFAULT_MAX_ABORTED = 0
DEFAULT_MAX_TIMEOUTS = 0
DEFAULT_MAX_HTTP_5XX = 0
DEFAULT_MAX_NET_ERRORS = 0
DEFAULT_MAX_P95_MS = 300.0

K8S_LIMIT_CPU_PCT = 50.0
K8S_LIMIT_MEMORY_MIB = 256.0
BARRIER_TIMEOUT_SECONDS = 30.0
RESOURCE_SAMPLE_INTERVAL_SECONDS = 1.0
PS_TIMEOUT_SECONDS = 5.0

ENDPOINTS = (
    "POST /api/matchmaking/quick",
    "GET /api/games/{id}",
    "GET /api/games/{id}/legal-moves",
    "POST /api/games/{id}/move",
    "POST /api/games/{id}/resign",
)

KNOWN_END_REASONS = (
    "Aborted",
    "Timeout",
    "TimeoutVsInsufficientMaterial",
    "Resign",
    "Checkmate",
    "NoLegalMoves",
)
ALL_END_REASONS = KNOWN_END_REASONS + ("Other",)

FORBIDDEN_JSON_KEYS = ("seatToken", "inviteCode")


def _format_net_error_type(err: BaseException) -> str:
    err_no = getattr(err, "errno", None)
    if err_no is not None:
        return f"{type(err).__name__}/{err_no}"
    return type(err).__name__


class ApiClient:
    """Thread-local HTTP/HTTPS keep-alive client without implicit retries."""

    def __init__(self, base_url: str, timeout: float = DEFAULT_HTTP_TIMEOUT) -> None:
        parsed = urllib.parse.urlsplit(base_url)
        if parsed.scheme not in ("http", "https") or not parsed.hostname:
            raise ValueError(
                f"Unsupported base URL (expected http://host:port or https://host:port): {base_url}"
            )
        self.scheme = parsed.scheme
        self.host = parsed.hostname
        self.port = parsed.port or (443 if parsed.scheme == "https" else 80)
        self.base_path = parsed.path.rstrip("/")
        self.timeout = timeout
        self._local = threading.local()

    def _get_conn(self) -> http.client.HTTPConnection:
        conn = getattr(self._local, "conn", None)
        if conn is None:
            if self.scheme == "https":
                conn = http.client.HTTPSConnection(self.host, self.port, timeout=self.timeout)
            else:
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

    def close_thread_conn(self) -> None:
        """Close the calling thread's keep-alive connection, if open."""
        self._reset_conn()

    def request_json(
        self,
        method: str,
        path: str,
        body: dict[str, Any] | None = None,
        headers: dict[str, str] | None = None,
    ) -> tuple[int | None, Any, float, str | None]:
        """Perform a single HTTP request with no retry.

        Returns (status_code, parsed_json_or_none, elapsed_ms, net_error_or_none).
        """
        full_path = f"{self.base_path}{path}"
        req_headers = {"Accept": "application/json"}
        payload: bytes | None = None
        if body is not None:
            payload = json.dumps(body).encode("utf-8")
            req_headers["Content-Type"] = "application/json"
        if headers:
            req_headers.update(headers)

        conn = self._get_conn()
        started = time.perf_counter()
        try:
            conn.request(method, full_path, body=payload, headers=req_headers)
            resp = conn.getresponse()
            raw = resp.read()
            elapsed_ms = (time.perf_counter() - started) * 1000.0
            status = int(resp.status)
        except (http.client.HTTPException, OSError) as err:
            elapsed_ms = (time.perf_counter() - started) * 1000.0
            self._reset_conn()
            return None, None, elapsed_ms, _format_net_error_type(err)

        if not raw:
            return status, None, elapsed_ms, None
        try:
            parsed = json.loads(raw.decode("utf-8"))
        except (UnicodeDecodeError, json.JSONDecodeError):
            parsed = None
        return status, parsed, elapsed_ms, None


class MetricsCollector:
    """Thread-safe collector for endpoint latencies, errors, and game outcomes."""

    def __init__(self) -> None:
        self._lock = threading.Lock()
        self._endpoints: dict[str, dict[str, Any]] = {
            ep: {
                "requests": 0,
                "completed": 0,
                "latencies_ms": [],
                "http_errors_by_status": {},
                "http4xx": 0,
                "http5xx": 0,
                "net_errors": 0,
                "net_errors_by_type": {},
            }
            for ep in ENDPOINTS
        }
        self._games: dict[str, dict[str, Any]] = {}
        self._unmatched: list[str] = []
        self._active_players = 0
        self._peak_active_players = 0

    def record_http(
        self,
        endpoint: str,
        status: int | None,
        elapsed_ms: float,
        net_error: str | None,
    ) -> None:
        with self._lock:
            bucket = self._endpoints[endpoint]
            bucket["requests"] += 1
            if net_error is not None or status is None:
                bucket["net_errors"] += 1
                err_key = net_error if net_error else "UnknownError"
                err_map = bucket["net_errors_by_type"]
                err_map[err_key] = err_map.get(err_key, 0) + 1
                return
            bucket["completed"] += 1
            bucket["latencies_ms"].append(elapsed_ms)
            if status >= 400:
                key = str(status)
                err_map = bucket["http_errors_by_status"]
                err_map[key] = err_map.get(key, 0) + 1
                if 400 <= status < 500:
                    bucket["http4xx"] += 1
                elif status >= 500:
                    bucket["http5xx"] += 1

    def record_unmatched(self, reason: str) -> None:
        with self._lock:
            self._unmatched.append(reason)

    def enter_active_play(self) -> None:
        with self._lock:
            self._active_players += 1
            if self._active_players > self._peak_active_players:
                self._peak_active_players = self._active_players

    def leave_active_play(self) -> None:
        with self._lock:
            if self._active_players > 0:
                self._active_players -= 1

    def record_game_matched(self, game_id: str) -> None:
        with self._lock:
            if game_id not in self._games:
                self._games[game_id] = {
                    "finished": False,
                    "endReason": None,
                    "winner": None,
                    "isDraw": None,
                    "moveCount": None,
                }

    def record_game_finished(
        self,
        game_id: str,
        end_reason: str | None,
        winner: str | None,
        is_draw: bool | None,
        move_count: int | None,
    ) -> None:
        with self._lock:
            entry = self._games.get(game_id)
            if entry is None:
                entry = {
                    "finished": False,
                    "endReason": None,
                    "winner": None,
                    "isDraw": None,
                    "moveCount": None,
                }
                self._games[game_id] = entry
            if not entry["finished"]:
                entry["finished"] = True
                entry["endReason"] = end_reason
                entry["winner"] = winner
                entry["isDraw"] = is_draw
                entry["moveCount"] = move_count

    def build_metrics(
        self,
        requested_players: int,
        effective_players: int,
        elapsed_seconds: float,
        server_resources: dict[str, Any] | None = None,
    ) -> dict[str, Any]:
        with self._lock:
            endpoint_stats: dict[str, dict[str, Any]] = {}
            total_requests = 0
            total_completed = 0
            total_http4xx = 0
            total_http5xx = 0
            total_net_errors = 0
            total_net_errors_by_type: dict[str, int] = {}

            for ep in ENDPOINTS:
                bucket = self._endpoints[ep]
                latencies = sorted(bucket["latencies_ms"])
                total_requests += bucket["requests"]
                total_completed += bucket["completed"]
                total_http4xx += bucket["http4xx"]
                total_http5xx += bucket["http5xx"]
                total_net_errors += bucket["net_errors"]
                for err_key, count in bucket["net_errors_by_type"].items():
                    total_net_errors_by_type[err_key] = (
                        total_net_errors_by_type.get(err_key, 0) + count
                    )
                endpoint_stats[ep] = {
                    "requests": bucket["requests"],
                    "completed": bucket["completed"],
                    "p50Ms": percentile_nearest_rank(latencies, 0.50),
                    "p95Ms": percentile_nearest_rank(latencies, 0.95),
                    "p99Ms": percentile_nearest_rank(latencies, 0.99),
                    "maxMs": round(latencies[-1], 3) if latencies else None,
                    "httpErrorsByStatus": dict(sorted(bucket["http_errors_by_status"].items())),
                    "http4xx": bucket["http4xx"],
                    "http5xx": bucket["http5xx"],
                    "netErrors": bucket["net_errors"],
                    "netErrorsByType": dict(sorted(bucket["net_errors_by_type"].items())),
                }

            expected_games = effective_players // 2
            matched_games = len(self._games)
            peak_concurrent_games = self._peak_active_players // 2
            finished_games = 0
            end_reasons: dict[str, int] = {k: 0 for k in ALL_END_REASONS}
            for entry in self._games.values():
                if entry["finished"]:
                    finished_games += 1
                    reason = entry["endReason"]
                    if reason in KNOWN_END_REASONS:
                        end_reasons[reason] += 1
                    else:
                        end_reasons["Other"] += 1

            unfinished_games = matched_games - finished_games
            unmatched_players = len(self._unmatched)
            unmatched_by_reason: dict[str, int] = {}
            for reason in self._unmatched:
                unmatched_by_reason[reason] = unmatched_by_reason.get(reason, 0) + 1

        throughput_rps = (
            round(total_completed / elapsed_seconds, 3) if elapsed_seconds > 0 else 0.0
        )

        metrics: dict[str, Any] = {
            "requestedPlayers": requested_players,
            "effectivePlayers": effective_players,
            "expectedGames": expected_games,
            "matchedGames": matched_games,
            "peakConcurrentGames": peak_concurrent_games,
            "finishedGames": finished_games,
            "unfinishedGames": unfinished_games,
            "unmatchedPlayers": unmatched_players,
            "unmatchedByReason": dict(sorted(unmatched_by_reason.items())),
            "endReasons": end_reasons,
            "totalRequests": total_requests,
            "totalCompleted": total_completed,
            "totalHttp4xx": total_http4xx,
            "totalHttp5xx": total_http5xx,
            "totalNetErrors": total_net_errors,
            "netErrorsByType": dict(sorted(total_net_errors_by_type.items())),
            "elapsedSeconds": round(elapsed_seconds, 3),
            "throughputRps": throughput_rps,
            "endpoints": endpoint_stats,
        }
        if server_resources is not None:
            metrics["serverResources"] = server_resources
        return metrics


class ServerResourceSampler:
    """Samples CPU% and RSS of a local server PID every second using ps."""

    def __init__(self, pid: int) -> None:
        self.pid = pid
        self._stop_event = threading.Event()
        self._thread: threading.Thread | None = None
        self._cpu_samples: list[float] = []
        self._rss_samples: list[int] = []
        self._sample_errors = 0
        self._lock = threading.Lock()

    def _sample_once(self) -> None:
        try:
            proc = subprocess.run(
                ["ps", "-o", "%cpu=,rss=", "-p", str(self.pid)],
                capture_output=True,
                text=True,
                timeout=PS_TIMEOUT_SECONDS,
                check=False,
            )
        except (subprocess.TimeoutExpired, OSError):
            with self._lock:
                self._sample_errors += 1
            return

        if proc.returncode != 0:
            with self._lock:
                self._sample_errors += 1
            return

        line = proc.stdout.strip()
        parts = line.split()
        if len(parts) < 2:
            with self._lock:
                self._sample_errors += 1
            return

        try:
            cpu_pct = float(parts[0])
            rss_kib = int(parts[1])
        except ValueError:
            with self._lock:
                self._sample_errors += 1
            return

        with self._lock:
            self._cpu_samples.append(cpu_pct)
            self._rss_samples.append(rss_kib)

    def _run(self) -> None:
        self._sample_once()
        while not self._stop_event.wait(RESOURCE_SAMPLE_INTERVAL_SECONDS):
            self._sample_once()

    def start(self) -> None:
        self._thread = threading.Thread(
            target=self._run,
            name="server-resource-sampler",
            daemon=True,
        )
        self._thread.start()

    def stop_and_summarize(self) -> dict[str, Any]:
        self._stop_event.set()
        if self._thread is not None:
            self._thread.join(timeout=PS_TIMEOUT_SECONDS + 1.0)

        with self._lock:
            samples = len(self._cpu_samples)
            sample_errors = self._sample_errors
            cpu_avg_pct = (
                round(sum(self._cpu_samples) / samples, 2) if samples > 0 else None
            )
            cpu_max_pct = round(max(self._cpu_samples), 2) if samples > 0 else None
            rss_max_kib = max(self._rss_samples) if samples > 0 else None

        rss_max_mib = round(rss_max_kib / 1024.0, 2) if rss_max_kib is not None else None
        warnings: list[str] = []
        if cpu_max_pct is not None and cpu_max_pct > K8S_LIMIT_CPU_PCT:
            warnings.append(
                f"CPU max {cpu_max_pct:.2f}% exceeds k8s limit 500m ({K8S_LIMIT_CPU_PCT:.1f}%)"
            )
        if rss_max_mib is not None and rss_max_mib > K8S_LIMIT_MEMORY_MIB:
            warnings.append(
                f"RSS max {rss_max_mib:.2f} MiB exceeds k8s limit 256Mi ({K8S_LIMIT_MEMORY_MIB:.1f} MiB)"
            )

        return {
            "pid": self.pid,
            "samples": samples,
            "sampleErrors": sample_errors,
            "cpuAvgPct": cpu_avg_pct,
            "cpuMaxPct": cpu_max_pct,
            "rssMaxKib": rss_max_kib,
            "rssMaxMib": rss_max_mib,
            "k8sLimits": {
                "cpuPct": K8S_LIMIT_CPU_PCT,
                "memoryMib": K8S_LIMIT_MEMORY_MIB,
            },
            "warnings": warnings,
        }


def percentile_nearest_rank(sorted_vals: list[float], p: float) -> float | None:
    """Compute nearest-rank percentile on a pre-sorted list of latencies."""
    n = len(sorted_vals)
    if n == 0:
        return None
    idx = min(n - 1, max(0, math.ceil(p * n) - 1))
    return round(sorted_vals[idx], 3)


def evaluate_pass_fail(
    metrics: dict[str, Any],
    thresholds: dict[str, Any],
) -> tuple[bool, list[str]]:
    """Evaluate pass/fail criteria (excluding server resource warnings)."""
    failures: list[str] = []

    expected_games = int(metrics["expectedGames"])
    matched_games = int(metrics["matchedGames"])
    finished_games = int(metrics["finishedGames"])
    unmatched_players = int(metrics["unmatchedPlayers"])
    end_reasons = metrics["endReasons"]
    aborted = int(end_reasons.get("Aborted", 0))
    timeouts = int(end_reasons.get("Timeout", 0)) + int(
        end_reasons.get("TimeoutVsInsufficientMaterial", 0)
    )
    total_requests = int(metrics["totalRequests"])
    total_http5xx = int(metrics["totalHttp5xx"])
    total_net_errors = int(metrics["totalNetErrors"])

    max_unmatched = int(thresholds["max_unmatched"])
    max_aborted = int(thresholds["max_aborted"])
    max_timeouts = int(thresholds["max_timeouts"])
    max_http_5xx = int(thresholds["max_http_5xx"])
    max_net_errors = int(thresholds["max_net_errors"])
    max_p95_ms = float(thresholds["max_p95_ms"])

    if matched_games != expected_games:
        failures.append(
            f"matchedGames={matched_games} != expectedGames={expected_games}"
        )
    if unmatched_players > max_unmatched:
        failures.append(
            f"unmatchedPlayers={unmatched_players} > maxUnmatched={max_unmatched}"
        )
    if finished_games != expected_games:
        failures.append(
            f"finishedGames={finished_games} != expectedGames={expected_games} "
            f"(unfinishedGames={metrics['unfinishedGames']})"
        )
    if aborted > max_aborted:
        failures.append(f"aborted={aborted} > maxAborted={max_aborted}")
    if timeouts > max_timeouts:
        failures.append(f"timeouts={timeouts} > maxTimeouts={max_timeouts}")
    if total_http5xx > max_http_5xx:
        failures.append(f"totalHttp5xx={total_http5xx} > maxHttp5xx={max_http_5xx}")
    if total_net_errors > max_net_errors:
        failures.append(
            f"totalNetErrors={total_net_errors} > maxNetErrors={max_net_errors}"
        )

    if total_requests > 0:
        for ep, ep_stats in metrics["endpoints"].items():
            if int(ep_stats["completed"]) > 0:
                p95 = ep_stats["p95Ms"]
                if p95 is None or not (float(p95) < max_p95_ms):
                    failures.append(
                        f"{ep} p95Ms={p95} is not < maxP95Ms={max_p95_ms}"
                    )
    else:
        failures.append("totalRequests=0 (no HTTP requests recorded)")

    return len(failures) == 0, failures


def assert_no_secrets(serialized_json: str) -> None:
    """Abort if secret field names appear anywhere in the serialized output JSON."""
    for forbidden in FORBIDDEN_JSON_KEYS:
        if forbidden in serialized_json:
            raise RuntimeError(f"Forbidden key {forbidden!r} found in serialized JSON output")


def _strip_secret_fields(obj: Any) -> dict[str, Any]:
    """Return a shallow copy of a response dict without secret fields."""
    if not isinstance(obj, dict):
        return {}
    return {k: v for k, v in obj.items() if k not in FORBIDDEN_JSON_KEYS}


def _sleep_clamped(seconds: float, deadline: float) -> bool:
    """Sleep up to seconds without passing deadline; return True if still before deadline."""
    remaining = deadline - time.monotonic()
    if remaining <= 0.0:
        return False
    duration = max(0.0, min(seconds, remaining))
    if duration > 0.0:
        time.sleep(duration)
    return time.monotonic() < deadline


def _timed_request(
    client: ApiClient,
    collector: MetricsCollector,
    endpoint_key: str,
    method: str,
    path: str,
    body: dict[str, Any] | None = None,
    headers: dict[str, str] | None = None,
) -> tuple[int | None, Any, str | None]:
    status, parsed, elapsed_ms, net_error = client.request_json(
        method, path, body=body, headers=headers
    )
    collector.record_http(endpoint_key, status, elapsed_ms, net_error)
    return status, parsed, net_error


def run_player(
    idx: int,
    client: ApiClient,
    collector: MetricsCollector,
    time_control: str,
    think_min: float,
    think_max: float,
    max_plies: int,
    poll_interval: float,
    ramp_seconds: float,
    effective_players: int,
    seed: int,
    deadline: float,
    barrier: threading.Barrier | None,
) -> None:
    """Execute a single simulated player's quick-match lifecycle."""
    rng = random.Random(seed + idx)
    player_name = f"lt-{idx + 1}"
    seat_token: str | None = None
    game_id: str | None = None

    try:
        if ramp_seconds > 0.0:
            delay = ramp_seconds * idx / max(1, effective_players - 1)
            if not _sleep_clamped(delay, deadline):
                collector.record_unmatched("deadline_before_start")
                return
        elif barrier is not None:
            try:
                barrier.wait()
            except threading.BrokenBarrierError:
                collector.record_unmatched("barrier_error")
                return

        if time.monotonic() >= deadline:
            collector.record_unmatched("deadline_before_start")
            return

        status, parsed, net_error = _timed_request(
            client,
            collector,
            "POST /api/matchmaking/quick",
            "POST",
            "/api/matchmaking/quick",
            body={"playerName": player_name, "timeControl": time_control},
        )
        if net_error is not None:
            collector.record_unmatched("net_error")
            return
        if status != 200:
            collector.record_unmatched(f"http_{status}")
            return
        if not isinstance(parsed, dict):
            collector.record_unmatched("invalid_response")
            return

        raw_game_id = parsed.get("gameId")
        raw_seat_token = parsed.get("seatToken")
        raw_color = parsed.get("yourColor")
        if not raw_game_id or not raw_seat_token or not raw_color:
            collector.record_unmatched("missing_fields")
            return

        game_id = str(raw_game_id)
        seat_token = str(raw_seat_token)
        my_color = str(raw_color)
        state = _strip_secret_fields(parsed)
        auth_headers = {"X-Seat-Token": seat_token}

        # Wait for opponent if still in WaitingForOpponent status.
        while (
            state.get("status") == "WaitingForOpponent"
            and not state.get("isGameOver")
            and time.monotonic() < deadline
        ):
            if not _sleep_clamped(poll_interval, deadline):
                break
            poll_status, poll_body, poll_err = _timed_request(
                client,
                collector,
                "GET /api/games/{id}",
                "GET",
                f"/api/games/{game_id}",
                headers=auth_headers,
            )
            if poll_status == 404:
                collector.record_unmatched("wait_timeout")
                return
            if poll_err is None and poll_status == 200 and isinstance(poll_body, dict):
                state = _strip_secret_fields(poll_body)

        if state.get("status") == "WaitingForOpponent" and not state.get("isGameOver"):
            collector.record_unmatched("wait_timeout")
            return

        collector.record_game_matched(game_id)

        in_active_play = False
        if not state.get("isGameOver"):
            collector.enter_active_play()
            in_active_play = True

        # Play until game over or global deadline.
        try:
            while not state.get("isGameOver") and time.monotonic() < deadline:
                if state.get("currentTurn") == my_color:
                    move_count = int(state.get("moveCount") or 0)
                    if move_count >= max_plies:
                        r_status, r_body, r_err = _timed_request(
                            client,
                            collector,
                            "POST /api/games/{id}/resign",
                            "POST",
                            f"/api/games/{game_id}/resign",
                            headers=auth_headers,
                        )
                        if r_err is None and r_status == 200 and isinstance(r_body, dict):
                            state = _strip_secret_fields(r_body)
                        else:
                            g_status, g_body, g_err = _timed_request(
                                client,
                                collector,
                                "GET /api/games/{id}",
                                "GET",
                                f"/api/games/{game_id}",
                                headers=auth_headers,
                            )
                            if g_status == 404:
                                break
                            if g_err is None and g_status == 200 and isinstance(g_body, dict):
                                state = _strip_secret_fields(g_body)
                            if not state.get("isGameOver"):
                                _sleep_clamped(poll_interval, deadline)
                        continue

                    lm_status, lm_body, lm_err = _timed_request(
                        client,
                        collector,
                        "GET /api/games/{id}/legal-moves",
                        "GET",
                        f"/api/games/{game_id}/legal-moves",
                    )
                    if lm_status == 404:
                        break
                    if lm_err is not None or lm_status != 200 or not isinstance(lm_body, list):
                        _sleep_clamped(poll_interval, deadline)
                        continue

                    if len(lm_body) == 0:
                        g_status, g_body, g_err = _timed_request(
                            client,
                            collector,
                            "GET /api/games/{id}",
                            "GET",
                            f"/api/games/{game_id}",
                            headers=auth_headers,
                        )
                        if g_status == 404:
                            break
                        if g_err is None and g_status == 200 and isinstance(g_body, dict):
                            state = _strip_secret_fields(g_body)
                        if not state.get("isGameOver"):
                            _sleep_clamped(poll_interval, deadline)
                        continue

                    chosen_move = rng.choice(lm_body)
                    think_time = rng.uniform(think_min, think_max)
                    if not _sleep_clamped(think_time, deadline):
                        break

                    m_status, m_body, m_err = _timed_request(
                        client,
                        collector,
                        "POST /api/games/{id}/move",
                        "POST",
                        f"/api/games/{game_id}/move",
                        body=chosen_move,
                        headers=auth_headers,
                    )
                    if m_err is None and m_status == 200 and isinstance(m_body, dict):
                        state = _strip_secret_fields(m_body)
                    elif (
                        m_err is None
                        and m_status == 409
                        and isinstance(m_body, dict)
                        and isinstance(m_body.get("state"), dict)
                    ):
                        state = _strip_secret_fields(m_body["state"])
                    elif m_status == 404:
                        break
                    else:
                        if not _sleep_clamped(poll_interval, deadline):
                            break
                        g_status, g_body, g_err = _timed_request(
                            client,
                            collector,
                            "GET /api/games/{id}",
                            "GET",
                            f"/api/games/{game_id}",
                            headers=auth_headers,
                        )
                        if g_status == 404:
                            break
                        if g_err is None and g_status == 200 and isinstance(g_body, dict):
                            state = _strip_secret_fields(g_body)
                else:
                    if not _sleep_clamped(poll_interval, deadline):
                        break
                    g_status, g_body, g_err = _timed_request(
                        client,
                        collector,
                        "GET /api/games/{id}",
                        "GET",
                        f"/api/games/{game_id}",
                        headers=auth_headers,
                    )
                    if g_status == 404:
                        break
                    if g_err is None and g_status == 200 and isinstance(g_body, dict):
                        state = _strip_secret_fields(g_body)
        finally:
            if in_active_play:
                collector.leave_active_play()

        if state.get("isGameOver"):
            collector.record_game_finished(
                game_id=game_id,
                end_reason=state.get("endReason"),
                winner=state.get("winner"),
                is_draw=state.get("isDraw"),
                move_count=state.get("moveCount"),
            )
    finally:
        seat_token = None
        client.close_thread_conn()


def _fmt_ms(val: float | None) -> str:
    return "-" if val is None else f"{val:.2f}"


def print_summary(report: dict[str, Any]) -> None:
    """Print a concise tabular summary of the load test result."""
    m = report["metrics"]
    print("=== Load Test Summary ===")
    print(f"Base URL:        {report['config']['baseUrl']}")
    print(f"Time control:    {report['config']['timeControl']}  Seed: {report['config']['seed']}")
    print(
        f"Players:         requested={m['requestedPlayers']} effective={m['effectivePlayers']} "
        f"expectedGames={m['expectedGames']}"
    )
    print(
        f"Games:           matched={m['matchedGames']} finished={m['finishedGames']} "
        f"unfinished={m['unfinishedGames']} unmatchedPlayers={m['unmatchedPlayers']} "
        f"peakConcurrentGames={m['peakConcurrentGames']}"
    )
    if m["unmatchedByReason"]:
        print(f"UnmatchedBy:     {m['unmatchedByReason']}")
    print(f"End reasons:     {m['endReasons']}")
    print(
        f"HTTP totals:     requests={m['totalRequests']} completed={m['totalCompleted']} "
        f"4xx={m['totalHttp4xx']} 5xx={m['totalHttp5xx']} netErrors={m['totalNetErrors']}"
    )
    print(
        f"Duration:        {m['elapsedSeconds']:.3f}s  Throughput: {m['throughputRps']:.2f} req/s"
    )
    print()
    print(
        f"{'Endpoint':<32} {'Req':>7} {'Done':>7} {'p50ms':>8} {'p95ms':>8} "
        f"{'p99ms':>8} {'maxms':>8} {'4xx':>5} {'5xx':>5} {'Net':>5}"
    )
    print("-" * 106)
    for ep in ENDPOINTS:
        s = m["endpoints"][ep]
        print(
            f"{ep:<32} {s['requests']:>7} {s['completed']:>7} "
            f"{_fmt_ms(s['p50Ms']):>8} {_fmt_ms(s['p95Ms']):>8} "
            f"{_fmt_ms(s['p99Ms']):>8} {_fmt_ms(s['maxMs']):>8} "
            f"{s['http4xx']:>5} {s['http5xx']:>5} {s['netErrors']:>5}"
        )
        if s["httpErrorsByStatus"]:
            print(f"  HTTP errors: {s['httpErrorsByStatus']}")
        if s["netErrorsByType"]:
            print(f"  Net errors:  {s['netErrorsByType']}")

    sr = m.get("serverResources")
    if sr is not None:
        print()
        print(
            f"Server PID {sr['pid']}: samples={sr['samples']} sampleErrors={sr['sampleErrors']} "
            f"cpuAvg={sr['cpuAvgPct']}% cpuMax={sr['cpuMaxPct']}% "
            f"rssMax={sr['rssMaxMib']} MiB ({sr['rssMaxKib']} KiB)"
        )
        print(
            f"k8s limits: cpu=500m ({sr['k8sLimits']['cpuPct']:.1f}%) "
            f"memory=256Mi ({sr['k8sLimits']['memoryMib']:.1f} MiB)"
        )
        for warning in sr["warnings"]:
            print(f"WARNING (non-gating): {warning}")

    print()
    if report["passed"]:
        print("RESULT: PASS")
    else:
        print("RESULT: FAIL")
        for reason in report["failureReasons"]:
            print(f"  - {reason}")


def parse_args(argv: list[str] | None = None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        description="Run concurrent quick-match load test against ChessGame Web API."
    )
    parser.add_argument(
        "--base-url",
        default=DEFAULT_BASE_URL,
        help=f"Base URL of the server (default: {DEFAULT_BASE_URL}).",
    )
    parser.add_argument(
        "--players",
        type=int,
        default=DEFAULT_PLAYERS,
        help=f"Number of concurrent players (default: {DEFAULT_PLAYERS}; odd values are reduced by 1).",
    )
    parser.add_argument(
        "--time-control",
        default=DEFAULT_TIME_CONTROL,
        choices=TIME_CONTROL_CHOICES,
        help=f"Time control for quick match (default: {DEFAULT_TIME_CONTROL}).",
    )
    parser.add_argument(
        "--think-min",
        type=float,
        default=DEFAULT_THINK_MIN,
        help=f"Minimum think delay in seconds (default: {DEFAULT_THINK_MIN}).",
    )
    parser.add_argument(
        "--think-max",
        type=float,
        default=DEFAULT_THINK_MAX,
        help=f"Maximum think delay in seconds (default: {DEFAULT_THINK_MAX}).",
    )
    parser.add_argument(
        "--max-plies",
        type=int,
        default=DEFAULT_MAX_PLIES,
        help=f"Resign on own turn when moveCount >= max-plies (default: {DEFAULT_MAX_PLIES}).",
    )
    parser.add_argument(
        "--poll-interval",
        type=float,
        default=DEFAULT_POLL_INTERVAL,
        help=f"Polling interval in seconds (default: {DEFAULT_POLL_INTERVAL}).",
    )
    parser.add_argument(
        "--ramp-seconds",
        type=float,
        default=DEFAULT_RAMP_SECONDS,
        help=f"Ramp-up duration in seconds; 0 starts all via barrier (default: {DEFAULT_RAMP_SECONDS}).",
    )
    parser.add_argument(
        "--timeout",
        type=float,
        default=DEFAULT_TIMEOUT,
        help=f"Overall timeout in seconds (default: {DEFAULT_TIMEOUT}).",
    )
    parser.add_argument(
        "--http-timeout",
        type=float,
        default=DEFAULT_HTTP_TIMEOUT,
        help=f"Per-request socket timeout in seconds (default: {DEFAULT_HTTP_TIMEOUT}).",
    )
    parser.add_argument(
        "--json-out",
        type=Path,
        default=None,
        help="Optional path to write full JSON results.",
    )
    parser.add_argument(
        "--seed",
        type=int,
        default=None,
        help="Random seed (generated and recorded when omitted).",
    )
    parser.add_argument(
        "--server-pid",
        type=int,
        default=None,
        help="Optional server PID to sample CPU%% and RSS every 1s via ps.",
    )
    parser.add_argument(
        "--max-unmatched",
        type=int,
        default=DEFAULT_MAX_UNMATCHED,
        help=f"Max allowed unmatched players (default: {DEFAULT_MAX_UNMATCHED}).",
    )
    parser.add_argument(
        "--max-aborted",
        type=int,
        default=DEFAULT_MAX_ABORTED,
        help=f"Max allowed Aborted games (default: {DEFAULT_MAX_ABORTED}).",
    )
    parser.add_argument(
        "--max-timeouts",
        type=int,
        default=DEFAULT_MAX_TIMEOUTS,
        help=f"Max allowed Timeout/TimeoutVsInsufficientMaterial games (default: {DEFAULT_MAX_TIMEOUTS}).",
    )
    parser.add_argument(
        "--max-http-5xx",
        type=int,
        default=DEFAULT_MAX_HTTP_5XX,
        help=f"Max allowed HTTP 5xx responses (default: {DEFAULT_MAX_HTTP_5XX}).",
    )
    parser.add_argument(
        "--max-net-errors",
        type=int,
        default=DEFAULT_MAX_NET_ERRORS,
        help=f"Max allowed network/protocol exceptions (default: {DEFAULT_MAX_NET_ERRORS}).",
    )
    parser.add_argument(
        "--max-p95-ms",
        type=float,
        default=DEFAULT_MAX_P95_MS,
        help=f"Strict upper bound for per-endpoint p95 latency in ms (default: {DEFAULT_MAX_P95_MS}).",
    )
    return parser.parse_args(argv)


def _validate_args(args: argparse.Namespace) -> str | None:
    if args.players < 2:
        return "--players must be >= 2"
    if not (math.isfinite(args.think_min) and math.isfinite(args.think_max)):
        return "--think-min and --think-max must be finite numbers"
    if not (0.0 <= args.think_min <= args.think_max):
        return "must satisfy 0 <= --think-min <= --think-max"
    if args.max_plies < 0:
        return "--max-plies must be >= 0"
    if not math.isfinite(args.poll_interval) or args.poll_interval <= 0.0:
        return "--poll-interval must be > 0"
    if not math.isfinite(args.ramp_seconds) or args.ramp_seconds < 0.0:
        return "--ramp-seconds must be >= 0"
    if not math.isfinite(args.timeout) or args.timeout <= 0.0:
        return "--timeout must be > 0"
    if not math.isfinite(args.http_timeout) or args.http_timeout <= 0.0:
        return "--http-timeout must be > 0"
    if args.server_pid is not None and args.server_pid <= 0:
        return "--server-pid must be > 0"
    if args.max_unmatched < 0:
        return "--max-unmatched must be >= 0"
    if args.max_aborted < 0:
        return "--max-aborted must be >= 0"
    if args.max_timeouts < 0:
        return "--max-timeouts must be >= 0"
    if args.max_http_5xx < 0:
        return "--max-http-5xx must be >= 0"
    if args.max_net_errors < 0:
        return "--max-net-errors must be >= 0"
    if not math.isfinite(args.max_p95_ms) or args.max_p95_ms <= 0.0:
        return "--max-p95-ms must be > 0"
    return None


def main(argv: list[str] | None = None) -> int:
    args = parse_args(argv)
    validation_error = _validate_args(args)
    if validation_error is not None:
        print(f"ERROR: {validation_error}", file=sys.stderr)
        return 2

    try:
        client = ApiClient(args.base_url, timeout=args.http_timeout)
    except ValueError as err:
        print(f"ERROR: {err}", file=sys.stderr)
        return 2

    requested_players = args.players
    effective_players = requested_players
    if requested_players % 2 == 1:
        effective_players = requested_players - 1
        print(
            f"WARNING: --players {requested_players} is odd; reducing effective players to {effective_players}.",
            file=sys.stderr,
            flush=True,
        )

    seed = args.seed if args.seed is not None else random.SystemRandom().randint(0, 2**31 - 1)
    collector = MetricsCollector()
    barrier = (
        threading.Barrier(effective_players, timeout=BARRIER_TIMEOUT_SECONDS)
        if args.ramp_seconds == 0.0
        else None
    )

    sampler: ServerResourceSampler | None = None
    if args.server_pid is not None:
        sampler = ServerResourceSampler(args.server_pid)
        sampler.start()

    started_at = dt.datetime.now(dt.timezone.utc).isoformat()
    run_start = time.monotonic()
    deadline = run_start + args.timeout

    try:
        with concurrent.futures.ThreadPoolExecutor(max_workers=effective_players) as executor:
            futures = [
                executor.submit(
                    run_player,
                    idx,
                    client,
                    collector,
                    args.time_control,
                    args.think_min,
                    args.think_max,
                    args.max_plies,
                    args.poll_interval,
                    args.ramp_seconds,
                    effective_players,
                    seed,
                    deadline,
                    barrier,
                )
                for idx in range(effective_players)
            ]
            for fut in concurrent.futures.as_completed(futures):
                try:
                    fut.result()
                except Exception as err:
                    print(f"ERROR: worker exception: {err}", file=sys.stderr, flush=True)
                    collector.record_unmatched(f"worker_exception:{type(err).__name__}")
    finally:
        elapsed_seconds = time.monotonic() - run_start
        finished_at = dt.datetime.now(dt.timezone.utc).isoformat()
        server_resources = sampler.stop_and_summarize() if sampler is not None else None

    thresholds = {
        "max_unmatched": args.max_unmatched,
        "max_aborted": args.max_aborted,
        "max_timeouts": args.max_timeouts,
        "max_http_5xx": args.max_http_5xx,
        "max_net_errors": args.max_net_errors,
        "max_p95_ms": args.max_p95_ms,
    }
    metrics = collector.build_metrics(
        requested_players=requested_players,
        effective_players=effective_players,
        elapsed_seconds=elapsed_seconds,
        server_resources=server_resources,
    )
    passed, failure_reasons = evaluate_pass_fail(metrics, thresholds)

    report: dict[str, Any] = {
        "startedAt": started_at,
        "finishedAt": finished_at,
        "passed": passed,
        "failureReasons": failure_reasons,
        "config": {
            "baseUrl": args.base_url,
            "requestedPlayers": requested_players,
            "effectivePlayers": effective_players,
            "timeControl": args.time_control,
            "thinkMin": args.think_min,
            "thinkMax": args.think_max,
            "maxPlies": args.max_plies,
            "pollInterval": args.poll_interval,
            "rampSeconds": args.ramp_seconds,
            "timeout": args.timeout,
            "httpTimeout": args.http_timeout,
            "seed": seed,
            "serverPid": args.server_pid,
        },
        "thresholds": {
            "maxUnmatched": args.max_unmatched,
            "maxAborted": args.max_aborted,
            "maxTimeouts": args.max_timeouts,
            "maxHttp5xx": args.max_http_5xx,
            "maxNetErrors": args.max_net_errors,
            "maxP95Ms": args.max_p95_ms,
        },
        "metrics": metrics,
    }

    serialized = json.dumps(report, ensure_ascii=False, indent=2)
    assert_no_secrets(serialized)

    if args.json_out is not None:
        args.json_out.parent.mkdir(parents=True, exist_ok=True)
        args.json_out.write_text(serialized + "\n", encoding="utf-8")

    print_summary(report)
    if args.json_out is not None:
        print(f"JSON output: {args.json_out}")
    return 0 if passed else 1


if __name__ == "__main__":
    raise SystemExit(main())
