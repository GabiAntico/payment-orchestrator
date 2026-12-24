# AGENTS.md

Instructions for AI agents and contributors working on this repository.
What the system does is in [`docs/PRODUCT.md`](docs/PRODUCT.md); the reasoning behind every rule is in [`docs/DECISIONS.md`](docs/DECISIONS.md) (referenced as `D-XXX`).

## Project

A small **payment orchestrator** written in .NET: merchants integrate one API, and each payment is routed among simulated processors, with safe failover, signed webhooks and reconciliation of settlement files (D-001). It is a portfolio project: the code must look like professional, production-minded work, and every design choice must be explainable.

## Golden rules

1. **English everywhere**: code, comments, commits, branches, PRs, docs (D-008).
2. **Never commit or push directly to `main` or `develop`**. Work on a branch and open a PR (D-003).
3. **Money is `long` minor units plus an ISO 4217 currency**. Never `double`, `float` or `decimal` amounts in the domain (see `docs/PRODUCT.md`).
4. **No card data, no secrets** in code, logs, fixtures, issues or PRs. The repository is public (D-009). Test values must not look like real secrets either (`sk_live_…`): GitHub push protection rejects them.
5. **Every query is scoped to a merchant**. A merchant must never see another merchant's data.
6. **Business rules live in `Domain`** and are covered by unit tests. Controllers stay thin.
7. **Never bump versions, edit `CHANGELOG.md` or create tags by hand**: release-please owns them (D-006).
8. **Use the owner's personal GitHub identity** (`GabiAntico`, noreply email). Check `git config user.email` and `gh auth status` before committing or using `gh`.
9. **No AI attribution**: commits, PRs, issues, comments and docs never carry a `Co-Authored-By` trailer for an AI tool or a line such as "Generated with" an AI tool. The owner is the only author. The AI review posts as the owner's own GitHub App, by design (D-007, D-053).
10. **Record new architecture or technology decisions** in `docs/DECISIONS.md`, and product rule changes in `docs/PRODUCT.md`, in the same PR.
11. **Every model change ships with a migration for every database provider**, created with `scripts/add-migration.sh` (D-014). Never edit an applied migration; add a new one.

## Repository layout

```
.
├── src/
│   ├── PaymentOrchestrator.Domain/          # entities, value objects, business rules (no dependencies)
│   ├── PaymentOrchestrator.Application/     # use cases and the interfaces they need (depends on Domain)
│   ├── PaymentOrchestrator.Infrastructure/  # EF Core, Dapper, processors, background jobs (implements Application)
│   ├── PaymentOrchestrator.Api/             # ASP.NET Core host: controllers, middleware, composition root
│   └── PaymentOrchestrator.Web/             # Blazor merchant panel, a client of the API over HTTP (D-039)
├── tests/
│   ├── PaymentOrchestrator.UnitTests/       # domain and application rules, architecture tests
│   └── PaymentOrchestrator.IntegrationTests/ # the real API through WebApplicationFactory (+ SQL Server via Testcontainers); the panel against it
├── scripts/
│   ├── check-in-docker.sh    # CI checks inside the .NET SDK container (D-013)
│   └── add-migration.sh      # adds an EF Core migration for every provider (D-014)
├── docs/
│   ├── PRODUCT.md            # what the system does: lifecycle, routing, failover, reconciliation
│   └── DECISIONS.md          # decision log
├── .agents/skills/           # agent skills shared by every tool (incremental-handoff)
├── .github/workflows/        # ci.yml (PR checks), ai-review.yml, release.yml (release-please)
├── .config/dotnet-tools.json # local .NET tools (dotnet-ef)
├── compose.yaml              # local environment: SQL Server + API + panel (D-015, D-039); secrets in .env (see .env.example)
├── Directory.Build.props     # settings shared by every project; version managed by release-please
├── Directory.Packages.props  # central NuGet package versions
└── global.json               # pinned .NET SDK
```

## Commands

Run from the repository root (.NET SDK pinned in `global.json`):

| Command                               | Purpose                                   |
| ------------------------------------- | ----------------------------------------- |
| `dotnet restore`                      | Restore packages                          |
| `dotnet build`                        | Build the solution                        |
| `dotnet test`                         | Unit and integration tests (needs Docker) |
| `dotnet format`                       | Format the code                           |
| `dotnet format --verify-no-changes`   | Check formatting, as CI does              |
| `dotnet run --project src/PaymentOrchestrator.Api` | Run the API (docs at `/scalar`, health at `/health` and `/health/ready`); needs a connection string, see below |
| `dotnet run --project src/PaymentOrchestrator.Web` | Run the panel at `http://localhost:8081`; it calls the API at `PanelApi:BaseUrl` (D-039) |
| `scripts/check-in-docker.sh`          | All CI checks inside the .NET SDK container (D-013) |
| `scripts/add-migration.sh <Name>`     | Add a migration (PascalCase name) for SQL Server and PostgreSQL (D-014) |
| `docker compose up --build`           | Run SQL Server and the API in containers, at `http://localhost:8080`, and the panel at `http://localhost:8081` (D-015, D-039); needs `.env` |
| `docker compose down`                 | Stop them (`-v` also deletes the database volume) |

