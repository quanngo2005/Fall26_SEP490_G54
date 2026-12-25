#!/usr/bin/env sh
set -eu

ROOT=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
COMPOSE_FILE="$ROOT/docker/docker-compose.yml"
ENV_FILE="$ROOT/docker/.env"
if [ -z "${API_PORT:-}" ]; then
  if [ "$(uname -s)" = "Darwin" ]; then
    API_PORT="5001"
  else
    API_PORT="5000"
  fi
fi
API_BASE="http://localhost:${API_PORT}"
API_URL="${API_BASE}/health"
FRONTEND_URL="http://localhost:4200/login"

# Include common macOS/Unix developer tool paths (works even outside interactive shells)
if [ -d "$HOME/.dotnet" ] && [ -z "${DOTNET_ROOT:-}" ]; then
  export DOTNET_ROOT="$HOME/.dotnet"
fi
for p in \
  "$HOME/.dotnet" \
  "$HOME/.dotnet/tools" \
  "$HOME/.local/node/bin" \
  "/opt/homebrew/bin" \
  "/usr/local/bin" \
  "/Applications/Docker.app/Contents/Resources/bin"
do
  if [ -d "$p" ]; then
    case ":$PATH:" in
      *":$p:"*) ;;
      *) PATH="$p:$PATH" ;;
    esac
  fi
done
export PATH

MODE="native"
RESET_DEV_DATA=0
RESTART_PROCESSES=0

print_help() {
  cat <<'EOF'
Usage: ./run.sh [command | options]

Commands:
  start                 Start Postgres/Redis/pgAdmin in Docker, run DbMigrator,
                        and launch native API (:5001 on macOS, :5000 on Linux;
                        override with API_PORT) + Angular (:4200). (default)
  stop                  Stop ALL G54 processes (API, Angular, run.sh, Docker).
  restart               Stop all native G54 processes and start everything fresh.
  reset                 Stop native processes, reset sample dev data, flush Redis,
                        re-run DbMigrator, and restart API + Angular fresh.

Options:
  --stop, -s            Same as `stop`.
  --restart             Same as `restart`.
  --reset, --reset-dev-data, -r
                        Same as `reset` (DEV ONLY: resets sample business data).
  --docker, -d          Run the full stack in Docker (:8080 frontend, :5000 API).
  --help, -h            Show this help message.
EOF
}

for arg in "$@"; do
  case "$arg" in
    start) MODE="native" ;;
    stop|--stop|-s) MODE="stop" ;;
    restart|--restart) MODE="native"; RESTART_PROCESSES=1 ;;
    reset|--reset|--reset-dev-data|-r) MODE="native"; RESET_DEV_DATA=1; RESTART_PROCESSES=1 ;;
    docker|--docker|-d) MODE="docker" ;;
    help|--help|-h)
      print_help
      exit 0
      ;;
    *)
      echo "Unknown command or option: $arg (use --help for usage)" >&2
      exit 1
      ;;
  esac
done

load_env() {
  [ -f "$ENV_FILE" ] || cp "$ROOT/docker/.env.example" "$ENV_FILE"
  while IFS= read -r line || [ -n "$line" ]; do
    line=$(printf '%s' "$line" | tr -d '\r')
    case "$line" in
      ''|'#'*) continue ;;
      *=*)
        key=${line%%=*}
        val=${line#*=}
        key=$(printf '%s' "$key" | tr -d '[:space:]')
        case "$key" in
          ''|*[!A-Za-z0-9_]*) continue ;;
        esac
        export "$key=$val"
        ;;
    esac
  done < "$ENV_FILE"

  export POSTGRES_DB="${POSTGRES_DB:-bpms_db}"
  export POSTGRES_USER="${POSTGRES_USER:-postgres}"
  export POSTGRES_PASSWORD="${POSTGRES_PASSWORD:-postgres}"
  export BootstrapAdmin__Enabled="${BOOTSTRAP_ADMIN_ENABLED:-false}"
  export BootstrapAdmin__Email="${BOOTSTRAP_ADMIN_EMAIL:-}"
  export BootstrapAdmin__Password="${BOOTSTRAP_ADMIN_PASSWORD:-}"
  export SeedData__DemoPassword="${SEED_DEMO_PASSWORD:-}"
  # One demo day for the seed and the API's fixed business clock (Development only).
  export SeedData__BusinessDate="${SEED_BUSINESS_DATE:-2027-01-18}"
  export BusinessClock__Mode="Fixed"
  export BusinessClock__BusinessDate="$SeedData__BusinessDate"
  export Jwt__Key="${JWT_KEY:-}"
  export ConnectionStrings__Postgres="Host=localhost;Port=5432;Database=${POSTGRES_DB};Username=${POSTGRES_USER};Password=${POSTGRES_PASSWORD}"
  export ASPNETCORE_ENVIRONMENT="Development"
}

