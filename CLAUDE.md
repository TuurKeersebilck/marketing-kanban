# CLAUDE.md

Guidance for Claude Code in this repository.

## Read first

Project docs live in the Obsidian vault, not in this repo, under `Projects/MarketingKanban/` (on the Pi: `/home/tuurk/ObsidianVaults/Obsidian/`; on other machines the vault is wherever Syncthing puts it, ask if you can't find it). If the vault isn't available, say so instead of guessing at the rules in it.

- `ai-context.md`: critical patterns and pitfalls. Read it at the start of every session
- `MarketingKanban.md` (stack, phases, deployment, gotchas), `business-rules.md` (every domain rule), `security.md`
- `feature-checklist.md` before every PR, `testing-plan.md` when writing tests, `technical-debt.md` for known tradeoffs
- Project memory: `memory/MEMORY.md` (tripwires for mistakes we already made once)

Requirements, decisions and scope are agreed in those docs. Don't add features outside the current issue, and don't add anything from the out-of-scope list in `MarketingKanban.md`.

## Commands

```bash
# backend (from backend/)
dotnet build
dotnet test                                    # needs Docker (Testcontainers Postgres)
dotnet run --project src/MarketingKanban.Api   # http://localhost:5080, needs src/MarketingKanban.Api/.env
dotnet tool restore
dotnet ef migrations add <Name> -p src/MarketingKanban.Infrastructure -s src/MarketingKanban.Api -o Persistence/Migrations

# frontend (from frontend/)
npm run dev        # http://localhost:5173, proxies /api to :5080
npm run build      # vue-tsc type check, then vite build
npm test

# whole stack
docker compose up -d --build
```

`dotnet` lives in `~/.dotnet`: in non-interactive shells prefix `PATH=$PATH:~/.dotnet DOTNET_ROOT=~/.dotnet`.

## Architecture (short)

- `backend/src`: `Domain` (entities, rules, `DomainException` types; no EF) → `Application` (services, DTOs, permission checks) → `Infrastructure` (EF Core, email, storage, workers) → `Api` (thin controllers, middleware)
- Errors: throw a `DomainException` subclass with a stable SCREAMING_SNAKE_CASE code; the middleware returns `{ code, message, errors? }`
- The caller comes from `ICurrentUser` / `CurrentUserId`, never from a request body
- Endpoints check permissions, never role names. Every endpoint has an explicit `[Authorize]` or `[AllowAnonymous]` and an entry in `AuthorizationContractTests`
- `frontend/src`: views call services in `src/services/` (one Axios instance in `api.ts`), use `useApiCall` for loading and errors, shadcn-vue components in `components/ui` (generated, edit with care)

## Working conventions

### Branching and PRs
- Branch from `staging` before editing anything: `feat/<name>`, `fix/<name>`, `docs/<name>`. Never commit to `staging` or `main` directly
- One issue per branch and PR, PR into `staging` with `Closes #N` (`staging` is the default branch)
- While working, run the tests that belong to the change, not everything: `dotnet test --filter "FullyQualifiedName~Tests.Invites."`, `npx vitest run src/components/tickets`. Something everything uses (a base class, `DependencyInjection`, middleware, a migration, a package, the test setup) belongs to everything: run that whole suite
- Before opening a PR: build, those tests, the `verify` skill for anything user-visible, the feature checklist, vault docs updated. Say in the PR body which tests ran locally
- GitHub runs all tests and builds both images on every PR. That is the check: a red or unfinished run is never merged, also not when the failing test seems to have nothing to do with the change
- After touching packages: `dotnet list package --vulnerable --include-transitive` and `npm audit`; a cached local restore hides what a fresh CI restore would fail on
- After opening: run the `code-review` skill, fix or argue each finding, post the outcome as a PR comment. Merge only when Tuur asks and CI is green
- Merge commits (not squash), like TimeManagement
- No `Co-Authored-By` trailers and no Claude/Anthropic footer in commits or PRs

### Critical thinking
- If an approach has clear downsides (security, performance, architecture, scope creep), say so before implementing
- If a request is ambiguous or has real tradeoffs, ask one focused question instead of guessing
- Verify claims with a concrete check (a test, a run, a reproduction) before calling something fixed or safe; say what was not verified

### Security and secrets
- Never commit `.env` files or secrets. Only `.env.template` / `.env.example` with key names
- Real values live in Vaultwarden

### Libraries
- Look up current docs (Context7) before writing code against a library API. Tailwind 4, shadcn-vue, EF Core 10 and Vue Router 5 changed a lot from older versions
- New shadcn-vue components: find them with the `shadcn` MCP server (`.mcp.json`, pinned to one shadcn-vue version, bump it on purpose) and run the add command it gives from `frontend/`

### Writing
- English everywhere (UI, emails, code, docs)
- Never use the em dash character in code, comments, docs or UI text
