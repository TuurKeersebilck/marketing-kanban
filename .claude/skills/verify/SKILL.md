---
name: verify
description: How to run and drive Marketing Kanban locally to verify a change end to end (API, UI in headless Chromium, Docker stack). Use before opening a PR for anything user-visible or deployment-related.
---

# Verifying changes in Marketing Kanban

Report what was verified and what was NOT (real phones, production data, the server). Use throwaway
databases and the `mk-verify` compose project so nothing touches real data.

## Build and test

```bash
export PATH=$PATH:~/.dotnet DOTNET_ROOT=~/.dotnet DOTNET_CLI_TELEMETRY_OPTOUT=1
(cd backend && dotnet build && dotnet test)        # Docker must be running
(cd frontend && npm run build && npm test)         # build includes the vue-tsc type check
```

A cached restore hides NuGet vulnerability warnings. Before a PR that touches packages:
`dotnet list package --vulnerable --include-transitive` (from `backend/`).

## Run the API against a throwaway Postgres

```bash
docker run -d --rm --name mk-verify-pg -e POSTGRES_PASSWORD=devpass -e POSTGRES_DB=marketing_kanban \
  -p 127.0.0.1:55432:5432 postgres:18-alpine
until docker exec mk-verify-pg pg_isready -q; do sleep 1; done
(cd backend && dotnet build src/MarketingKanban.Api)
# Run the built dll directly (not `dotnet run`), so the background PID is the API itself.
(cd backend/src/MarketingKanban.Api && ASPNETCORE_ENVIRONMENT=Development \
  CONNECTION_STRING="Host=127.0.0.1;Port=55432;Database=marketing_kanban;Username=postgres;Password=devpass" \
  APP_URL=http://localhost:5191 \
  exec dotnet bin/Debug/net10.0/MarketingKanban.Api.dll --urls http://127.0.0.1:5199) &
API_PID=$!
until curl -sf http://127.0.0.1:5199/api/health; do sleep 1; done
```

- `--environment` on `dotnet run` does not reach the app: set `ASPNETCORE_ENVIRONMENT` instead
- `APP_URL` must be the Vite address: the live hub refuses any other `Origin` (`403 CSRF_CHECK_FAILED` on `/api/hubs/boards/negotiate`), and the Development default is port 5173
- Inspect data: `docker exec mk-verify-pg psql -U postgres -d marketing_kanban -c "..."`
- Stop: `kill $API_PID` (or `pgrep -f "MarketingKanban.Api.dll"` then kill that PID), `docker stop mk-verify-pg`

## Drive the UI in headless Chromium

```bash
cd frontend && API_PROXY_TARGET=http://127.0.0.1:5199 npx vite --port 5191 --strictPort &
```

Playwright's Chromium is cached; install only `playwright-core` in the scratchpad (never in the repo):

```bash
cd <scratchpad> && npm init -y && npm i playwright-core
CHROME=$(find ~/.cache/ms-playwright -name headless_shell -type f | head -1)
```

In the script: `chromium.launch({ executablePath: CHROME })`, collect `console` errors and `pageerror`,
screenshot at 1440x900, 1024x768 and 390x844, and in dark mode (`colorScheme: "dark"`). Read the
screenshots back to check them. Useful selectors: `[data-sidebar='trigger']`, `[data-testid=...]`.

## Verify the Docker stack

```bash
E=<scratchpad>/compose.env; O=<scratchpad>/compose.override.yml
printf 'POSTGRES_PASSWORD=%s\nFRONTEND_PORT=18091\n' "$(openssl rand -hex 16)" > $E
# --env-file only fills ${...} in the compose file; the backend reads its settings from the repo's
# .env (env_file), which may not exist. It refuses to start without APP_URL, so pass them here.
printf 'services:\n  backend:\n    environment:\n      APP_URL: http://localhost:18091\n      ADMIN_EMAIL: ann@example.test\n      ADMIN_PASSWORD: verify-pass-123\n      ADMIN_NAME: Ann\n' > $O
# Name the override too: with -f, compose no longer loads docker-compose.override.yml (the builds) by itself.
docker compose -p mk-verify --env-file $E -f docker-compose.yml -f docker-compose.override.yml -f $O up -d --build
curl -sI http://127.0.0.1:18091/ ; curl -s http://127.0.0.1:18091/api/health
```

Always clean up, also when a step failed (the env file holds a generated password):

```bash
docker compose -p mk-verify --env-file $E -f docker-compose.yml -f docker-compose.override.yml -f $O down -v; rm -f $E $O
```

- Check security headers on `/`, `/assets/*` and `/api/*` (nginx drops inherited headers per location)
- Changing API calls need `X-Requested-With: XMLHttpRequest` (curl too), or they get `403 CSRF_CHECK_FAILED`
- Backend IP change (nginx must resolve at request time): remove the backend, start
  `docker run -d --rm --name mk-ipthief --network mk-verify_frontend-backend --ip <old ip> alpine sleep 120`,
  start the backend again, then `/api/health` through nginx must still answer 200
- Persistence: write a row and a file in `/data/attachments`, then `down`/`up` and `--force-recreate`

## Gotchas

- `pkill -f <pattern>` can match the shell running the command itself (exit 144). Kill by PID from `pgrep`
- The user's own dev servers may hold 5080/5173: use 5199/5191 for verification
- Vite listens on `localhost` (IPv6 here), not 127.0.0.1: point Playwright at `http://localhost:5191`
- Stop servers with `ps -eo pid,args | grep "[M]arketingKanban.Api.dll"` (the `[M]` keeps grep and your own shell out of the match), then kill those PIDs