ensure_docker() {
  if ! command -v docker >/dev/null 2>&1; then
    return 1
  fi
  if docker info >/dev/null 2>&1; then
    return 0
  fi
  if [ "$(uname -s)" = "Darwin" ] && [ -d "/Applications/Docker.app" ]; then
    echo "Starting Docker Desktop..."
    open -a Docker
    i=0
    while [ "$i" -lt 60 ]; do
      if docker info >/dev/null 2>&1; then
        return 0
      fi
      sleep 2
      i=$((i + 1))
    done
  fi
  echo "Docker is installed but the daemon is not running. Please start Docker Desktop." >&2
  return 1
}

wait_for_postgres() {
  i=0
  while [ "$i" -lt 30 ]; do
    if docker compose --env-file "$ENV_FILE" -f "$COMPOSE_FILE" exec -T postgres \
      pg_isready -U "$POSTGRES_USER" -d "$POSTGRES_DB" >/dev/null 2>&1; then
      return 0
    fi
    sleep 2
    i=$((i + 1))
  done
  echo "PostgreSQL did not become ready in time." >&2
  return 1
}

kill_tree() {
  target_pid="$1"
  sig="${2:-TERM}"
  for child in $(pgrep -P "$target_pid" 2>/dev/null || true); do
    kill_tree "$child" "$sig"
  done
  kill "-$sig" "$target_pid" 2>/dev/null || true
}

collect_native_pids() {
  self_pid="$$"
  parent_pid="$PPID"

  # 1. Processes matching G54.Api, G54.DbMigrator, frontend workspace, or other run.sh supervisors
  ps -eo pid=,command= 2>/dev/null | while IFS= read -r row; do
    pid=$(printf '%s\n' "$row" | awk '{print $1}')
    cmd=$(printf '%s\n' "$row" | sed 's/^[[:space:]]*[0-9][0-9]*[[:space:]]*//')
    [ -n "$pid" ] || continue
    [ "$pid" = "$self_pid" ] && continue
    [ "$pid" = "$parent_pid" ] && continue

    case "$cmd" in
      *"run.sh stop"*|*"run.sh --stop"*|*"run.sh -s"*|*"run.sh reset"*|*"run.sh --reset"*|*"run.sh restart"*|*"run.sh --restart"*)
        continue
        ;;
      *"G54.Api"*|*"G54.DbMigrator"*|*"$ROOT/frontend"*|*"$ROOT/run.sh"*|*"./run.sh"*)
        printf '%s\n' "$pid"
        ;;
    esac
  done

  # 2. Listeners on :5000 / :5001 / $API_PORT (dotnet / G54.Api only — never macOS ControlCenter) and :4200 (Angular / Node)
  if command -v lsof >/dev/null 2>&1; then
    for port in 5000 5001 "$API_PORT"; do
      for pid in $(lsof -tiTCP:"$port" -sTCP:LISTEN 2>/dev/null || true); do
        [ "$pid" = "$self_pid" ] && continue
        cmd=$(ps -p "$pid" -o command= 2>/dev/null || true)
        case "$cmd" in
          *"G54.Api"*|*"dotnet"*) printf '%s\n' "$pid" ;;
        esac
      done
    done
    for pid in $(lsof -tiTCP:4200 -sTCP:LISTEN 2>/dev/null || true); do
      [ "$pid" = "$self_pid" ] && continue
      cmd=$(ps -p "$pid" -o command= 2>/dev/null || true)
      case "$cmd" in
        *"ng serve"*|*"@angular/cli"*|*"$ROOT/frontend"*|*"node"*) printf '%s\n' "$pid" ;;
      esac
    done
  fi
}

