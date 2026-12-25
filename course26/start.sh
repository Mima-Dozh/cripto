#!/bin/sh
set -eu
cd "$(dirname "$0")"
export COURSE26_CONFIG="${COURSE26_CONFIG:-$PWD/.env}"
export COMPOSE_ENV_FILES="$COURSE26_CONFIG"
# Workers belong to Compose and survive API/client shutdown.
WORKER_SERVICES=''
if [ -z "${BROKER_PRODUCER_URL:-}" ]; then
 WORKER_SERVICES='broker-producer'
fi
if [ -z "${BROKER_CONSUMER_URL:-}" ]; then
 WORKER_SERVICES="$WORKER_SERVICES broker-consumer"
fi
if [ -n "$WORKER_SERVICES" ]; then
 command -v docker >/dev/null 2>&1 || {
  echo 'Start RabbitMQ workers and set BROKER_PRODUCER_URL and BROKER_CONSUMER_URL' >&2
  exit 1
 }
 if [ -z "${RABBITMQ_URI_DOCKER:-}" ]; then
  if [ -n "${RABBITMQ_URI:-}" ]; then
   echo 'For external RabbitMQ, set RABBITMQ_URI_DOCKER to an address reachable from containers' >&2
   exit 1
  fi
  docker compose up -d --wait broker
 fi
 # Intentional word splitting: this list contains only the two literal service names above.
 docker compose up -d --build --no-deps $WORKER_SERVICES
fi
if [ -z "${REDIS_CONNECTION:-}" ]; then
 command -v docker >/dev/null 2>&1 || {
  echo 'Start Redis and set REDIS_CONNECTION, or install Docker Compose' >&2
  exit 1
 }
 docker compose up -d --wait redis
fi
dotnet build server/gRPC/Course26.Server.csproj -c Release
if command -v node >/dev/null 2>&1; then
 NODE_BIN="$(command -v node)"
elif [ -x /Applications/ChatGPT.app/Contents/Resources/cua_node/bin/node ]; then
 NODE_BIN=/Applications/ChatGPT.app/Contents/Resources/cua_node/bin/node
else
 echo 'Install Node.js 24 for the client development server'
 exit 1
fi
"$NODE_BIN" client/build.ts
mkdir -p data
SERVER_PID=''
CLIENT_PID=''
cleanup() {
 if [ -n "$CLIENT_PID" ]; then
  kill "$CLIENT_PID" 2>/dev/null || true
 fi
 if [ -n "$SERVER_PID" ]; then
  kill "$SERVER_PID" 2>/dev/null || true
 fi
}
trap cleanup EXIT INT TERM
dotnet server/gRPC/bin/Release/net10.0/Course26.Server.dll &
SERVER_PID=$!
echo 'Waiting for API readiness; first DH parameter generation may take several minutes...'
"$NODE_BIN" --input-type=module - "$SERVER_PID" <<'JS'
import {networkUrl} from './client/network-config.ts';
const url = (process.env.BACKEND_URL || networkUrl('HOST', 'PORT')) + '/healthz';
const pid = Number(process.argv[2]);
const started = Date.now();
let nextNotice = started + 30000;
while (true) {
  try { process.kill(pid, 0); }
  catch { throw new Error('API exited before becoming ready; see the server error above'); }
  try {
    const response = await fetch(url, {signal: AbortSignal.timeout(2000)});
    if (response.ok) break;
  } catch {}
  if (Date.now() - started > 15 * 60 * 1000)
    throw new Error('API did not become ready within 15 minutes; see the server logs above');
  if (Date.now() >= nextNotice) {
    console.log('Still waiting for API initialization...');
    nextNotice = Date.now() + 30000;
  }
  await new Promise(resolve => setTimeout(resolve, 1000));
}
console.log('API ready');
JS
"$NODE_BIN" client/dev-server.ts &
CLIENT_PID=$!
wait "$SERVER_PID"