The API reads its database settings at startup and fails fast if they are missing:

- `Database:Provider`: `SqlServer` (default, in `appsettings.json`) or `Postgres`.
- `Database:MigrateOnStartup`: `true` applies pending migrations at startup (off by default; on in Docker Compose and tests).
- `RateLimiting:Merchant` and `RateLimiting:Anonymous`: `PermitLimit` calls per `WindowSeconds` (D-017).
- `PanelTokens:SigningKey`: the key that signs the panel's tokens, the base64 of at least 32 random bytes (D-037). A secret: deployed, in the `PanelTokens__SigningKey` environment variable. Required outside Development; in Development, when it is missing, a key is made at startup and tokens end with the process.
- `ConnectionStrings:PaymentOrchestrator`: never in `appsettings*.json`. Locally, in User Secrets: `dotnet user-secrets set ConnectionStrings:PaymentOrchestrator "<connection string>" --project src/PaymentOrchestrator.Api`; deployed, in the `ConnectionStrings__PaymentOrchestrator` environment variable.

The panel reads `PanelApi:BaseUrl` (the API's root URL, absolute) and `PanelApi:PageSize` (payments per page, 1 to 100), and fails fast if they are invalid (D-039).

**Before opening a PR**, all of these must pass: `dotnet format --verify-no-changes && dotnet build -c Release && dotnet test -c Release`, or `scripts/check-in-docker.sh` where the host cannot run test binaries (D-013).

## Working in small increments (D-010)

Any work that takes more than one step or one PR follows [`.agents/skills/incremental-handoff/SKILL.md`](.agents/skills/incremental-handoff/SKILL.md). Read it before starting. In short:

- Split the work into small PRs with one purpose each, and each PR into small verified commits, pushed as you go.
- The handoff lives on GitHub, never in the repository: a `plan` issue when the work needs two or more PRs, and a `<!-- handoff -->` comment on the draft PR, edited in place.
- **Before starting any work, check for open handoffs**: `gh issue list --label plan --state open` and `gh pr list --state open --draft`.
- PRs stay in draft while work is in progress (the AI review skips drafts) and are marked ready for review once complete.

## Git workflow (D-003, D-004)

### Branches

| Branch                              | Created from | PR into   | Merge method |
| ----------------------------------- | ------------ | --------- | ------------ |
| `feature/<kebab-name>`              | `develop`    | `develop` | Squash       |
| `fix/<kebab-name>`                  | `develop`    | `develop` | Squash       |
| `refactor/<kebab-name>`             | `develop`    | `develop` | Squash       |
| `docs/<kebab-name>`                 | `develop`    | `develop` | Squash       |
| `hotfix/<kebab-name>`               | `main`       | `main`    | Merge commit |
| `develop` (release promotion)       | —            | `main`    | Merge commit |
| `main` (back-merge after a release) | —            | `develop` | Merge commit |

- `develop` is the default branch. Rulesets on `main` and `develop` require a PR, passing CI checks and resolved conversations, and enforce the merge methods above.
- Names: lowercase kebab-case after the prefix (`feature/payment-state-machine`).
- Delete work branches after merging; never reuse a squash-merged branch.
- **Never squash** anything that goes into `main` or back into `develop`.

### Commits and PR titles

[Conventional Commits](https://www.conventionalcommits.org/): `type(scope): description`, imperative mood, lowercase, no trailing period.

- Types: `feat`, `fix`, `refactor`, `docs`, `test`, `style`, `perf`, `build`, `ci`, `chore`, `revert`.
- Branch ↔ type: `feature/` → `feat`, `fix/` and `hotfix/` → `fix`, `refactor/` → `refactor`, `docs/` → `docs`. Tooling changes (`ci`, `build`, `chore`, `test`) go on a `feature/` branch with the matching type.
- Breaking changes: `feat!: …` or a `BREAKING CHANGE:` footer.
- Common scopes: `api`, `domain`, `payments`, `routing`, `webhooks`, `reconciliation`, `web`, `db`, `ci`, `deps`.
- **The PR title must also be a Conventional Commit**: it becomes the squashed commit message and feeds the CHANGELOG. CI checks it.

### AI review (D-007)

- Every PR is reviewed by Claude, posting as `gabrielantico-reviewer[bot]`. It runs when the PR is opened, reopened or marked ready for review.
- To request a new review after pushing changes, add the `ai-review` label.
- The review is advisory, but its comments are conversations that must be resolved before merging. **Reply to each one before resolving it**: `Fixed in <sha>`, or why the code stays as is.

### Releases (D-006)

1. PR `develop` → `main` (merge commit).
2. release-please opens a `chore(main): release X.Y.Z` PR. Review it and merge it: that creates the tag and the GitHub Release.
3. Merge the automatic back-merge PR `main` → `develop` with a merge commit.