stop_native_processes() {
  pids=$(collect_native_pids | sort -u)
  if [ -z "$pids" ]; then
    echo "No running native G54 processes found."
    return 0
  fi

  echo "Stopping native G54 processes..."
  for pid in $pids; do
    kill_tree "$pid" TERM
  done

  # Wait up to 5 seconds for graceful shutdown, then force-kill leftovers
  i=0
  while [ "$i" -lt 10 ]; do
    remaining=""
    for pid in $pids; do
      if kill -0 "$pid" 2>/dev/null; then
        remaining="$remaining $pid"
      fi
    done
    [ -z "$remaining" ] && break
    sleep 0.5
    i=$((i + 1))
  done

  for pid in $(collect_native_pids | sort -u); do
    kill_tree "$pid" KILL
  done
}

stop_docker_services() {
  if command -v docker >/dev/null 2>&1 && docker info >/dev/null 2>&1; then
    COMPOSE_ENV="$ENV_FILE"
    [ -f "$COMPOSE_ENV" ] || COMPOSE_ENV="$ROOT/docker/.env.example"
    echo "Stopping Docker Compose services..."
    docker compose --env-file "$COMPOSE_ENV" -f "$COMPOSE_FILE" down --remove-orphans
  fi
}

reset_dev_data() {
  RESET_SQL="$ROOT/backend/src/G54.DAL/Scripts/reset_dev_business_data.sql"
  if [ ! -f "$RESET_SQL" ]; then
    echo "Reset script not found: $RESET_SQL" >&2
    exit 1
  fi
  echo "WARNING: Resetting sample business data in database '$POSTGRES_DB'..."
  docker compose --env-file "$ENV_FILE" -f "$COMPOSE_FILE" cp "$RESET_SQL" postgres:/tmp/reset_dev_business_data.sql
  docker compose --env-file "$ENV_FILE" -f "$COMPOSE_FILE" exec -T postgres \
    psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -v ON_ERROR_STOP=1 -f /tmp/reset_dev_business_data.sql
  docker compose --env-file "$ENV_FILE" -f "$COMPOSE_FILE" exec -T redis \
    redis-cli FLUSHDB >/dev/null 2>&1 || true
}

is_up() {
  curl -fsS --max-time 3 "$1" >/dev/null 2>&1
}

warn_airplay_conflict() {
  if [ "$API_PORT" = "5000" ] && [ "$(uname -s)" = "Darwin" ] && command -v lsof >/dev/null 2>&1; then
    if lsof -iTCP:5000 -sTCP:LISTEN 2>/dev/null | grep -qi "ControlCe"; then
      echo "WARNING: macOS AirPlay Receiver (ControlCenter) is also listening on port 5000." >&2
      echo "         Browser requests to http://localhost:5000 may hit AirTunes (403 Forbidden)." >&2
      echo "         Fix: System Settings -> General -> AirDrop & Handoff -> turn OFF 'AirPlay Receiver', or run with API_PORT=5001." >&2
    fi
  fi
}

open_browser() {
  if [ "$(uname -s)" = "Darwin" ] && command -v open >/dev/null 2>&1; then
    open "$1" >/dev/null 2>&1 || true
  elif command -v xdg-open >/dev/null 2>&1; then
    xdg-open "$1" >/dev/null 2>&1 || true
  fi
}

if [ "$MODE" = "stop" ]; then
  stop_native_processes
  stop_docker_services
  echo "All G54 processes and Docker services stopped."
  exit 0
fi

load_env

