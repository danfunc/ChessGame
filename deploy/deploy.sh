#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
K8S_DIR="${SCRIPT_DIR}/k8s"

WORKER_HOST="${WORKER_HOST:-root@k3s-worker-1.private.danfuncl.com}"
CP_HOST="${CP_HOST:-root@pve01.private.danfuncl.com}"
CP_CTID="${CP_CTID:-114}"
WORKER_IP="${WORKER_IP:-192.168.50.153}"
NODE_PORT="${NODE_PORT:-30808}"
IMAGE_NAME="chessgame-web:0.3.0"
KUBECTL_PREFIX="pct exec ${CP_CTID} -- env PATH=/run/wrappers/bin:/run/current-system/sw/bin k3s kubectl"

TMP_DIR="$(mktemp -d /tmp/chessgame-web.XXXXXX)"
TMP_TAR="${TMP_DIR}/chessgame-web.tar"
cleanup() {
  rm -rf "${TMP_DIR}"
}
trap cleanup EXIT

echo "==> 1. Build linux/amd64 container archive tar via dotnet publish"
NUGET_PACKAGES="${NUGET_PACKAGES:-$HOME/.nuget/packages}" \
  dotnet publish "${REPO_ROOT}/Web/ChessGame.Web.csproj" \
  -c Release \
  -r linux-x64 \
  --self-contained false \
  --disable-build-servers \
  /t:PublishContainer \
  -p:ContainerArchiveOutputPath="${TMP_TAR}"

echo "==> 2. Transfer tar to ${WORKER_HOST} and import into k3s containerd"
REMOTE_TAR="/tmp/chessgame-web-$$.tar"
scp -o BatchMode=yes "${TMP_TAR}" "${WORKER_HOST}:${REMOTE_TAR}"
ssh -o BatchMode=yes "${WORKER_HOST}" \
  "set -e; trap 'rm -f ${REMOTE_TAR}' EXIT; k3s ctr images import '${REMOTE_TAR}'; k3s ctr images ls -q | grep -E '^(docker\\.io/library/)?${IMAGE_NAME}\$'"

echo "==> 3. Apply namespace chess manifests (namespace, pvc, deployment, service)"
cat "${K8S_DIR}/namespace.yaml" <(printf '\n---\n') \
    "${K8S_DIR}/pvc.yaml" <(printf '\n---\n') \
    "${K8S_DIR}/deployment.yaml" <(printf '\n---\n') \
    "${K8S_DIR}/service.yaml" | \
  ssh -o BatchMode=yes "${CP_HOST}" "${KUBECTL_PREFIX} apply -f -"

echo "==> 4. Wait for rollout in namespace chess"
ssh -o BatchMode=yes "${CP_HOST}" "${KUBECTL_PREFIX} -n chess rollout status deployment/chessgame-web --timeout=120s"
ssh -o BatchMode=yes "${CP_HOST}" "${KUBECTL_PREFIX} -n chess get pods,pvc,svc -o wide"

echo "==> 5. Smoke test live HTTP endpoints via NodePort http://${WORKER_IP}:${NODE_PORT}"
BASE_URL="http://${WORKER_IP}:${NODE_PORT}"
curl -fsS "${BASE_URL}/healthz"
echo
curl -fsS "${BASE_URL}/" | head -n 5

HUMAN_CREATE_JSON="$(curl -fsS -X POST -H 'Content-Type: application/json' -d '{"opponent":"human"}' "${BASE_URL}/api/games")"
HUMAN_GAME_ID="$(python3 -c 'import json,sys; d=json.loads(sys.stdin.read()); print(d["gameId"])' <<<"${HUMAN_CREATE_JSON}")"
INVITE_CODE="$(python3 -c 'import json,sys; d=json.loads(sys.stdin.read()); print(d["inviteCode"])' <<<"${HUMAN_CREATE_JSON}")"
echo "Created human game: ${HUMAN_GAME_ID}"

JOIN_JSON="$(curl -fsS -X POST -H 'Content-Type: application/json' -d "{\"inviteCode\":\"${INVITE_CODE}\"}" "${BASE_URL}/api/games/${HUMAN_GAME_ID}/join")"
python3 -c 'import json,sys; d=json.loads(sys.stdin.read()); assert d["blackJoined"] is True and d["status"] == "InProgress"; print(json.dumps({"gameId": d["gameId"], "status": d["status"], "blackJoined": d["blackJoined"], "yourColor": d["yourColor"]}))' <<<"${JOIN_JSON}"

AI_CREATE_JSON="$(curl -fsS -X POST -H 'Content-Type: application/json' -d '{"opponent":"random"}' "${BASE_URL}/api/games")"
AI_GAME_ID="$(python3 -c 'import json,sys; d=json.loads(sys.stdin.read()); print(d["gameId"])' <<<"${AI_CREATE_JSON}")"
AI_WHITE_TOKEN="$(python3 -c 'import json,sys; d=json.loads(sys.stdin.read()); print(d["seatToken"])' <<<"${AI_CREATE_JSON}")"
echo "Created AI game: ${AI_GAME_ID}"

AI_MOVE_JSON="$(curl -fsS -X POST -H 'Content-Type: application/json' -H "X-Seat-Token: ${AI_WHITE_TOKEN}" -d '{"fromX":4,"fromY":1,"toX":4,"toY":3}' "${BASE_URL}/api/games/${AI_GAME_ID}/move")"
python3 -c 'import json,sys; d=json.loads(sys.stdin.read()); print("After e2->e4 + AI:", json.dumps({"gameId": d["gameId"], "currentTurn": d["currentTurn"], "moveCount": d["moveCount"], "lastMove": d["lastMove"]}))' <<<"${AI_MOVE_JSON}"
