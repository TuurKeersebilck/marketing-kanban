# Marketing Kanban

A lightweight, self-hosted Kanban task manager for marketing teams: multiple boards, assignees and swimlanes, a backlog, email notifications, recurring tasks and reminders.

Work is tracked in GitHub issues, grouped by phase milestones.

## Run with Docker

```bash
cp .env.example .env        # set POSTGRES_PASSWORD (and FRONTEND_PORT if 8091 is taken)
docker compose up -d --build
```

The app is served on `http://127.0.0.1:${FRONTEND_PORT}`. Put the host's reverse proxy (nginx, Caddy) in front of that port for the public domain, see [behind your reverse proxy](#behind-your-reverse-proxy).

On a server, copy only `docker-compose.yml` and a filled-in `.env`: the builds live in `docker-compose.override.yml`, which stays behind, and the server runs the published images. Every merge into `main` with green tests publishes a new `:latest`; update the server (only there: in a checkout the override is loaded too, and this would replace your local build with the published one) with the commands below, after [a backup](#back-up-and-go-back):

```bash
docker compose pull && docker compose up -d   # database migrations run when the backend starts
```

The images are public on GHCR, so the server needs no registry login.

Data lives in two named volumes, `db_data` (Postgres) and `attachments` (uploaded files). Both survive restarts and image updates.

## Back up and go back

Back up regularly, and before every update. The database and the files belong together, so stop the app while you copy them. In the folder with `docker-compose.yml`:

```bash
B=backups/$(date +%F-%H%M); mkdir -p "$B" && chmod 700 "$B"
docker compose stop frontend backend
docker compose exec -T db sh -c 'pg_dump -Fc -U "$POSTGRES_USER" "$POSTGRES_DB"' < /dev/null > "$B/db.dump" \
  && docker compose cp backend:/data/attachments - > "$B/attachments.tar" \
  && docker compose exec -T db pg_restore --list < "$B/db.dump" > /dev/null \
  && echo "Backup is fine: $B"
docker compose start backend frontend
```

Without "Backup is fine" there is no backup. Keep a copy on another machine, with your `.env`. Treat it like the app itself: everything people wrote and uploaded is in there.

**A backup also has the people you erased since** (Settings → Users → Erase personal data). Throw old backups away after a fixed time, and until then keep a note of who you erased: after putting a backup back, erase them again. Versions before 0.14.0 can't do that, so after going back to one of those, do it as soon as you have updated again.

**Going back to an earlier version** always takes the backup from before the update: an older version can't work with a database that a newer one has changed. What people did since that backup is lost, so make a backup of now first if you may still need it.

1. In `docker-compose.yml`, replace `:latest` by the version you had, like `:0.12.0`, for both the backend and the frontend. The profile menu in the app shows the version. Skip this step to only put back a backup of the version you run
2. Put the backup back, with its folder in the first line. When a step fails, the ones after it don't run, and nothing is removed before the backup turns out to be readable:

```bash
B=backups/2026-12-27-0900
tar tf "$B/attachments.tar" > /dev/null \
  && docker compose exec -T db pg_restore --list < "$B/db.dump" > /dev/null \
  && docker compose stop frontend backend \
  && docker compose exec -T db sh -c 'dropdb --force -U "$POSTGRES_USER" "$POSTGRES_DB" && createdb -U "$POSTGRES_USER" "$POSTGRES_DB"' < /dev/null \
  && docker compose exec -T db sh -c 'pg_restore --exit-on-error -U "$POSTGRES_USER" -d "$POSTGRES_DB"' < "$B/db.dump" \
  && docker compose cp - backend:/data < "$B/attachments.tar" \
  && docker compose up -d
```

3. To update again later, first put `:latest` back in `docker-compose.yml`: until then, `docker compose pull` stays on that version

On a new server, start the app there once with your `.env`, then do the same.

## Behind your reverse proxy

Sign-in attempts are limited per visitor, so the app has to know each visitor's own address. Every proxy adds the address it saw to `X-Forwarded-For`, and `TRUSTED_PROXY_HOPS` says how many proxies there are:

| In front of the app | `TRUSTED_PROXY_HOPS` |
|---|---|
| Your reverse proxy (nginx, Caddy) | `2`, the default: yours and the app's own nginx |
| Cloudflare or another CDN, then your reverse proxy | `3` |

Too high is unsafe: visitors can then make up an address and try passwords without a limit. Too low means that visitors share a limit and may see "Too many attempts" for no reason.

With nginx, pass these headers on (`map` goes outside `server`):

```nginx
map $http_upgrade $connection_upgrade { default upgrade; '' close; }

location / {
    proxy_pass http://127.0.0.1:8091;
    proxy_http_version 1.1;
    proxy_set_header Host $host;
    proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
    proxy_set_header X-Forwarded-Proto https;
    proxy_set_header Upgrade $http_upgrade;
    proxy_set_header Connection $connection_upgrade;
    client_max_body_size 26m;
    proxy_read_timeout 1h;
}

# The address of someone's calendar feed is the key to it: keep it out of the logs.
location /api/calendar/feed/ {
    access_log off;
    error_log /dev/null;
    proxy_pass http://127.0.0.1:8091;
    proxy_set_header Host $host;
    proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
    proxy_set_header X-Forwarded-Proto https;
}
```

Caddy passes the headers on by itself. It does write the address of a calendar feed in its log, at least when the app can't be reached. Leave it out with this at the top of the Caddyfile (if you already have a `log` with an `output` of its own, add the `format` there too):

```caddy
{
	log {
		format filter {
			wrap json
			request>uri regexp ^/api/calendar/feed/.* /api/calendar/feed/hidden
		}
	}
}
```

Behind a CDN Caddy also needs [`trusted_proxies`](https://caddyserver.com/docs/caddyfile/options#trusted-proxies), or it leaves out the visitor's address. With a CDN, also make sure that nobody can reach your server around it (allow only the CDN's addresses in the firewall): whoever does has one proxy less in front, and can make up an address.

**Check it** from your own computer, with your app's address in the last line. These are eleven wrong sign-ins that each claim to come from somewhere else:

```bash
for i in $(seq 1 11); do curl -s -o /dev/null -w "%{http_code} " \
  -H 'Content-Type: application/json' -H 'X-Requested-With: XMLHttpRequest' -H "X-Forwarded-For: 203.0.113.$i" \
  -d "{\"email\":\"nobody$i@example.test\",\"password\":\"wrong-password\"}" \
  https://kanban.example.com/api/auth/login; done
```

Ten times `401` and then `429` is right. Eleven times `401` means that the number is too high. Afterwards you can't sign in from there for a minute.

## Choose how people sign in

The app is invite-only: nobody can register by themselves. Invited people sign in with:

| | Set in `.env` | For |
|---|---|---|
| **Email and password** | nothing, always there | everyone |
| **Google**, next to it | `GOOGLE_CLIENT_ID` and `GOOGLE_CLIENT_SECRET` | whoever prefers "Continue with Google". You choose at Google whether that is only your own organization, or also people from outside |

You can add or remove Google later. **[Set up Google sign-in, step by step](docs/google-sign-in.md)**: creating the client at Google, the first admin, accounts that already have a password, and what to do when it doesn't work.

The first Workspace Admin comes from `ADMIN_EMAIL` and `ADMIN_PASSWORD` when the database has no users. With Google set up you can leave the password out: that address then gets a link to connect its Google account (so email has to work).

## Privacy notice and terms

Whoever runs an installation is responsible for the data in it, and for telling people how it is handled. The people who make this project have no access to your installation and get no data from it.

A Workspace Admin can write or paste a privacy notice and terms of use in **Settings → Workspace → General**. Each gets a page that anyone can read (`/privacy` and `/terms`), linked where people sign in or accept an invitation. **[An example privacy notice to fill in](docs/privacy-notice.md)** lists what the app keeps, for how long, and who else can receive it. It is a starting point, not legal advice.

When someone who left asks to be removed, a Workspace Admin disables them in **Settings → Users** and then chooses **Erase personal data**. Their name becomes "Deleted user" and what is only about them goes; the tickets, comments and files they made stay. Names that people typed themselves, server logs and backups are up to you.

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

## Licences

The app has the [MIT licence](LICENSE). The images also contain the work of others, each with its own licence:

- **Frontend:** `<APP_URL>/licences.txt`, linked at the bottom of Help
- **Backend:** `docker compose exec backend cat licences.txt`

The build makes both lists, so they are about exactly what is in that image. It fails when a package has no licence, or one that isn't on our short list (`frontend/licences.ts`, `backend/tools/MarketingKanban.Licences`).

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