if [ "$MODE" = "docker" ]; then
  ensure_docker || exit 1
  stop_native_processes
  echo "Starting G54 Docker stack:"
  echo "  Frontend: http://localhost:${FRONTEND_PORT:-8080}/login"
  echo "  API:      http://localhost:5000"
  echo "  Swagger:  http://localhost:5000/swagger"
  echo "  pgAdmin:  http://localhost:5050"
  exec docker compose --env-file "$ENV_FILE" -f "$COMPOSE_FILE" up --build
fi

for cmd in dotnet npm curl; do
  if ! command -v "$cmd" >/dev/null 2>&1; then
    echo "Missing required tool: $cmd" >&2
    exit 1
  fi
done

if [ "$RESTART_PROCESSES" -eq 1 ]; then
  stop_native_processes
fi

warn_airplay_conflict

if ensure_docker; then
  docker compose --env-file "$ENV_FILE" -f "$COMPOSE_FILE" stop api frontend >/dev/null 2>&1 || true
  docker compose --env-file "$ENV_FILE" -f "$COMPOSE_FILE" up -d postgres redis pgadmin
  wait_for_postgres
  if [ "$RESET_DEV_DATA" -eq 1 ]; then
    reset_dev_data
  fi
  dotnet run --project "$ROOT/backend/src/G54.DbMigrator/G54.DbMigrator.csproj"
else
  echo "Warning: Docker unavailable; infrastructure and migrations skipped." >&2
fi

API_PID=""
FE_PID=""
READY_PID=""

cleanup() {
  trap - INT TERM EXIT
  if [ -n "$READY_PID" ]; then
    kill "$READY_PID" 2>/dev/null || true
  fi
  if [ -n "$API_PID" ]; then
    kill_tree "$API_PID" TERM
  fi
  if [ -n "$FE_PID" ]; then
    kill_tree "$FE_PID" TERM
  fi
}

if is_up "$API_URL"; then
  echo "API is already running at $API_BASE."
else
  if [ "$(uname -s)" = "Darwin" ]; then
    # Avoid .NET 10 SDK dotnet-watch mixed-slash bug (obj\Debug/.../staticwebassets.development.json) on macOS
    # Use --no-launch-profile so launchSettings.json (http://localhost:5000) does not override ASPNETCORE_URLS
    ASPNETCORE_URLS="$API_BASE" dotnet run --no-launch-profile --project "$ROOT/backend/src/G54.Api/G54.Api.csproj" &
  else
    ASPNETCORE_URLS="$API_BASE" dotnet watch --no-launch-profile --project "$ROOT/backend/src/G54.Api/G54.Api.csproj" run &
  fi
  API_PID=$!
fi

if is_up "$FRONTEND_URL"; then
  echo "Frontend is already running at $FRONTEND_URL."
else
  [ -d "$ROOT/frontend/node_modules" ] || npm install --prefix "$ROOT/frontend"
  if [ "$API_PORT" = "5001" ]; then
    npm start --prefix "$ROOT/frontend" -- --host 0.0.0.0 --configuration development-5001 &
  else
    npm start --prefix "$ROOT/frontend" -- --host 0.0.0.0 &
  fi
  FE_PID=$!
fi

if [ -z "$API_PID" ] && [ -z "$FE_PID" ]; then
  echo "G54 development is ready:"
  echo "  Frontend: $FRONTEND_URL"
  echo "  API:      $API_BASE"
  echo "  Swagger:  $API_BASE/swagger"
  echo "  pgAdmin:  http://localhost:5050"
  open_browser "$FRONTEND_URL"
  exit 0
fi

trap cleanup INT TERM EXIT

(
  i=0
  while [ "$i" -lt 300 ]; do
    if is_up "$API_URL" && is_up "$FRONTEND_URL"; then
      echo ""
      echo "G54 development is ready:"
      echo "  Frontend: $FRONTEND_URL"
      echo "  API:      $API_BASE"
      echo "  Swagger:  $API_BASE/swagger"
      echo "  pgAdmin:  http://localhost:5050"
      echo "Press Ctrl+C to stop API and frontend."
      open_browser "$FRONTEND_URL"
      exit 0
    fi
    sleep 2
    i=$((i + 1))
  done
) &
READY_PID=$!

wait
