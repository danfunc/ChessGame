# ChessGame 負荷試験ツール (`tools/loadtest.py`)

`POST /api/matchmaking/quick` を使って複数プレイヤーを同時に対戦させ、マッチ成立率・終局状態・エンドポイント別レイテンシ・HTTP/通信エラー・サーバー資源使用量を計測する負荷試験スクリプトです。

## 前提

- Python 3 (標準ライブラリのみ使用、`pip` インストール不要)
- ローカルで Release ビルドした `ChessGame.Web` サーバー
- 秘密値 (`seatToken`, `inviteCode`) は標準出力・ログ・JSON 出力に保存されません

## Release サーバー起動例

SQLite DB を一時ディレクトリ配下に置き、シード対局を無効 (`CHESS_SEED_GAMES=0`) にして起動します。本番 (`deploy/k8s/deployment.yaml`) では `CHESS_SEED_GAMES=100` が設定されています。

```bash
dotnet build -c Release --disable-build-servers Web/ChessGame.Web.csproj

CHESS_DB_PATH="$TMPDIR/chess-loadtest.db" CHESS_SEED_GAMES=0 \
  dotnet run -c Release --no-build --project Web/ChessGame.Web.csproj \
  --urls http://127.0.0.1:5187
```

別ターミナルでヘルスチェックを確認します。

```bash
curl -fsS http://127.0.0.1:5187/healthz
```

## サーバー実 PID の取得

`dotnet run` の親 PID ではなく、ポートを LISTEN している `ChessGame.Web` 子プロセスの実 PID を `--server-pid` に渡します。

```bash
PID=$(lsof -nP -iTCP:5187 -sTCP:LISTEN -t)
ps -o pid=,comm= -p "$PID"
```

出力が `ChessGame.Web` であることを確認してください。

## CLI 引数一覧

| 引数 | 既定値 | 説明 |
| --- | --- | --- |
| `--base-url` | `http://127.0.0.1:5187` | 対象サーバー URL (`http://` / `https://`) |
| `--players` | `200` | 同時プレイヤー数。奇数は stderr に警告を出して 1 人減らす。`< 2` は終了コード `2` |
| `--time-control` | `5+0` | `5+0` / `10+0` / `15+10` |
| `--think-min` | `0.5` | 指し手前の最小待機秒 (`0 <= think-min <= think-max`) |
| `--think-max` | `2.0` | 指し手前の最大待機秒 |
| `--max-plies` | `80` | 自手番で `moveCount >= max-plies` になったら投了して終局 |
| `--poll-interval` | `2.0` | 待機中・相手番のポーリング間隔秒 (毎回全盤面を取る。ブラウザは変更通知 (SSE) を使うので、実際より重い条件になる) |
| `--ramp-seconds` | `0.0` | `0` なら `Barrier` で同時開始、`> 0` なら均等にずらして開始 (macOS の 200 人試験では `2` 程度を推奨) |
| `--timeout` | `900.0` | 全体の上限秒数 |
| `--http-timeout` | `15.0` | リクエスト単位のソケットタイムアウト秒 |
| `--json-out` | なし | 結果 JSON の保存先 (親ディレクトリを自動作成) |
| `--seed` | ランダム生成 | 乱数シード (各プレイヤーは `seed + idx` を使用) |
| `--server-pid` | なし | 1 秒ごとに `ps -o %cpu=,rss= -p <pid>` で資源計測 |
| `--max-unmatched` | `0` | 許容する未マッチ人数 |
| `--max-aborted` | `0` | 許容する `Aborted` 局数 |
| `--max-timeouts` | `0` | 許容する `Timeout` / `TimeoutVsInsufficientMaterial` 合計局数 |
| `--max-http-5xx` | `0` | 許容する HTTP 5xx 件数 |
| `--max-net-errors` | `0` | 許容する通信・プロトコル例外件数 |
| `--max-p95-ms` | `300.0` | エンドポイント別 `p95Ms` の厳密上限 (`p95Ms < max-p95-ms`) |

## 合否基準と終了コード

すべての条件を満たした場合に合格 (終了コード `0`)、1 つでも違反した場合に不合格 (終了コード `1`)、引数不正は終了コード `2` です。

1. `matchedGames == expectedGames` かつ `unmatchedPlayers <= max-unmatched`
2. `finishedGames == expectedGames` (未終局 0)
3. `endReasons["Aborted"] <= max-aborted`
4. `endReasons["Timeout"] + endReasons["TimeoutVsInsufficientMaterial"] <= max-timeouts`
5. `totalHttp5xx <= max-http-5xx`
6. `totalNetErrors <= max-net-errors`
7. `totalRequests > 0` かつ `completed > 0` の全エンドポイントで `p95Ms < max-p95-ms`

### k8s リソース上限との比較 (警告のみ・非ゲート)

`--server-pid` 指定時は、`deploy/k8s/deployment.yaml` の limits と比較して超過があれば警告を表示します (合否判定には含めません)。

- CPU: `500m` (`50.0%`)
- Memory: `256Mi` (`256.0 MiB`)

### 主な追加出力メトリクス

- `netErrorsByType`: 通信・プロトコル例外の型別件数 (`errno` がある場合は `型名/errno`、ない場合は `型名`、不明時は `UnknownError`)。トップレベル (全エンドポイント合算) と各エンドポイント別に出力されます。
- `peakConcurrentGames`: 対局中プレイヤー数のピーク (`_peak_active_players // 2`) から算出した同時進行局数のピーク。マッチ成立後にすでに終局済み (`isGameOver=true`) の場合はカウント対象外です。

### macOS での同時接続バーストに関する注意

macOS では `kern.ipc.somaxconn = 128` が既定のため、`--players 200 --ramp-seconds 0` で 200 接続を一斉バーストさせると accept キュー溢れにより ASP.NET Core 到達前に `net_error` が発生しえます。macOS で 200 人試験を実行する場合は `--ramp-seconds 2` 程度の指定を推奨します。

## 実行例

### スモークテスト (`--players 10`)

```bash
python3 tools/loadtest.py \
  --base-url http://127.0.0.1:5187 \
  --players 10 \
  --time-control 5+0 \
  --seed 1 \
  --server-pid "$PID" \
  --json-out "$TMPDIR/loadtest-smoke-10.json"
```

### 200 人同時対戦 (`--players 200`)

```bash
python3 tools/loadtest.py \
  --base-url http://127.0.0.1:5187 \
  --players 200 \
  --time-control 5+0 \
  --ramp-seconds 2 \
  --seed 42 \
  --server-pid "$PID" \
  --json-out "$TMPDIR/loadtest-200.json"
```

試験終了後は `ChessGame.Web` 子プロセスと `dotnet run` 親プロセスの両方を停止し、`lsof -nP -iTCP:5187 -sTCP:LISTEN` が空であることを確認してください。
