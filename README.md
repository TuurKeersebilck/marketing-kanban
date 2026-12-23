# Marketing Kanban

A lightweight, self-hosted Kanban task manager for marketing teams: multiple boards, assignees and swimlanes, a backlog, email notifications, recurring tasks and reminders.

Work is tracked in GitHub issues, grouped by phase milestones.

## Run with Docker

```bash
cp .env.example .env        # set POSTGRES_PASSWORD (and FRONTEND_PORT if 8091 is taken)
docker compose up -d --build
```

The app is served on `http://127.0.0.1:${FRONTEND_PORT}`. Put the host's reverse proxy (nginx, Caddy) in front of that port for the public domain.

On a server, copy only `docker-compose.yml` and a filled-in `.env`: the builds live in `docker-compose.override.yml`, which stays behind, and the server runs the published images. Every merge into `main` with green tests publishes a new `:latest`; update the server (only there: in a checkout the override is loaded too, and this would replace your local build with the published one) with:

```bash
docker compose pull && docker compose up -d   # database migrations run when the backend starts
```

The images are public on GHCR, so the server needs no registry login.

Data lives in two named volumes, `db_data` (Postgres) and `attachments` (uploaded files). Both survive restarts and image updates; back them up.

## Choose how people sign in

The app is invite-only: nobody can register by themselves. How invited people sign in is up to you:

| | Set in `.env` | People use |
|---|---|---|
| **Passwords** (default) | nothing | their email address and a password |
| **Google** | `GOOGLE_CLIENT_ID` and `GOOGLE_CLIENT_SECRET` | only "Continue with Google", no passwords |

It is one or the other for the whole installation, and you can switch later in both directions. **[Set up Google sign-in, step by step](docs/google-sign-in.md)**: creating the client at Google, the first admin, moving existing accounts, and what to do when it doesn't work.

The first Workspace Admin comes from `ADMIN_EMAIL` when the database has no users: with `ADMIN_PASSWORD`, or with Google through a link sent to that address (so email has to work).

## AI assistants (MCP)

People can connect Claude, or another assistant that supports the Model Context Protocol, to their own account. There is nothing to configure on the server:

1. A workspace admin switches it on in **Settings → Workspace → AI assistants** (off by default)
2. Everyone finds the address (`<APP_URL>/api/mcp`) and their connections in **Settings → AI assistants**

What the server does need:

- `APP_URL` is the public address, over HTTPS. The sign-in (OAuth) uses it
- Assistants that run online (claude.ai) call the app from the internet, so an app reachable only on a private network works just with assistants on that network, such as Claude Code
- The reverse proxy passes every path to the app, `/.well-known/oauth-*` included, and bot protection in front of it (Cloudflare and the like) doesn't block `/api/mcp`, `/api/oauth/*` or those paths

With changes allowed, an assistant can also send a problem with the app or a wish for it. Workspace admins read those in **Settings → Workspace → Feedback**; nothing leaves the app.

When a connection fails: the user sees the reason under **Settings → AI assistants**, and `docker compose logs backend | grep "MCP:"` shows every connect, refusal and tool call with the reason. Tokens and ticket text are never logged.

## Demo data

For a **test** installation: 4 people, 3 boards and 20 tickets with due dates around today. It stops without changing anything when a board with prefix `SOC`, `WEB` or `EVT` already exists. In the folder with `docker-compose.yml`:

```bash
curl -fsSLO https://raw.githubusercontent.com/TuurKeersebilck/marketing-kanban/main/scripts/demo-seed.sql
docker compose exec -T db sh -c 'psql -q -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" "$POSTGRES_DB"' < demo-seed.sql
```

`scripts/demo-remove.sql` takes it out again the same way, with everything added to those boards since. The demo people can't sign in and get no email.

## Develop

```bash
# backend (needs a Postgres; copy src/MarketingKanban.Api/.env.template to .env)
cd backend && dotnet run --project src/MarketingKanban.Api    # http://localhost:5080

# frontend (proxies /api to the backend)
cd frontend && npm install && npm run dev                      # http://localhost:5173
```

## Test

```bash
cd backend && dotnet test     # needs Docker: Testcontainers starts Postgres
cd frontend && npm test
```

CI runs both suites, a frontend type check and build, and a Docker image build on every pull request to `staging` and `main`. Pushing to `main` publishes images to GHCR.
