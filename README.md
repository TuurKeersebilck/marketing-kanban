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

The images are private (as is this repository): log the server in once with `docker login ghcr.io` and a token that only has `read:packages`.

Data lives in two named volumes, `db_data` (Postgres) and `attachments` (uploaded files). Both survive restarts and image updates; back them up.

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
