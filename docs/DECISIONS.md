# Decisions

Architecture, technology and process decisions, with the reasoning behind them. Referenced across the repository as `D-XXX`. New decisions are appended; superseded ones stay, marked as such.

## D-001 — Product: a payment orchestrator with reconciliation

- **Status:** Accepted · 2026-12-13
- **Decision:** the project is a small **payment orchestrator**: one API for merchants that routes each payment among several simulated processors, fails over safely and reconciles the processors' settlement files. The rules are in [`PRODUCT.md`](PRODUCT.md).
- **Reason:** the project is a portfolio piece for fintech roles in payment processing and orchestration. Orchestration adds real engineering problems on top of a plain gateway (routing, failover without double charges, circuit breakers, reconciliation) while staying small enough to finish in a few weeks.
- **Rejected alternatives:**
  - A plain single-processor gateway: covers idempotency and states, but nothing distinctive.
  - Payment links with a hosted checkout: very demoable, but more product than engineering.
  - Booking deposits (authorize on booking, capture on attendance): a clear story, but adds a non-payment domain.

## D-002 — Technology stack

- **Status:** Accepted · 2026-12-13

| Area              | Choice                                                                                       | Why                                                                                                           |
| ----------------- | -------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------- |
| Runtime           | .NET 11, C#, `Nullable` on, warnings as errors                                                | Current release; pinned in `global.json`.                                                                     |
| API               | ASP.NET Core Web API with controllers, all `async`, `/api/v1`, `ProblemDetails` for errors    | The most common style in enterprise .NET codebases.                                                           |
| Architecture      | Light Clean Architecture: `Domain`, `Application`, `Infrastructure`, `Api`, `Web` + tests      | Business rules testable without a database or web host. No MediatR or AutoMapper (commercial licenses since 2025): plain services and manual mapping. |
| Data access       | EF Core + LINQ with migrations; Dapper for read-only reports                                  | EF Core for the write model, Dapper where hand-written SQL is clearer and faster.                             |
| Database          | SQL Server 2025 (Docker) for development, tests and CI; PostgreSQL (Neon) for the public demo | The hosting platform has no SQL Server. The provider is chosen by configuration, with one migrations set per provider. |
| Concurrency       | Optimistic concurrency with an app-managed `Version` column                                    | Portable: `rowversion` is SQL Server only and `xmin` is PostgreSQL only.                                      |
| Validation        | FluentValidation                                                                              |                                                                                                               |
| Frontend          | Blazor Web App, Interactive Server, calling the API through a typed `HttpClient`              | Keeps the JWT on the server.                                                                                  |
| API docs          | `Microsoft.AspNetCore.OpenApi` + Scalar                                                       | Swashbuckle is no longer in the template since .NET 9.                                                        |
| Tests             | xUnit v3 + Shouldly; integration tests with `WebApplicationFactory` + Testcontainers (SQL Server) | Real database instead of the in-memory provider. FluentAssertions is commercial since v8.                     |
| Deploy            | Docker images on Render: API and Web as two services                                         | Free tier; Render has no native .NET runtime.                                                                 |

## D-003 — Branching: Git flow with release-please

- **Status:** Accepted · 2026-12-13
- **Decision:**
  - **Long-lived branches:** `main` (released code) and `develop` (integration, the default branch).
  - **Work branches** from `develop`, **squash-merged** back through a PR: `feature/**`, `fix/**`, `refactor/**`, `docs/**`.
  - **Release:** PR `develop` → `main` with a **merge commit**; release-please then opens its release PR (D-006); after the release, a back-merge PR `main` → `develop` (merge commit) is opened automatically.
  - **Hotfix:** `hotfix/**` from `main`, PR into `main` (merge commit), then the same back-merge.
  - No direct commits to `main` or `develop`: rulesets require a PR, passing checks and resolved conversations.
- **Reason:** shows a team workflow on a solo project. release-please's release PR replaces Git flow's `release/**` branches, which would mean two PRs per release.
- **Bootstrap exception:** the very first commit was pushed directly to `main` and `develop`, before the rulesets existed.

## D-004 — Conventional Commits

- **Status:** Accepted · 2026-12-13
- **Decision:** commit messages and PR titles follow [Conventional Commits](https://www.conventionalcommits.org/). Because work PRs are squash-merged, the **PR title** becomes the commit on `develop`, so CI lints the PR title.
- **Types:** `feat`, `fix`, `refactor`, `docs`, `test`, `style`, `perf`, `build`, `ci`, `chore`, `revert`.

## D-005 — Continuous integration

- **Status:** Accepted · 2026-12-13
- **Decision:** GitHub Actions runs on every PR into `develop` and `main`: PR title lint, `dotnet format --verify-no-changes`, build in Release, and all tests (integration tests use Testcontainers; GitHub's Ubuntu runners have Docker). Both checks are required by the rulesets.
- **No local git hooks for now:** CI is the gate. A pre-commit `dotnet format` hook (Husky.Net) can be added later if formatting failures become frequent.

## D-006 — Releases with release-please

- **Status:** Accepted · 2026-12-13
- **Decision:** on every push to `main`, release-please opens or updates a `chore(main): release X.Y.Z` PR with the SemVer bump and `CHANGELOG.md` computed from Conventional Commits. Merging it creates the `vX.Y.Z` tag and the GitHub Release.
- **Configuration:** release type `simple` (`version.txt`), plus `Directory.Build.props` as an extra file, so the assemblies carry the release version. `bump-minor-pre-major`: while below 1.0.0, a breaking change bumps the minor version. The first release is 0.1.0 (`initial-version`), and release-please works on `main` (`target-branch`), not on the default branch, `develop`.
- **Rule:** never bump versions, edit `CHANGELOG.md` or create tags by hand.
- **Token:** PRs opened with the default `GITHUB_TOKEN` do not trigger other workflows, so CI would not run on the release and back-merge PRs. A fine-grained PAT stored as `RELEASE_TOKEN` solves it; the workflow falls back to `GITHUB_TOKEN` without it.

## D-007 — AI review of pull requests

- **Status:** Accepted · 2026-12-13
- **Decision:** every PR is reviewed by Claude (`anthropics/claude-code-action`), posting as the owner's GitHub App **`gabrielantico-reviewer`**, the same setup as the owner's portfolio repository.
- **How it works** (`.github/workflows/ai-review.yml`): runs when a PR is opened, reopened or marked ready for review; the `ai-review` label requests a new review. It skips drafts, forks, release-please PRs and back-merges. It can only read the repository and comment.
- **Rules:** the review is advisory, not a required check (an expired token never blocks merging). Its comments are conversations that must be resolved, and each one gets a reply before it is resolved: `Fixed in <sha>`, or why the code stays as is.
- **Configuration:** variable `REVIEW_APP_CLIENT_ID`; secrets `REVIEW_APP_PRIVATE_KEY` and `CLAUDE_CODE_OAUTH_TOKEN`. The App must be installed on this repository.

## D-008 — English everywhere

- **Status:** Accepted · 2026-12-13
- **Decision:** code, comments, commits, branches, PRs, issues and documentation are written in English.

## D-009 — Public repository, no secrets

- **Status:** Accepted · 2026-12-13
- **Decision:** the repository is public on the owner's personal account (`GabiAntico`), because the code is part of the portfolio. Commits use the GitHub noreply email.
- **Consequences:** never commit secrets. Local secrets live in .NET User Secrets; deployed ones in environment variables; CI ones in GitHub Secrets.

## D-010 — Small PRs in verified increments, with a handoff on GitHub

- **Status:** Accepted · 2026-12-13
- **Decision:** work is split into small PRs with one purpose each, following [`.agents/skills/incremental-handoff/SKILL.md`](../.agents/skills/incremental-handoff/SKILL.md). The plan lives in a GitHub issue labelled `plan`; the state of each PR in a `<!-- handoff -->` comment on it.
- **Reason:** small PRs are easy to review and explain, and any agent or person can resume the work after an interruption.

## D-011 — API documentation is public

- **Status:** Accepted · 2026-12-13
- **Decision:** the OpenAPI document (`/openapi/v1.json`) and the Scalar UI (`/scalar`) are served in every environment, not only in Development.
- **Reason:** this is a demo API: whoever evaluates it should be able to explore and try it from the deployed URL. A real payments API would publish curated documentation separately and keep internal endpoints out of it.

## D-012 — Cross-cutting API conventions

- **Status:** Accepted · 2026-12-13
- **Decision:**
  - **Errors** use RFC 9457 problem details (`application/problem+json`) for every error response: unhandled exceptions (no internal details leaked) and empty error responses such as 404 or 405.
  - **Correlation id:** every request gets an `X-Correlation-Id`, taken from the caller when it is valid (at most 64 characters: letters, digits, `-`, `_`, `.`) or generated. It is returned in the response header, added to every log entry as a logging scope and included in problem details as `correlationId`. The caller's value is validated because it ends up in logs.
  - **Logs:** structured JSON on the console outside Development (hosting platforms collect stdout), with scopes, so the correlation id is a field of every entry. Readable single-line logs in Development.
  - **Health:** `GET /health`, used by the hosting platform to know whether the service is alive. Split into liveness and readiness in D-014.

## D-013 — Test runner and local checks

- **Status:** Accepted · 2026-12-13
- **Decision:**
  - Tests use xUnit v3 on **Microsoft.Testing.Platform** (`global.json` → `test.runner`), the runner `dotnet test` uses natively since .NET 10.
  - Two test projects: `UnitTests` (domain and application rules, plus architecture tests that enforce the layer dependency rule) and `IntegrationTests` (the real API host through `WebApplicationFactory`).
  - `scripts/check-in-docker.sh` runs the CI checks inside the official .NET SDK container. The owner's machine enforces Windows Smart App Control, which blocks freshly built unsigned binaries such as test hosts, so tests run in Linux containers locally, as in CI.

## D-014 — Persistence: one model, one migrations set per provider

- **Status:** Accepted · 2026-12-14
- **Decision:**
  - **One EF Core model** in the abstract `PaymentOrchestratorDbContext`, which the rest of the code depends on. Two empty subclasses, `SqlServerDbContext` and `PostgresDbContext`, exist only so that each provider keeps its own migrations and model snapshot (`Persistence/<Provider>/Migrations`). `Database:Provider` decides which subclass is registered behind the base type.
  - **Every model change ships with a migration for both providers**, added together with `scripts/add-migration.sh <Name>` (the dotnet-ef tool, pinned in `.config/dotnet-tools.json`, run in the .NET SDK container). A unit test fails when either provider's migrations do not match the model.
  - **Fail fast:** a missing connection string or an unknown provider stops the API at startup, with an error that never includes the connection string.
  - **Health:** `GET /health` is liveness and checks nothing (the process answers); `GET /health/ready` is readiness and checks the database. A database outage makes the API not ready, but must not make the hosting platform restart it in a loop.
  - **Integration tests** run against SQL Server 2025 (and, since D-045, PostgreSQL) started with Testcontainers: one container for the whole test assembly (an xUnit v3 assembly fixture), with the schema created by the migrations, as in a deployment. `scripts/check-in-docker.sh` passes the host's Docker socket to the SDK container for this.
- **Reason:** SQL Server is the target engine and PostgreSQL the free hosting option (D-002). Migrations generate provider-specific SQL, so one set cannot serve both; two context types is one of the two approaches the EF Core documentation describes, and it keeps a single model with no extra projects.
- **Rejected alternatives:**
  - One migrations project per provider: the same result with two more projects.
  - The EF Core in-memory provider or SQLite for tests: they accept queries and constraints that SQL Server rejects, so tests would pass on code that fails in production.

## D-015 — Local environment with Docker Compose

- **Status:** Accepted · 2026-12-14
- **Decision:**
  - `compose.yaml` runs SQL Server 2025 and the API in containers: `docker compose up --build`. The SA password comes from a git-ignored `.env` (template: `.env.example`); compose refuses to start without it.
  - The API image (`src/PaymentOrchestrator.Api/Dockerfile`) is multi-stage: restore in its own layer for caching, publish with the SDK, run on the smaller ASP.NET Core runtime image as the non-root `app` user. CI builds it on every PR so it cannot silently break; the deploy will reuse it.
  - **Migrations on startup**, behind `Database:MigrateOnStartup` (off by default): Docker Compose, the integration tests and the demo turn it on. EF Core locks the database while migrating, so instances starting together do not apply a migration twice.
- **Reason:** the owner's machine cannot run freshly built binaries (D-013), and anyone evaluating the project should be able to run it with one command and only Docker installed.
- **Trade-off:** in a production system with several instances and strict change control, migrations would run as a separate deployment step (an EF Core migration bundle or a reviewed SQL script), not inside the application.

## D-016 — Merchant API keys and request validation

- **Status:** Accepted · 2026-12-16
- **Decision:**
  - **Format:** `po_test_` plus 32 random bytes (256 bits) in base64url. The prefix tells people and secret scanners what the string is; `test` because every processor is simulated.
  - **Storage:** only the SHA-256 hash of the key (unique index, used to find the merchant on each request) and a 12-character hint. The key is returned once, at registration, and never logged.
  - **Hash choice:** a fast unsalted hash is enough because the key is random and long: there is no list of likely keys to try, unlike passwords, which need a slow, salted hash (bcrypt, Argon2). A fast hash also keeps the per-request lookup cheap.
  - **Transport:** the `X-Api-Key` header, a dedicated ASP.NET Core authentication scheme. `Authorization: Bearer` stays free for the panel's JWT.
  - **Secure by default:** every controller endpoint requires an authenticated merchant (`MapControllers().RequireAuthorization()`); public ones opt out with `[AllowAnonymous]`. A missing or invalid key gets an empty 401, turned into problem details, with `WWW-Authenticate: ApiKey`.
  - **Open sign-up** (`POST /api/v1/merchants`), so anyone can try the demo. It is rate limited (next PR).
  - **Validation:** FluentValidation validators next to the request contracts, run by one MVC action filter; invalid requests get `400` validation problem details with the correlation id. ASP.NET Core's implicit `[Required]` for non-nullable properties is turned off, so FluentValidation is the only source of rules. The domain still guards its own invariants.
- **Follow-ups:** key rotation (several active keys per merchant), caching the key lookup.

## D-017 — Rate limiting

- **Status:** Accepted · 2026-12-17
- **Decision:** ASP.NET Core's built-in rate limiter, one fixed-window policy applied to every controller endpoint:
  - **Authenticated calls are counted per merchant** (100 per minute by default): one busy merchant cannot use up the capacity of the others.
  - **Anonymous calls are counted per client IP address** (10 per minute by default): registration, and requests with a missing or invalid key. This also slows down anyone guessing keys.
  - Over the limit: `429 Too Many Requests` with `Retry-After` (seconds), as problem details. No queueing: the caller decides when to retry.
  - Health checks and API docs are not limited, so the hosting platform's probes are never rejected.
  - The limiter runs after authentication, so it knows the merchant. Limits come from the `RateLimiting` settings and are validated at startup.
- **Known limits:**
  - Counters live in each instance's memory: with several instances, each one allows the full budget. A shared store (Redis) would be needed then.
  - Behind the hosting platform's proxy, the client IP comes from `X-Forwarded-For`, which the API must be configured to trust (forwarded headers); otherwise every anonymous caller shares the proxy's address. Set up in D-044.

## D-018 — Money and the payment state machine in the domain

- **Status:** Accepted · 2026-12-17
- **Decision:**
  - **`Money`** is an immutable value type: a `long` amount of minor units and a `Currency`. Amounts are never negative. Adding, subtracting or comparing different currencies throws; nothing is converted. Additions are `checked`, so an overflow throws instead of wrapping around.
  - **`Currency`** is an enum whose values are the ISO 4217 numeric codes (`ARS = 32`, `USD = 840`), so the default value 0 is not a currency and is rejected.
  - **The state machine is one transition table** in `Payment` (from each status, the statuses it can move to). Every public method checks the table, and its own rules (expiry, refundable amount), before changing anything, so a rejected action leaves the payment untouched. The unit tests write the expected table out separately and try every action from every status.
  - **Business rule violations** throw `DomainException` with a stable code (`DomainErrorCodes`), which the API will map to error responses. Programming errors (a missing merchant id, a blank token) throw the standard argument exceptions.
  - **Ids** are version 7 GUIDs created by the domain, like merchants (D-016).
- **Reason:** money and payment status are where a payments system cannot be wrong. Keeping them in plain C#, with no framework, makes every rule testable in milliseconds.
- **Rejected alternatives:**
  - `decimal` amounts: exact, but they allow fractions of a cent and every caller must round. Minor units make an invalid amount impossible to represent.
  - A state machine library (Stateless): more indirection than a table of ten statuses needs.

## D-019 — Idempotent payment creation

- **Status:** Accepted · 2026-12-17
- **Decision:**
  - **`Idempotency-Key` header, required** on `POST /api/v1/payments`: 1 to 255 visible ASCII characters without spaces, chosen by the merchant (a UUID or its order id), scoped to the merchant and compared exactly (a binary collation on SQL Server, which otherwise ignores case). ASCII only, so a key is stored byte for byte by every database and two different keys can never become the same one.
  - **The key is a database row.** Its primary key is (merchant, key), so of two concurrent requests with the same key only one can insert it; the other gets a unique constraint violation, which each provider's context turns into one `UniqueConstraintViolationException` (SQL Server errors 2627/2601, PostgreSQL `23505`).
  - **The payment and its key are saved together, before the processor is called**, in one transaction. The key stores a SHA-256 fingerprint of the request (amount, currency, token) and the payment id; it is marked completed when the processor's answer is saved.
  - **A reused key:** a different fingerprint → `422` (`idempotency.key_reused`); not completed yet → `409` (`idempotency.key_in_use`) with `Retry-After`; completed → the same payment, `201`, with `Idempotent-Replayed: true`. The replay returns the payment as it is now, not a stored copy of the first response.
  - **A request that stopped** (a crash, or a failed save after the processor answered) leaves its key unfinished. After 2 minutes the key counts as abandoned: the next retry makes the payment `Unknown` (`processing_interrupted`), because the processor may have charged, completes the key and gets the payment. Two rules keep a slow original request from clashing with that recovery: the orchestrator stops waiting for a processor after 30 seconds (the payment becomes `Unknown`, `processor_timeout`), and a key is completed only if it is still unfinished (its `CompletedAt` is an optimistic concurrency token), so the slower of the two saves nothing and returns the payment as the other left it. A concurrent request that loses the insert race gets `409` and its retry gets the answer.
  - **The payment id is the processor's idempotency key**, so a retry toward the processor cannot charge twice either. Once the processor is called, the request's cancellation is ignored: its answer is always saved. A call that fails without an answer (an exception), or with an answer the code does not recognize, makes the payment `Unknown` (`processor_error`) and completes the key, like a timeout: the processor may have charged.
- **Reason:** a network error after the merchant sent a payment leaves it not knowing whether the customer was charged. A retry must be safe, also when two retries arrive at the same time; only the database can decide that race for every instance of the API.
- **Rejected alternatives:**
  - Storing the first response body and replaying it byte for byte: a second copy of the payment that can disagree with it, and a cache to size and expire. The merchant only needs the payment.
  - A check-then-insert without the unique key, or a lock in memory: two instances, or two threads, can both pass the check.
  - A generic idempotency middleware for every endpoint: it cannot save the key in the same transaction as the payment.
- **Follow-ups:** the status-query job of plan PR 10 resolves `Unknown` payments, safely, because the processor knows the payment id. Expiring keys after some days.

## D-020 — Changing payments: processor first, optimistic concurrency, domain errors as problem details

- **Status:** Accepted · 2026-12-17
- **Decision:**
  - **Capture and void** (`POST /api/v1/payments/{id}/capture` and `/void`) change the payment in memory first, so a broken rule (not Authorized, authorization expired) fails before the processor is called. Then the processor is asked, with the same 30-second limit as authorizations, and **the change is saved only if the processor confirms it**. Otherwise nothing is saved, the payment keeps its status, and the answer is `503` (`processor_unavailable`) with `Retry-After`. A retry is safe even if the processor acted without answering: it receives the payment id and does each operation of a payment once.
  - **Optimistic concurrency on payments:** a `Version` shadow property (not part of the domain), a concurrency token that the unit of work increments on every save of a changed payment. Its UPDATE requires the version that was read, so of two requests changing the same payment at once (a capture and a void) only one saves; the other gets `409` (`concurrency_conflict`). Portable: an integer column on both providers, unlike SQL Server `rowversion` or PostgreSQL `xmin`.
  - **Domain errors as problem details:** one `IExceptionHandler` turns a `DomainException` into problem details with its stable `code`: `409 Conflict` when the rule is about the resource's current state (`payment.invalid_transition`, `payment.authorization_expired`), `422 Unprocessable Entity` for any other broken rule. Controllers stay thin: they never catch domain errors.
- **Reason:** a capture is money moving. The orchestrator must never record a capture the processor did not do, and two requests must never both change one payment.
- **Rejected alternatives:**
  - Pessimistic locking (`SELECT ... FOR UPDATE` / `UPDLOCK`) held during the processor call: it holds a database lock for up to 30 seconds, and the syntax differs per provider.
  - Saving first and calling the processor after: a processor outage would leave a payment recorded as captured that was never captured.
- **Follow-ups:** a capture and a void racing could both reach the processor before one of them loses the save. A real processor accepts only one of them for the same authorization; the simulator accepts both. Reconciliation (plan PR 12) would report such a mismatch.

## D-021 — Refunds

- **Status:** Accepted · 2026-12-17
- **Decision:**
  - **`POST /api/v1/payments/{id}/refunds`** with an amount and its currency, and a required `Idempotency-Key`. Refunds can be partial; together they never exceed the captured amount (the domain's rule, D-018). The answer is `201` with the refund, the payment's new status and its total refunded amount; `GET .../refunds/{refundId}` reads it again.
  - **Same flow as a capture (D-020):** the domain checks the refund first, the processor does it, and it is saved only if the processor confirmed it, in one transaction with the payment's new refunded amount and the idempotency key. Otherwise nothing changes: `503`, safe to retry.
  - **Idempotency without an "in progress" state:** the key is saved with the refund, already completed (`IdempotencyRecord.ForRefund`, with the refund id). A retry with the same key and request gets the same refund (`201`, `Idempotent-Replayed: true`); a different request, or a key already used for a payment, gets `422`.
  - **The merchant's key also goes to the processor**, with the payment id. If the processor refunded but its answer was lost (`503`), the retry with the same key gets the processor's confirmation without a second refund, and only then is the refund saved.
  - **Concurrent refunds** of one payment cannot exceed the captured amount: the payment's version (D-020) lets only one of them save; the other gets `409`, or `422` if it reads the payment after the first one saved.
  - Refunds are a table of their own (`PaymentRefunds`), always loaded with their payment, because the refundable amount depends on them.
- **Reason:** a refund is money going back; a retry, or two refunds at once, must never return more than was collected.
- **Rejected alternative:** saving a pending refund before calling the processor, as payment creation does (D-019). Refunds need no such state: the payment already exists, so nothing is lost if the request dies before saving, and the key sent to the processor makes the retry safe.
- **Follow-ups:** a refund the processor made whose confirmation is never retried by the merchant is not recorded here; reconciliation (plan PR 12) reports it.

## D-022 — Authorization expiry job

- **Status:** Accepted · 2026-12-17
- **Decision:**
  - A `BackgroundService` in the API, `AuthorizationExpiryJob`, marks `Expired` the Authorized payments authorized 7 days ago or more (since D-056, those whose own expiry time has passed). It runs at startup and then on a `PeriodicTimer` (`AuthorizationExpiry:Interval`, 15 minutes by default). It can be turned off (`AuthorizationExpiry:Enabled`).
  - It reads due payments in pages (`BatchSize`, 100 by default; index on `Status, AuthorizationExpiresAt`), with keyset paging on `(AuthorizationExpiresAt, Id)`: each page starts after the last payment read. It expires each one in its own scope and transaction, and checks the payment again before expiring it.
  - **One failure never blocks the rest:** a payment that fails (a deadlock, a timeout) is logged with its id and retried at the next run, and the run goes on. Because of the keyset paging, payments that keep failing can never fill every page and hide the ones behind them.
  - **No processor call:** processors release an expired authorization's funds themselves. The status records what already happened.
  - **Races:** a capture or void that saves first wins. The job's save then hits the payment's version (D-020) and skips that payment. Two API instances running the job at once are safe for the same reason: one of them expires each payment.
  - The job and the API share one clock (`TimeProvider`), so tests move it forward 7 days instead of waiting.
- **Reason:** without the job, an uncaptured authorization would show `Authorized` forever. Merchants and reconciliation would read it as money that can still be collected. The domain already refused a late capture (D-020); this makes the status true too.
- **Rejected alternatives:**
  - A separate worker process: one more deployable for a small job. The code is isolated, so moving it out later is easy.
  - A scheduler library such as Hangfire or Quartz: no need for its storage, dashboard or cron expressions here.
  - Expiring on read: GET would change data, and payments nobody reads would never expire.
- **Follow-ups:** with many instances, a lease (a database lock) would keep a single runner instead of letting them race safely.

## D-023 — Several processors and default routing

- **Status:** Accepted · 2026-12-17
- **Decision:**
  - Three simulated processors are registered as `IPaymentProcessor`: `alpha`, `bravo` and `charlie` (docs/PRODUCT.md). Each one has a **profile**: a stable name, the currencies it accepts, and its fee (basis points plus an optional fixed fee per currency).
  - `ProcessorRouter` knows them all. It rejects invalid or repeated names when it is built.
    - **Route a new payment:** the processors that accept its currency, cheapest first for its amount, ties by name so routing is repeatable. Fees are compared for the actual amount, because a fixed fee weighs on small payments only.
    - **Find by name** the processor a payment was sent to.
  - The payment stores its **processor** (`Payment.RouteTo`, only while Pending). Capture, void and refund always go to that processor, never to today's route: the authorization lives at that processor, and another one does not know it.
  - No processor accepts the currency → the payment is `Failed` (`no_processor_available`) without calling any processor.
  - The payment's processor is no longer configured → capture, void and refund answer `503`, and nothing changes.
  - The migration sets `alpha` on existing payments: they all went to the only processor there was.
  - `GET /api/v1/processors` lists the profiles. Merchants need the names to write routing rules (plan PR 9b).
- **Reason:** choosing the processor per payment is what an orchestrator is for. Storing it on the payment keeps every later operation, and reconciliation, tied to the processor that holds the money.
- **Rejected alternative:** choosing the processor again for every operation. A capture sent to a processor that never authorized the payment fails, or worse, collects a different authorization.
- **Follow-ups:**
  - Per-merchant routing rules (plan PR 9b).
  - Trying the next processor of the route when one is unavailable, and recording each attempt (plan PR 10).

## D-024 — Per-merchant routing rules

- **Status:** Accepted · 2026-12-17
- **Decision:**
  - A merchant's rules are one aggregate, `MerchantRouting`: an ordered list of `RoutingRule` (optional currency, optional inclusive amount range, 1 to 5 processors). The first rule that matches a payment sets its route, in the rule's order. Without a match, the default route applies (D-023).
  - **Stored as one row per merchant,** with the rules as a JSON column (an EF Core complex collection: `nvarchar(max)` on SQL Server, `jsonb` on PostgreSQL). Rules are always read and replaced together, never queried one by one.
  - **`PUT /api/v1/routing-rules` replaces the whole list** in one `UPDATE`. Two concurrent `PUT`s cannot mix their rules:
    - The row's version (D-020) lets one of them win; the other gets `409 concurrency_conflict`.
    - On a merchant's first rules, the primary key does the same.
  - **Validation in two places:**
    - The rule checks itself in the domain: range, currency for a range, processors.
    - `RoutingService` checks against the configured processors that every processor exists and accepts the rule's currency.
    - Both are `422` with a stable code. A typo is caught when the rules are saved, not by a failing payment.
  - **Stale rules never lose a payment:** when a rule's processors are gone or do not accept the payment's currency, they are skipped. If none is left, the default route applies.
  - A routing rule's currency is nullable. The OpenAPI document keeps the shared `Currency` enum free of `null`, so payments still show a required currency (`NonNullableEnumsTransformer`).
- **Reason:** routing rules are how a merchant trades cost for reliability, for example large USD payments to the reliable processor. Replacing them as a whole matches how a merchant edits them (a list in the panel, plan PR 14) and avoids half-applied changes.
- **Rejected alternatives:**
  - A row per rule with `POST`, `PATCH` and `DELETE` per rule. Reordering becomes several requests, and concurrent edits can interleave.
  - Deleting and inserting rows on every `PUT`: two concurrent `PUT`s could both delete, then both insert, leaving a mix of both rule sets.
- **Follow-ups:** the rules are read on every payment; caching them per merchant (invalidated on `PUT`) when the load needs it.

## D-025 — Payment attempts and safe failover

- **Status:** Accepted · 2026-12-17
- **Decision:**
  - Every call to a processor to authorize a payment is a **`PaymentAttempt`**: number, processor, outcome, decline reason, start and end. Attempts are a table of their own (`PaymentAttempts`), loaded with their payment in order, and shown in the API.
  - **The attempt id is the processor's idempotency key.** The payment keeps the latest one as `ProcessorReference` and sends it with every capture, void and refund: it is the id the processor knows the authorization by. The migration sets `ProcessorReference` to the payment id on existing payments, which was their key until now.
  - **Write-ahead:** each attempt is saved before its call. The first is saved with the payment and its idempotency key; each failover saves the previous outcome and the new attempt together. After a crash, the database says which processor was asked and with which id; resolving such payments is plan PR 10c.
  - **Failover only after Unavailable.**
    - The service tries the route in order while processors answer Unavailable.
    - Approved, Declined, Timeout or an error end the route.
    - `Payment.StartAttempt` also refuses a new attempt after any answer but Unavailable, or while one has no answer. A bug in the service cannot charge twice: it fails instead.
  - **A time budget:** a new attempt starts only if a whole processor timeout (30 s) still ends before the idempotency key counts as abandoned (2 minutes, D-019). Otherwise the payment is `Failed`, which is true, because every attempt so far was Unavailable. A failed save between attempts means a retry recovered the payment meanwhile: the retry's answer stands.
  - The simulator has per-processor tokens (`tok_alpha_unavailable`, `tok_alpha_timeout`…) to show failover.
- **Reason:** failover is why merchants use an orchestrator, and failing over at the wrong moment is the classic double charge. The rule lives in the domain, where it cannot be skipped. The attempts show what happened to every payment, as the panel and the processor metrics will need (plan PR 14).
- **Rejected alternatives:**
  - Retrying the same processor after Unavailable: the next processor is likelier to work, and the circuit breaker (plan PR 10b) will handle processors that keep failing.
  - Keeping the payment id as the processor key: two processors would know one payment by the same id, and a status query could not tell the attempts apart.
- **Follow-ups:**
  - Circuit breaker per processor (plan PR 10b).
  - Resolving `Unknown` payments with a status query by `ProcessorReference` (plan PR 10c).

## D-026 — Circuit breaker per processor

- **Status:** Accepted · 2026-12-17
- **Decision:**
  - `ProcessorCircuitBreaker` is a singleton with one circuit per processor, in memory.
    - **Closed:** counts consecutive failures. At `FailureThreshold` (5) the circuit opens.
    - **Open:** the processor is skipped for `OpenDuration` (30 s).
    - **Half-open:** one trial payment is let through. If it answers, the circuit closes; if it fails, the circuit opens for another whole duration.
    - The settings are in the `CircuitBreaker` section and validated on start.
  - **What counts:** Approved and Declined are successes, because the processor answered and a decline is the issuer's decision. Unavailable, timeout and errors are failures.
  - **Where it applies:** only when routing new payments. Skipped processors get no attempt. If every processor of the route is skipped, the payment is `Failed` (`no_processor_available`) without any call, which is true: nothing was charged. Capture, void and refund ignore it, because only the payment's processor can do them.
  - **Leases and generations:** `TryAcquire` returns a lease that carries the circuit's generation, and every state change starts a new generation. Answers and releases count only for the current generation, so only the trial decides a half-open circuit. A slow call that started while the circuit was closed cannot close it after it opened, nor re-open it during a trial.
  - **The trial is never lost:**
    - A trial acquired but not made (a key conflict, or a retry that recovered the payment) is released at once.
    - A trial whose request died frees the circuit after another `OpenDuration`.
  - Written by hand instead of with Polly: about a hundred lines, tested with a fake clock. Polly's pipelines wrap one call, while here the breaker decides which processors a route skips.
  - `GET /api/v1/processors` shows each circuit, for the demo and the metrics panel (plan PR 14). The integration tests turn it off in the shared API, so one test's failures never skip processors in another.
- **Reason:** without it, a processor that is down still costs every payment a failed attempt, and up to a whole timeout when it hangs. Skipping it after a few failures keeps payments fast, and the half-open trial brings it back on its own.
- **Rejected alternatives:**
  - A shared circuit in the database or a cache: every payment would read and write it, and a few instances each learning on their own is enough here.
  - Opening on a failure rate over a time window: consecutive failures are simpler to reason about and to test, and enough for a demo.
- **Follow-ups:** a circuit shared by every instance (Redis) when there are many; failure rates per window when traffic is high.

## D-027 — Resolving Unknown payments with a status query

- **Status:** Accepted · 2026-12-17
- **Decision:**
  - `IPaymentProcessor.GetAuthorizationAsync(authorizationId)` asks the processor what it did with an authorization, by the id it was sent with: the latest attempt's id (`ProcessorReference`, D-025). The answers are `Approved`, `Declined`, `NotFound` (never processed) and `Pending` (still processing).
  - `UnknownPaymentResolutionJob` runs at startup and then every minute, paging through `Unknown` payments last changed at least a minute ago. The paging is like the expiry job's (D-022): keyset, and each payment in its own scope and transaction.
    - **Approved:** `Authorized`. `AuthorizedAt` is when the latest attempt started, because the processor cannot have authorized it earlier, so the 7-day expiry never outlives the processor's.
    - **Declined:** `Declined`, with the reason.
    - **NotFound:** `Failed` (`not_processed`), but only once the attempt started at least 10 minutes ago. Before that, the request may still be on its way, or in a queue at the processor, and a "not found" could turn into a charge.
    - **Pending, an error, a timeout, a processor no longer configured, or an open circuit (D-026):** the payment stays `Unknown`, for the next run.
    - A payment that never had an attempt (the request stopped before routing it) is `Failed` without asking anyone: no processor was asked, so nothing was charged.
  - `Payment.ResolveAsAuthorized` only accepts an `Unknown` payment. The attempts keep what was seen at the time: the timeout stays a timeout.
  - The simulated processors remember what they did with each authorization (in memory at first; in their own records since D-032). `tok_processor_timeout` and `tok_{name}_timeout` time out after authorizing; the new `tok_processor_timeout_not_processed` times out without processing.
- **Reason:** `Unknown` means "the customer may have been charged". Leaving it until reconciliation (the next day's settlement file) blocks the merchant: it can neither capture nor tell the customer. Most processors answer a status query in seconds.
- **Rejected alternatives:**
  - **Retrying the authorization with the same idempotency key:** it would answer the same question, but a processor that never got the first request would then charge, which may not be what the merchant wants minutes later.
  - **An endpoint for the merchant to resolve a payment on demand:** possible later; the job covers every payment without the merchant doing anything.
  - **A new index on `(Status, UpdatedAt)`:** `Unknown` payments are few, and the `(Status, AuthorizedAt)` index already finds them by its first column. An index on `UpdatedAt` would be rewritten by every change to every payment.
- **Limits and follow-ups:**
  - ~~The simulator's memory is lost on restart~~: since D-032 the simulators keep their records in the database, and answer status queries after a restart too.
  - A payment whose processor never answers is asked every minute. When there are many, add a backoff per payment (a next-check time).
  - Both jobs share their paging loop, `BatchJob`, extracted ahead of the webhook delivery job (the third one).

## D-028 — Payment events: a transactional outbox

- **Status:** Accepted · 2026-12-17
- **Decision:**
  - Every change of a payment's status records a `PaymentEvent`, inside the domain. The `Payment` itself adds the event, at the single point every transition goes through, after the fields that go with the change are set (`AuthorizedAt`, `StatusReason`, `RefundedAmount`…). No use case can forget it.
  - The unit of work inserts the new events of every tracked payment in the **same transaction** as the payment's change, then clears them. If the save fails, the events are detached and stay new on the payment, so a later save of the same context cannot insert them alone.
  - An event is a snapshot: `Id` (Guid v7), `Type` (`payment.` + the status in snake_case), `Number`, status, amounts, reason, processor and `OccurredAt`. It is never changed afterwards.
  - **Order:** each payment numbers its events (`Payment.LastEventNumber`, then `PaymentEvent.Number`), with an index on `(PaymentId, Number)`. The number is saved with the payment, whose concurrency check (D-020) lets only one change at a time take the next one.
    - The index is not unique on purpose: two concurrent changes would both take the next number, and a unique index would reject the loser as a duplicate key (a `500`) before its concurrency conflict (a `409`). The concurrency check already rolls the loser back, its event included. The concurrency tests caught this.
    - A timestamp is not enough: two changes can share one, and SQL Server does not order `uniqueidentifier` values by their v7 time. A test caught exactly that.
  - `GET /api/v1/payments/{id}/events` lists them by number, scoped to the merchant.
- **Reason:** webhooks (plan PR 11b) must announce exactly the changes that were saved. Writing the change and then publishing it is a dual write: a crash in between loses the event, and publishing first announces changes that may never be saved. The outbox makes both one transaction; the delivery worker then reads the table.
- **Rejected alternatives:**
  - **Events written by each use case:** easy to forget, for example in the expiry and resolution jobs.
  - **EF Core interceptors or change tracking diffs:** they see column changes, not domain meaning (a refund changes the status and the amount at once).
  - **A database identity column for ordering:** provider-specific to configure, and only needed per payment.
- **Follow-ups:** payments changed before this version have no events for their earlier changes (no backfill). Delivery, signatures and retries come in plan PR 11b.

## D-029 — Webhook endpoints: one per merchant, https on a public host

- **Status:** Accepted · 2026-12-17
- **Decision:**
  - Each merchant has at most one `WebhookEndpoint` (`PUT`, `GET` and `DELETE /api/v1/webhook-endpoint`).
    - The first `PUT` creates it and answers `201` with its **secret**, the only time it is shown.
    - Later calls change the URL and keep the secret, so the merchant's verification keeps working.
    - To get a new secret, delete the endpoint and create it again; rotation with two secrets at once is a follow-up.
  - **The secret** follows Standard Webhooks: `whsec_` and 32 random bytes in base64. Deliveries will be signed with it (plan PR 11c), so receivers can use the standard's libraries.
  - **Allowed URLs:** https, on a public host (`WebhookUrlPolicy`, checked when the URL is saved). The following are refused (`422 webhook.invalid_url`):
    - http;
    - credentials in the URL;
    - `localhost`, `*.localhost`, `*.local`, `*.internal`, and single-label names;
    - literal addresses on private or special networks (`NetworkAddresses`): loopback, RFC 1918, carrier-grade NAT, link-local (including the cloud metadata address `169.254.169.254`), unique local IPv6, multicast, documentation, and IPv4-mapped forms of them;
    - IPv6 transition ranges that carry an IPv4 address inside (IPv4-compatible, NAT64, 6to4 and Teredo): through a gateway they can reach any IPv4 host, private ones included.
  - `Webhooks:AllowHttp` and `Webhooks:AllowPrivateNetworks` lift these rules **only in Development**, to receive webhooks on the same machine. The integration tests run with the deployed rules.
- **Reason:** the orchestrator makes HTTP requests to URLs that merchants choose. Without these rules, a merchant could make it call its own network: internal services, the database admin, or the cloud metadata endpoint, which hands out credentials. This is server-side request forgery (SSRF).
  - Checking at save time answers a mistake at once.
  - It is not enough on its own: a public name can later resolve to a private address (DNS rebinding). The delivery will check every resolved address again when it connects, and will not follow redirects (plan PR 11c).
- **The secret is stored as is:**
  - It must be readable to sign deliveries, so it cannot be hashed like an API key (D-016).
  - Encrypting it with a key kept in the same database protects nothing against a database dump.
  - A production deployment would encrypt it with a key in a KMS. That is a follow-up.
- **Rejected alternatives:**
  - **Several endpoints per merchant, each with its own event filter:** a natural extension. One is enough for the demo, and the table already has its own id.
  - **Validating by resolving the name at save time:** DNS answers change. The real check belongs where the connection is made.

## D-030 — Webhook delivery: an outbox row per event, claimed with a lease, at least once

- **Status:** Accepted · 2026-12-18
- **Decision:**
  - **Each new payment event gets a `WebhookDelivery` row, inserted in the same transaction** as the event and the change that made it (`PaymentOrchestratorDbContext`; the outbox of D-028). A change cannot be saved without its delivery, and a delivery never describes a change that was rolled back.
  - **`WebhookDeliveryJob`** (a `BatchJob`, every 5 seconds) handles the due deliveries, up to 8 at once, so one slow endpoint does not hold up the others. For each one, `WebhookDeliveryService`:
    1. **claims** it: one attempt more, and due again only in 2 minutes (the lease). The claim is saved **before** sending; a second worker that read the same row loses on its `Version` (D-020) and does not send it;
    2. **sends** it, signed (Standard Webhooks; see PRODUCT), with a 10-second timeout;
    3. **records** the result: `Succeeded` on a `2xx`; otherwise due again after the next delay of the schedule. After 8 attempts it is `Failed` (dead).
    - If the worker stops between 1 and 3, the lease ends and the delivery is due again. If that was the eighth attempt, it is marked `Failed` without sending.
    - If preparing the request fails after the claim (loading the event, signing), the attempt is recorded as failed with the normal delay. Otherwise the delivery would come back with every lease and use up its 8 attempts in about 16 minutes.
    - If recording the result meets a version conflict, someone else changed the delivery meanwhile: their change stands.
  - **Retry schedule:** 1 min, 5 min, 30 min, 2 h, 5 h, 8 h, 8 h, each with up to 10% of jitter. The last attempt comes about 24 hours after the first: an endpoint down for a day still gets its events.
  - **No endpoint when due:** the delivery is `Skipped`, for good.
  - **The connection is checked again (SSRF):**
    - every address the name resolves to is checked right before connecting, and only public ones are used. This stops DNS rebinding, where a name that was public when the URL was saved now points inside the network;
    - redirects are not followed, and no proxy is used;
    - pooled connections are renewed every 2 minutes, so a changed DNS answer is checked again.
  - **The URL policy is checked again** at each attempt (D-029), in case the rules changed since the URL was saved.
  - **The body** is `PaymentEventPayload`, the same type `GET /events` answers with, now in the Application layer: the two cannot drift apart.
- **Reason:** delivery has to survive the merchant's endpoint being down, the orchestrator restarting, and several instances running at once.
  - The lease gives at-least-once delivery without holding a database transaction or a lock during the HTTP call.
  - Exactly-once is not possible over HTTP: the answer can be lost after the receiver processed the event. So the `webhook-id` stays the same on every attempt, and receivers drop repeats by it.
  - Jitter spreads the retries of many events that failed together, when an endpoint comes back.
- **Consequences:**
  - Deliveries are **not ordered**: a retry can arrive after a later event. Each event carries its per-payment `number` (D-028).
  - A new event waits up to the job's interval (5 s) for its first attempt. Waking the worker on each new event is a follow-up.
  - Events saved before this change have no delivery and are never sent.
- **Rejected alternatives:**
  - **Sending in the request that changed the payment:** a slow or down endpoint would slow down or fail the merchant's own API call, and a crash right after the commit would lose the event.
  - **A message broker (RabbitMQ, Service Bus):** the outbox would still be needed to publish reliably, and the retry schedule would live in another system. Deliveries per merchant are few enough for the database.
  - **`SELECT … FOR UPDATE SKIP LOCKED` / `READPAST`:** a cleaner claim, but different on each provider (D-014). The version check works the same on both.

## D-031 — Webhook delivery status and manual redelivery

- **Status:** Accepted · 2026-12-18
- **Decision:**
  - `GET /api/v1/webhook-events` lists the merchant's deliveries, newest first, with an optional `status` filter and keyset paging:
    - `limit` from 1 to 100;
    - `after` takes the last event id of the previous page;
    - the answer carries `nextAfter`, null on the last page.
  - `GET /api/v1/webhook-events/{eventId}` shows one delivery. The resource is named after the **event**, the id the merchant knows from the `webhook-id` header.
  - `POST /api/v1/webhook-events/{eventId}/redeliver` makes the delivery pending again, due now, **with its attempt count reset**: a new set of 8, on the same schedule (D-030). It answers `202 Accepted`: the job sends it within seconds.
    - Allowed for `Failed` (dead), `Skipped` and `Succeeded` deliveries. A merchant may have lost a delivered event on its side.
    - Refused for a `Pending` delivery with `409 webhook.delivery_pending`: it goes out anyway. A second request would only reset its schedule. This is checked first, so a pending delivery gets this answer even without an endpoint.
    - Refused with `422 webhook.no_endpoint` when the merchant has no endpoint: the delivery would be skipped at once.
    - A worker claiming the delivery at the same moment makes one of the two lose on `Version`: `409` for the request (D-020).
  - The answer or error of the last attempt (`lastResponseStatus`, `lastError`) stays until the next attempt replaces it, so the merchant still sees why it failed. `deliveredAt` is cleared: the redelivered event has not reached the endpoint yet, and a dead delivery must never show a delivery time.
  - `nextAttemptAt` is shown only while the delivery is pending.
- **Reason:** a dead delivery is the merchant's to act on: it fixes its endpoint, then asks for the events it missed. Stripe and the Standard Webhooks providers work the same way. Keeping one delivery row per event, reset on redelivery, keeps the `webhook-id` the same, so a receiver that did get the event drops the repeat.
- **Rejected alternatives:**
  - **A new delivery row per redelivery:** keeps the full history, but needs a history view to be useful. Logging each attempt is a follow-up.
  - **Redelivering every dead delivery at once:** convenient after an outage, but easy to misuse. It can come with the merchant panel (plan PRs 13–14).
  - **Offset paging (`page=3`):** rows move between pages as new deliveries arrive. The cursor does not.

## D-032 — The simulated processors keep durable records of their own

- **Status:** Accepted · 2026-12-19
- **Decision:**
  - Each simulated processor writes what it does to `SimulatorOperations`: one row per operation, with the processor, the kind, the authorization it is about, the amount and currency, and when it happened.
    - Kinds: an authorization (approved or declined, with the reason), a capture, a void, a refund (with the merchant's key).
  - **Its own transaction**, in a scope of its own, before it answers. A real processor commits its work before it replies, whatever the orchestrator then saves. The two records can therefore disagree, and that is what reconciliation looks for (plan PRs 12b and 12c).
  - **Never cancelled by the caller:** the write ignores the request's cancellation token. A processor does not undo its work because the client stopped waiting.
  - **Each operation happens once:** a unique index on processor, authorization, kind and key. A repeated request finds the first record; two at the same moment are told apart by the index, and the loser is ignored.
    - The key is empty for everything but refunds, never null. SQL Server allows one null per unique index, PostgreSQL any number.
  - **No foreign keys** to the orchestrator's tables: two systems, linked only by the ids they exchange.
  - Status queries (D-027) read these records, so they survive a restart.
  - The table lives in the same database for the demo. A real processor's records would be elsewhere, reached through its API and its settlement files.
- **Reason:**
  - Reconciliation compares what the processors did with what the orchestrator recorded. The processors' side has to exist outside the orchestrator's own tables, and outlive the process.
  - Keeping it in memory lost it on every restart (D-027).
- **Rejected alternatives:**
  - **Files per processor:** they would need their own locking and would not survive a container being replaced.
  - **A second database:** more realistic, but one more thing to run for the demo, and the separation already holds through the separate transactions and the lack of foreign keys.
- **Known difference from a real processor:** the simulator accepts both a capture and a void of the same authorization (D-020). That is kept on purpose, so reconciliation can show the race (plan PR 12c).

## D-033 — Settlement files: CSV made from the simulators' records

- **Status:** Accepted · 2026-12-19
- **Decision:**
  - Each simulated processor's **settlement file for a day** (UTC) lists every capture and refund it did that day, from its own records (D-032), oldest first.
    - The format (`SettlementFile`, in Application) is CSV: a fixed header, then `reference,authorization_id,type,amount,currency,fee,settled_at`.
    - Amounts and fees are in minor units, always positive. The currency is its ISO letters. Times are UTC with 7 decimals.
    - A capture's fee is the processor's rate (`ProcessorProfile.Fee`); a refund's is 0.
  - **Strict parsing:** a wrong header, field count, number, type, currency or timestamp is a `FormatException` that names the line, never a skipped line. A reconciliation that silently drops lines would report payments as missing that are not.
  - `ISettlementFiles` is where files come from. Here it is the simulators; a real deployment would download them from each processor (SFTP, an API).
  - **A demo endpoint:** `GET /simulator/{processor}/settlements/{yyyy-MM-dd}`, mapped only in Development, anonymous and outside the API documentation. It shows every merchant's operations, so it never exists elsewhere.
- **Reason:** reconciliation needs the processors' account of the day, in the shape processors really send it: a daily batch file, not an API call per payment.
- **Rejected alternatives:**
  - **JSON lines:** just as easy to read in code, but processors send CSV or fixed-width files. CSV also opens in a spreadsheet during the demo.
  - **Net amounts (amount minus fee) in one column:** real files often do this. Separate columns make a fee mismatch visible on its own.
  - **Writing the files to disk on a schedule:** one more moving part to clean up. The file of a past day never changes, so it is made when it is asked for.

## D-034 — Reconciliation: a run per processor and day, our side read with Dapper

- **Status:** Accepted · 2026-12-19
- **Decision:**
  - **`ReconciliationJob`** (a `BatchJob`, every hour) reconciles each processor's settlement file (D-033) of every past day not reconciled yet, as far back as `LookbackDays` (7). A day is due once it ended more than the **margin** (1 hour) ago.
  - **`ReconciliationRun`**: one per processor and day (unique index), with the file's line count, the lines that matched exactly, and the **discrepancies**:
    - `MissingInOurRecords`: the processor settled a capture or refund the orchestrator did not record;
    - `MissingInSettlement`: the orchestrator recorded one the processor did not settle;
    - `AmountMismatch`: both know it, with another amount or currency;
    - `FeeMismatch`: the processor kept another fee than its agreed rate (0 for refunds).
    - Each discrepancy keeps both sides' amounts and, when the orchestrator knows the payment, its id and merchant.
  - **`Reconciler`** compares, and it is pure (no I/O), so every rule has a unit test:
    - **Captures** match by authorization, since there is at most one per authorization.
    - **Refunds** share no id between the two sides, so they match by authorization and amount, exact matches first. A refund left on each side of one authorization is an amount mismatch.
    - **Midnight:** the processor records an operation a moment before the orchestrator saves it.
      - A line of day D matches a record of D or of the margin after it.
      - A record of D matches a line of D's file or of the last margin of D-1's.
      - Only lines of D and records of D are reported.
  - **The orchestrator's side is read with Dapper** (`ReconciliationRecords`): three plain queries (captures, refunds, payments by authorization), on the `DbContext`'s connection.
    - The SQL runs unchanged on SQL Server and PostgreSQL: identifiers in double quotes, named parameters, `IN` lists expanded by Dapper in chunks of 1,000.
    - Results have no timestamps: the query returns whether a record is on the day itself (`OnDay`), because the two providers return timestamps as different .NET types.
  - **Failures:** a settlement file that does not parse, or any error, saves nothing; the day is logged and tried again at the next run. Two instances reconciling the same day: the unique index lets one save.
- **Reason:**
  - **Why Dapper:** reconciliation is a read-only report over many rows of several tables. Plain SQL says exactly what is read, returns flat rows, and tracks no entities. EF Core stays for everything that changes state.
  - **Why a margin:** without it, any operation done a second before midnight would be reported, every night, as missing on one side.
- **Consequences:**
  - The Dapper queries run in the tests on SQL Server only. PostgreSQL is checked when the deploy uses it (plan PR 15).
  - A day is final once reconciled. Running it again after a fix is a follow-up.
- **Rejected alternatives:**
  - **EF Core for the reads:** it would work. Dapper is the better fit for a report, and this shows both used where each fits.
  - **Matching refunds by the merchant's idempotency key:** the processor receives it, but the file does not carry it, as with most processors.

## D-035 — Status mismatches, and discrepancies the simulator injects

- **Status:** Accepted · 2026-12-19
- **Decision:**
  - **`StatusMismatch`**, a fifth kind of discrepancy: the processor settled a capture of a payment the orchestrator has but did not record as captured (voided, expired, still authorized, unknown). The discrepancy keeps that status (`OurStatus`).
    - It is a capture missing in our records whose authorization belongs to a known payment. `Reconciler.WithPayment` decides it, pure, once the service has looked the payments up.
    - A known payment the orchestrator did capture (on another day) stays missing in our records, and so do refunds: a refund the orchestrator did not record is just missing (D-021).
    - It is how the capture and void race of D-020 shows: both reach the processor, the void saves, and the processor captured too. A capture whose answer was lost and never retried shows the same way, with the payment still `Authorized`.
  - **Injected discrepancies:** three test tokens, approved like any other, make the simulator settle the capture wrong:
    - `tok_settlement_missing` leaves it out of the file;
    - `tok_settlement_amount_mismatch` settles it for 1.00 (100 minor units) more;
    - `tok_settlement_fee_mismatch` keeps a fee 1.00 above the rate.
    - The simulator keeps the mistake on its authorization record (`Fault`) and applies it only when it writes the file. Its own records stay right, so status queries and refunds are unaffected.
- **Reason:** the demo needs discrepancies to find, on demand and repeatable, like every other simulator outcome (test tokens). A status mismatch is the one that matters most: money moved that the orchestrator says did not.
- **Rejected alternatives:**
  - **Injecting at random** (a share of captures): not repeatable, and a demo or a test cannot ask for one.
  - **Rejecting the second operation in the simulator,** as a real processor would: then the race of D-020 could not be shown. The orchestrator must report it either way, because it cannot know what a real processor does.

## D-036 — Reconciliation results API

- **Status:** Accepted · 2026-12-19
- **Decision:**
  - **`GET /api/v1/reconciliation/discrepancies`**: the merchant's discrepancies, newest settlement day first.
    - Filters: `kind`, `processor`, settlement days `from` and `to` (inclusive). `from` after `to` is a `400`.
    - Keyset paging, as with webhook events (D-031): `after` (the previous page's `nextAfter`) and `limit` (1 to 100). Order is day, then discrepancy id, both descending.
    - `GET .../discrepancies/{id}` reads one; another merchant's is a `404`, never a `403`, so ids reveal nothing.
  - **Scoped by the discrepancy's merchant**, kept when the run saved it (D-034). A discrepancy about an authorization no payment has belongs to no merchant: no merchant sees it, and it stays for the operator.
  - Each item carries its run's processor and day, both sides' amounts, the fees (fee mismatch) and the payment's status (status mismatch, D-035).
  - **Read with EF Core**, not Dapper: a page of one merchant's rows, filtered and joined to its run. Building the filters and the keyset condition as LINQ keeps them typed and portable.
  - Runs themselves are not exposed: a run covers every merchant's operations of a processor's day, so its counts would show other merchants' volume.
- **Reason:** reconciliation is useful to a merchant only if it can see what was found about its own money, and act on it (for example, refund a capture that should not have happened).
- **Rejected alternatives:**
  - **Dapper for this query, as for the comparison:** it would need SQL built from the optional filters, with no gain for a page of rows.
  - **Offset paging (`page=3`):** a page moves when new discrepancies arrive, and deep pages scan every row before them.
- **Follow-ups:** a way for the merchant to mark a discrepancy as resolved; an operator view of the discrepancies with no merchant.

## D-037 — Panel accounts: email and password, JWT access tokens

- **Status:** Accepted · 2026-12-19
- **Decision:**
  - **People and systems sign in differently:**
    - systems keep the merchant's API key (D-016);
    - people sign in to the panel as **panel users**, with an email and a password.
    - A panel user belongs to one merchant. One account per email (unique index), stored trimmed and in lowercase.
  - **`POST /api/v1/auth/sign-up`** registers a merchant with its first panel user, in one transaction, and returns the API key once. `POST /api/v1/merchants` stays for API-only merchants.
  - **Passwords:**
    - ASP.NET Core Identity's `PasswordHasher` on its own (package `Microsoft.Extensions.Identity.Core`), without the rest of Identity: PBKDF2 with HMAC-SHA512, a random 128-bit salt, 100,000 iterations.
    - The format is versioned, and a hash made with older settings is replaced at the next sign-in.
    - 12 to 128 characters. The upper limit keeps a slow hash from becoming a way to slow the API down.
  - **`POST /api/v1/auth/token`** returns an access token: a JWT signed with HMAC-SHA256, valid for 1 hour, with the user (`sub`), its merchant (`merchant_id`) and its email.
    - No refresh tokens: the panel signs in again.
    - A wrong password and an unknown email get the same `401` (`auth.invalid_credentials`). An unknown email is still checked against a hash, so it takes as long and the timing reveals nothing either.
    - Anonymous endpoints always count against the IP rate limit (D-017), even when a valid API key or token comes along: otherwise the keys that open sign-up hands out would buy a password guesser a merchant's budget.
  - **Either credential on every endpoint:** a policy scheme sends `Authorization: Bearer` to JWT validation and anything else to the API key scheme. Both give the same `merchant_id` claim, so controllers, merchant scoping and rate limits do not change.
  - **The signing key** comes from configuration (`PanelTokens:SigningKey`, base64 of at least 32 bytes), as a secret in the environment, and the API refuses to start without it outside Development. In Development a missing key is made at startup, so no key is ever committed. Token lifetimes are checked on the application's clock, with no leeway: the same process issues and checks them.
  - The JWT packages bring `Microsoft.Bcl.Cryptography` 10.0.2, which has a known vulnerability (CVE-2026-128145): it is pinned to 11.0.1 with central transitive pinning.
- **Reason:** a shared API key in a person's browser is a secret that is hard to rotate and impossible to attribute. User accounts, as payment dashboards have them, let several people use a merchant's panel and keep the API key for systems.
- **Rejected alternatives:**
  - **Signing in to the panel with the API key:** simpler, but it hands the systems' secret to people, and a merchant could have only one "user".
  - **Full ASP.NET Core Identity** (its tables, cookies and UI): much more than an email, a password and a token. Its hasher is the part worth reusing.
  - **Asymmetric signing (RS256):** useful when other services check the tokens without the private key. Here the API is the only one, so HMAC is simpler.
- **Follow-ups:** inviting more users to a merchant; password reset by email; locking an account after repeated failures; refresh tokens or a sliding session.

## D-038 — Payments list API

- **Status:** Accepted · 2026-12-19
- **Decision:**
  - **`GET /api/v1/payments`**: the merchant's payments, newest first, for the panel (D-037) and for any merchant's system.
    - Filters: `status`, `processor`, and days of creation `from` and `to` (UTC, inclusive). `from` after `to` is a `400`.
    - Keyset paging, as with webhook events and discrepancies (D-031, D-036): `after` (the previous page's `nextAfter`) and `limit` (1 to 100). Order is creation time, then payment id, both descending. An `after` that is not one of the merchant's payments gives an empty page, so another merchant's ids reveal nothing.
  - **Each item is a summary**: the payment's own row (amounts, status and its reason, processor, times), read as a projection, without loading attempts or refunds. `GET /api/v1/payments/{id}` keeps the whole payment.
  - **Index `(MerchantId, CreatedAt, Id)`**: it matches the list's filter and order, so a page reads only its own rows, however deep. It starts with the merchant, so it also serves the foreign key, and the merchant-only index is dropped.
  - Ordered by creation time, not by id alone: the ids are UUID v7, ordered by time in .NET, but SQL Server sorts `uniqueidentifier` by other bytes first. The id only breaks ties.
- **Reason:** a panel shows the merchant's payments before any one of them; without a list, it would need the ids from somewhere else.
- **Rejected alternatives:**
  - **The whole payment in each item:** every page would load the attempts of every payment, for columns a list does not show.
  - **Offset paging:** a page moves when new payments arrive, and deep pages scan every row before them (D-036).
- **Follow-ups:** a search by amount or by the merchant's own order id.

## D-039 — The merchant panel: Blazor, static server rendering, a client of the API

- **Status:** Accepted · 2026-12-19
- **Decision:**
  - **A project of its own, `PaymentOrchestrator.Web`**, deployed apart from the API. It references none of the API's projects: it calls the API over HTTP with a typed `HttpClient`, like any merchant's system, and keeps its own copy of the few contracts it reads. An architecture test checks it.
  - **Static server rendering** (Blazor's default render mode): every page is HTML made on the server, forms are plain posts with an antiforgery token, filters are a `GET` form in the URL. No interactive render mode for now: no WebSocket circuit per open tab, nothing to reconnect, and the pages work without JavaScript. Interactivity can be added per component when a page needs it.
  - **Sessions:** signing in calls `POST /api/v1/auth/token` (D-037) and keeps the access token in the panel's cookie, encrypted with ASP.NET Core Data Protection, `HttpOnly`, `SameSite=Lax`, `Secure` outside Development.
    - The token never reaches the browser's scripts, so a script injected into a page cannot read it.
    - The cookie expires with the token (1 hour, no sliding). If the API refuses the token earlier (for example, a new signing key), the panel signs the person out and sends them to sign in, back to the same page afterwards.
    - After signing in, the panel goes back only to one of its own paths: a `returnUrl` to another site is ignored (open redirect).
    - Signing out is a post with the antiforgery token, so another site cannot sign a person out.
  - **Sign-up** shows the merchant's API key once, on the page that answers the form, with no redirect that could lose it. The panel never sends a password back in a page. Every page is sent with `Cache-Control: no-store`, `X-Frame-Options: DENY` and `X-Content-Type-Options: nosniff`.
  - **No retries** on the panel's calls: sign-up is not idempotent, and a person can submit again. A call times out after 10 seconds and the page says the service is unavailable.
  - Docker Compose runs it at `http://localhost:8081`, calling the API inside the Compose network (`PanelApi:BaseUrl`).
- **Reason:** the panel is what a merchant's staff uses every day; making it a client of the public API keeps one source of rules and proves the API is enough to build on.
- **Rejected alternatives:**
  - **Interactive Server for every page:** a live circuit per tab, held in the server's memory, for pages that are forms and tables.
  - **Blazor WebAssembly:** the token would live in the browser, readable by scripts, and every page would download the runtime first.
  - **Referencing the Application layer directly:** faster to write, but the panel would bypass the API's validation, scoping and rate limits, and could not be deployed apart.
- **Follow-ups:**
  - The API sees every panel call as coming from the panel's address: the per-IP limit on sign-in counts all people together. Forward the person's address (`X-Forwarded-For`), trusted by the API only from the panel.
  - Data Protection keys live in the container: a restart signs everyone out, and two instances could not share sessions. Persist them when the panel runs more than one instance. They can be kept in a directory since D-044.

## D-040 — Payment detail and refunds in the panel

- **Status:** Accepted · 2026-12-19
- **Decision:**
  - **`/payments/{id}`** in the panel (D-039) shows one payment: its fields, attempts (failover), refunds and status changes (events). The list links each payment to it. Another merchant's payment, or an unknown id, is a `404` page.
  - **`GET /api/v1/payments/{id}` lists the payment's refunds** (`refunds`, oldest first: id, amount, currency, time). An additive change: clients that do not read it are not affected. The payment already loads its refunds to know what is left to refund.
  - **Refund form**, only for a Captured or PartiallyRefunded payment: the person types an amount such as `2.50`; the panel turns it into minor units (`250`), and refuses anything that is not positive with at most two decimals and a point, instead of rounding it.
  - **The idempotency key is made with the form**, a new UUID in a hidden field, and sent with it as `Idempotency-Key` (D-021):
    - the same form sent twice (a double click, a retry after a lost answer) refunds once: the API returns the first refund again;
    - after a refund the panel redirects to the page with `?refunded={refundId}` (post/redirect/get), so a reload shows the result and sends nothing;
    - the API saves the key only with a refund, so when it refuses one (more than what is left, wrong state) nothing is left behind, and the person can correct the amount and send the same form again;
    - when the refund may have happened anyway (no answer, a processor that did not confirm, the key in use), the amount becomes read-only and the key stays: trying again is the same request, same key and same amount, so the processor refunds once. Leaving the page instead and starting over is a new refund; if the first one did happen at the processor, reconciliation reports it (D-034).
    - when the key already made a refund with another amount (the form sent again after a refund whose answer was lost), the API refuses it (`idempotency.key_reused`): the page says a refund was made, lists it, and gives the form a new key, since another amount is another refund.
  - Messages come from the problem's stable `code` (D-020), not from its text.
- **Reason:** refunds move money back to a customer; a panel that refunds twice because a person clicked twice would be worse than no panel.
- **Rejected alternatives:**
  - **A key made when the form is posted:** every post would be a new refund, double clicks included.
  - **A new key after every failed try:** useless after a refusal, which saves nothing, and wrong after an unconfirmed refund, which may have happened.
  - **Disabling the button with JavaScript:** it helps, but does not cover a retry after a lost answer, and the pages work without JavaScript (D-039).
  - **A separate refunds list endpoint:** one more call for every detail page, for a list the payment already has.
- **Follow-ups:** capture and void from the panel; refunds in other currencies' minor units, if one with other than two decimals is ever supported.

## D-041 — Routing rules editor in the panel, saved only from the revision it was opened at

- **Status:** Accepted · 2026-12-19
- **Decision:**
  - **`/routing`** in the panel (D-039) edits the merchant's routing rules (D-024) and lists the processors with their currencies, fees and circuit state (D-026), so the person sees what each rule can choose.
  - **The form edits a copy of the rules on the server's answers, without JavaScript:** Add, Up, Down and Remove are submit buttons that send the whole form and get it back changed; only Save calls the API. The form's first button, out of sight, is Save, so Enter in a field saves instead of moving a rule.
  - **The panel checks each rule before saving and says which one to fix** ("Rule 2: charlie does not accept ARS."): amounts in the same format as refunds (D-040), a range only with a currency, 1 to 5 different processors that accept it. The API checks them again and stays the authority; its codes have messages too.
  - **The rules have a revision, and saving needs it (optimistic concurrency over HTTP):**
    - `GET /api/v1/routing-rules` sends it as an `ETag`: `"0"` before any rules are saved, then one more per save. It is the row's version, which already guarded two saves at once (D-024), now visible.
    - `PUT` with `If-Match` replaces the rules only if they are still at that revision; otherwise `412 Precondition Failed`, code `stale_revision`, and nothing changes. A save between that check and ours is still a `409` from the version in the `UPDATE`.
    - Without `If-Match`, or with `*`, `PUT` replaces whatever is saved, as before: an additive change for scripts using the API key. An `If-Match` that is not one of these tags (a weak tag, a list) is a `400`.
    - The panel always sends it. When the rules changed while the person was editing (another tab, another person, a script), the page shows the rules saved now, keeps the person's edit in the form, and takes the new revision: the next Save knowingly replaces them.
- **Reason:** the rules are replaced as a whole, so the last save wins. Without a revision, a person editing an old copy would silently undo someone else's change, and payments would follow rules nobody chose.
- **Rejected alternatives:**
  - **Last save wins:** simple, and wrong exactly when two people manage the same merchant.
  - **Comparing `updatedAt`:** a time is not a counter; two saves in the same instant, or a clock that does not move in tests, would look like no change.
  - **Locking the rules while someone edits:** needs leases and their expiry, for a page that may be left open for hours.
  - **Editing in the browser with JavaScript (or Blazor interactive):** smoother, but the panel works as plain forms (D-039), and the server still has to check every rule.
- **Follow-ups:** a preview of where a payment of a given currency and amount would go; cache the rules per merchant (D-024).

## D-042 — Processor metrics: counted by the database with Dapper, latency as a histogram

- **Status:** Accepted · 2026-12-19
- **Decision:**
  - **`GET /api/v1/processors/metrics?from&to`** reports, per processor, the merchant's authorization attempts of the payments created on those UTC days (both included; by default the last 7 days, today included; at most 92 days). Every configured processor shows up, with zeros if it had no attempts.
  - **What it counts:** attempts by outcome (approved, declined, unavailable, timed out, errors, no answer yet), failovers (attempts after another processor's), and two rates that mean different things:
    - **approval rate** = approved ÷ (approved + declined): the issuers' answers. An outage is not an issuer saying no, so it stays out;
    - **failure rate** = (unavailable + timed out + errors) ÷ attempts with an outcome: how often the processor itself failed.
  - **Latency as a histogram**, as Prometheus does: the database counts the answers within 100, 250, 500, 1,000, 2,500 and 5,000 ms (cumulative), and the application turns that into a count per range, the average, and the p95 as the first bound that holds 95 % of the answers (an upper bound; past the last bound, the slowest answer).
  - **One grouped query with Dapper** (`ProcessorMetricsReader`), as in reconciliation (D-034): `SUM(CASE …)` per outcome and per bound, `GROUP BY` processor. It returns one row per processor, however many attempts there are; the payments are found by the `(MerchantId, CreatedAt, Id)` index, their attempts by `(PaymentId, Number)`. The outcome names in the SQL come from the enum (`nameof`).
  - **Each attempt stores its duration** (`DurationMs`, set when the processor answers). Subtracting two times is not the same SQL on SQL Server and PostgreSQL; a stored number is. The migration fills it for the attempts that already answered, with each provider's own SQL.
  - **The panel's `/metrics` page** shows the table and the histogram, for a period chosen with a GET form, as the payments list (D-039).
- **Reason:** routing is only as good as what the merchant knows about each processor. Counting in the database keeps the report one quick query; a histogram gives a percentile without reading every duration, which is how monitoring systems do it.
- **Rejected alternatives:**
  - **Percentiles in SQL** (`PERCENTILE_CONT`): an aggregate in PostgreSQL and a window function in SQL Server, so not the same SQL; and exact percentiles need every row.
  - **Reading every attempt into the application:** exact, and grows with the merchant's volume.
  - **EF Core LINQ:** possible for counts, but the conditional sums are clearer as SQL, and this is the read-only report Dapper is used for (D-034).
  - **Metrics by attempt time instead of payment creation:** almost the same days, but without the index the list already uses.
- **Follow-ups:** simulated latency per processor, so the demo shows differences (the simulator answers as fast as it saves its record); an operator view across merchants; check the SQL and the migration's PostgreSQL backfill with the deploy (plan PR 15).

## D-043 — Reconciliation view in the panel

- **Status:** Accepted · 2026-12-19
- **Decision:**
  - **`/reconciliation`** in the panel lists the merchant's discrepancies (D-036), newest settlement day first, a page at a time, with the same filters as the API: kind, processor, settlement days. A GET form, so a filtered list can be bookmarked, as the payments list (D-039).
  - **In the merchant's words:** each kind has a short name ("Not settled", "Different fee", "Captured anyway") and the page explains them all. Each row shows both sides' amounts (a dash for the side that has nothing), the fee or status that differs, and links to the payment, where the merchant can act on it (for example, refund a capture that should not have happened).
  - **Only discrepancies, no runs:** a run covers every merchant's operations of a processor's day, so its counts would show other merchants' volume (D-036).
  - An empty list says what it means: with no filters, that everything settled matched.
- **Reason:** reconciliation finds money that went wrong; the merchant has to see it where it manages its payments, in terms it understands, one click away from the payment.
- **Rejected alternatives:**
  - **Showing the kinds' codes** (`MissingInSettlement`): exact, and meaningless to most merchants. The codes stay in the API.
  - **The discrepancies inside each payment's page only:** a merchant would have to open every payment to find them.
- **Follow-ups:** mark a discrepancy as resolved (D-036); show a payment's discrepancies on its page; an operator view of runs and of discrepancies with no merchant.

## D-044 — Behind the hosting platform's proxy, and the panel's session keys

- **Status:** Accepted · 2026-12-19
- **Decision:**
  - **Forwarded headers, off unless deployed.** On the hosting platform both apps run with `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`, ASP.NET Core's switch for a proxy whose addresses are not known in advance. They then take the client's address from `X-Forwarded-For` and the scheme from `X-Forwarded-Proto`:
    - the API's per-IP limit (D-017) counts each client, not the proxy;
    - the panel's redirects (to sign in) use `https`, the scheme the person used.
    - Only the last address of `X-Forwarded-For` counts, the one the proxy appended. A client can send the header, but cannot choose the address it is counted under.
    - This is safe only where the apps can be reached through the proxy alone, as on the hosting platform. Anywhere else the switch stays off and the header is ignored.
    - **How many proxies append** is the API's setting `ForwardedHeaders:ForwardLimit`, 1 unless set. Render sits behind a content delivery network, so two proxies append: on the live demo, with 1, one client's requests fell under several addresses (the network's edges) and got several budgets. The guess of 2 still gave one client several budgets. The diagnostic below measured the chain on the live demo (2026-12-20): for requests from one machine, `X-Forwarded-For` held three entries, the client first and the same every time, then one that changed on every request and one among a few (Render's proxies); an address the client sent itself came before all three; `CF-Connecting-IP` and `True-Client-IP` held the client too. The Blueprint sets 3. Addresses a client sends itself come before all of them and never count. Too high a value is unsafe the other way: a client could add addresses of its own and choose the one counted. A value below 1 stops the API.
    - **A diagnostic of the chain**, off unless `ForwardedHeaders:LogChain` is true, logs for each request the connection's peer, every `X-Forwarded-For` entry and the content delivery network's client headers (`CF-Connecting-IP`, `True-Client-IP`, `X-Real-IP`), before they are rewritten. Each address becomes a short tag (an HMAC keyed with a secret made at start), so the logs show which position stays the same for one client without holding any address.
  - **The panel's Data Protection keys** (they encrypt the session cookie and sign the antiforgery tokens) are kept in the directory `DataProtection:KeysDirectory` when it is set, under a fixed application name. Docker Compose keeps them in a volume, so rebuilding the panel keeps people signed in. Without the setting they stay in the container, as before.
  - **On the free hosting tier the keys stay in the container:** it has no persistent disk. A restart or a deploy signs people out, which costs signing in again; a session lasts an hour at most anyway (D-039).
- **Reason:** behind a proxy, every request seems to come from the proxy over plain HTTP. Without trusting it, one client could spend every anonymous caller's budget, and the panel would send people to `http` addresses.
- **Rejected alternatives:**
  - **Listing the proxy's addresses (known proxies):** stricter, but the platform does not publish them.
  - **The content delivery network's client header (`CF-Connecting-IP`):** it holds the client on Render today, but it trusts one vendor's header, and needs code; the number of proxies is the standard setting, changed in the environment.
  - **The keys in the database:** the panel would need the database's credentials, which it does not have by design (D-039), to keep sessions of an hour at most; and the keys would be stored unencrypted next to the data.
  - **A fixed key ring from a secret:** it means writing Data Protection's key format by hand, and the keys would never rotate.
- **Follow-ups:**
  - Forward the person's address from the panel to the API (D-039).
  - With more than one panel instance: a shared key store, with the keys encrypted at rest (for example, a blob store and a key vault).

## D-045 — The integration tests on both database engines

- **Status:** Accepted · 2026-12-20
- **Decision:**
  - **The whole integration suite runs on PostgreSQL too**, the engine of the deployed demo (D-002). `TEST_DATABASE_PROVIDER=Postgres` makes the shared test host start PostgreSQL 17 with Testcontainers instead of SQL Server; the migrations create its schema, as in a deployment. CI runs the suite on SQL Server and then again on PostgreSQL; `scripts/check-in-docker.sh` passes the variable through.
  - The first run on PostgreSQL found two differences, fixed here:
    - **Time precision.** PostgreSQL keeps microseconds; .NET and SQL Server keep 100 nanoseconds. A payment's `createdAt` as the API answered it then differed from the same payment read back. The clock is now cut to the microsecond (`MicrosecondTimeProvider`), so what is saved is exactly what was answered, on both engines.
    - **A list of ids in Dapper SQL.** Dapper expands `IN @ids` into one parameter per id on SQL Server; Npgsql takes the list whole, as an array, which needs `= ANY(@ids)`. Reconciliation's lookup of payments by authorization (D-034) writes it as each provider takes it. The rest of the SQL already ran unchanged, as D-034 and D-042 intended.
- **Reason:** the demo runs on an engine the tests never touched. Each engine accepts things the other rejects, so only running the suite on both shows that the deployed app works.
- **Rejected alternatives:**
  - **Only the reconciliation and metrics queries on PostgreSQL:** the time precision difference was in plain EF Core code, which nothing pointed at.
  - **Rounding times when saving them (a value converter):** the entity in memory, and so the API's answer, would keep the finer time.
  - **Moving the lookup to EF Core** for a portable `Contains`: it would mix two ways of reading in one class to avoid a one-line difference.

## D-046 — The public demo on Render and Neon

- **Status:** Accepted · 2026-12-20
- **Decision:**
  - **Render Blueprint (`render.yaml`):** the API and the panel as two free Docker web services, built from their Dockerfiles, in the Virginia region. Neon's free PostgreSQL runs next to them (AWS US East).
  - **Deployed from `main`:** a deploy is a release (D-006), never a merge to `develop`.
  - **Configuration:**
    - `Database__Provider=Postgres`, with the migrations run when the API starts (D-015);
    - `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` on both services (D-044);
    - `PORT=8080`, the port the .NET images listen on;
    - health checks on `/health`, liveness only (D-014).
  - **Secrets stay out of the repository and out of anyone's hands where possible:**
    - Render generates `PanelTokens__SigningKey` (32 random bytes, base64), and nobody sees it;
    - the owner enters the Neon connection string in Render's dashboard when the Blueprint is created.
    - Neon's direct endpoint, not the pooled one: the pooler works per transaction, which does not suit the migrations.
  - **The panel calls the API at its public address:** free services cannot receive traffic on Render's private network. That address is copied from the API's page in Render once it exists, never guessed from the service's name: the name was taken, Render added a suffix, and the plain name answered as someone else's service, which would have received the panel's sign-ins. A smoke test of the live demo caught it before anyone signed in; until the address is set, the panel points to `https://example.invalid/` and fails safely.
  - **Rehearsed before deploying:** both images run in Production against PostgreSQL 17 with the Blueprint's settings, behind simulated forwarded headers.
- **Reason:** the demo must be reachable by an interviewer at no cost, and run the same images that CI builds and tests.
- **Known limits of the free plans:**
  - A service sleeps after 15 minutes without traffic, and waking takes about a minute.
  - The jobs run only while the API is awake; reconciliation catches up on the days it missed.
  - A restart signs people out of the panel (D-044).
  - Every anonymous panel sign-in counts against the panel's address in the API's per-IP limit (D-039).
- **Rejected alternatives:**
  - **Deploying `develop`:** every merge would go live without a release.
  - **Azure App Service with SQL Server:** the target engine, but without a lasting free plan.
- **Live since 2026-12-20:** the addresses are at the top of the README. Proxy hops on Render: D-044.

## D-047 — The panel's visual system: hand-written CSS, the system's theme, one layout for every width

- **Status:** Accepted · 2026-12-20
- **Decision:**
  - **One stylesheet, no framework** (`wwwroot/app.css`): color tokens as CSS variables, then the shell, then the components (cards, forms, buttons, badges, tables, messages). Pages use classes; colors live only in the tokens.
  - **Light and dark follow the operating system** (`prefers-color-scheme`), with `color-scheme: light dark` so the browser's own controls (date pickers, selects, scrollbars) match. Every text color reaches the WCAG AA contrast of 4.5:1 on its background in both themes, and form controls' borders 3:1 (checked with a script, the ratios in the PR).
  - **A sidebar on wide screens; the same sidebar becomes a top bar on narrow ones** (below 56rem): the brand and "Sign out" on one row, the page links on a row that scrolls sideways. Tables sit in a frame that scrolls sideways when they are wider than the page (the metrics, even on a laptop), instead of being cut or squeezed; on narrow screens their rows stay one line high.
  - **The current page is marked with `aria-current="page"`,** not only with a color; a payment's details keep "Payments" current. A "Skip to content" link comes first on every page.
  - **Statuses are badges** (`Badge`), colored by what they ask of the merchant: blue held and waiting for a capture, green collected, amber waiting for the processor, red did not go through, violet went back, grey closed. Circuits and discrepancy kinds use the same tones. The text always says the status, so nothing depends on telling colors apart.
- **Reason:** the panel is the demo's face; it has to look like a product, read well at night and on a phone, and stay what D-039 chose: static server rendering, no JavaScript of its own.
- **Rejected alternatives:**
  - **A CSS framework (Bootstrap, Tailwind):** faster to start, but a large dependency or a build step for a few pages, and a look that is not the panel's own.
  - **A theme switch in the page:** needs a cookie or a script, and repeats a choice the operating system already offers. It can be added later on top of the same tokens.
  - **A menu button that opens the navigation on phones:** without a script it needs a checkbox trick or `<details>`, both awkward for screen readers. Four links fit in a row that scrolls.
- **Follow-ups:** the home page (plan #44, 16b), charts in the metrics page (16c), the remaining pages on this system (16d).

## D-048 — An overview of the merchant's activity, counted by the database

- **Status:** Accepted · 2026-12-20
- **Decision:**
  - **`GET /api/v1/overview`** answers, for some UTC days (by default the last 7, at most 92, as the metrics of D-042): how many payments the merchant created, how many are in each status now, the approval rate, the money per currency and the discrepancies of those settlement days.
  - **One grouped query for the payments** (Dapper, SQL that runs unchanged on both engines): a row per status and currency, however many payments there are. The Application layer turns the rows into the overview, so its rules are tested without a database. The discrepancies are counted with EF Core, joined to their run's settlement day.
  - **The approval rate is by payment,** not by attempt as in the metrics: of the payments the issuer answered, how many it approved, whatever happened after (captured, voided, expired, refunded). A payment that failed over counts once. Pending, failed and unknown payments are left out: no issuer answered them.
  - **Money stays apart by currency,** never converted: held (authorized and not captured: it expires if nobody captures it), captured (before refunds) and refunded. The panel shows what was collected as captured minus refunded.
- **Reason:** the panel's home page (plan #44, 16b) needs a few totals at a glance. Adding them up from the paged payments list would take many requests and grow with the merchant's volume.
- **Rejected alternatives:**
  - **Totals in the payments list's response:** mixes a page of payments with a report, and every page would pay for it.
  - **Stored counters updated with each payment:** instant to read, but one more thing to keep right on every status change; a grouped query over an indexed range is quick enough at this size.
- **Follow-ups:** a comparison with the previous period; the overview per processor is the metrics page.

## D-049 — The panel's home page: stat tiles and what needs attention

- **Status:** Accepted · 2026-12-20
- **Decision:**
  - **The panel opens on an overview** (`/`) of the last 7 days, from the API's overview (D-048) and the 5 latest payments, both asked at once. Signing in goes there, unless the person was on their way to another page.
  - **Stat tiles,** each a label, its figure and what it counts: payments, approval rate, collected (captured less refunds), held (authorized, waiting for a capture), discrepancies. Money shows one line per currency, never added across currencies. A number is a tile, not a chart: a single figure reads faster than a bar.
  - **"Needs attention"** lists only what has something in it, most urgent first: discrepancies, payments to capture or void before they expire, unknown ones (which settle on their own: not to be created again), failed ones. Each links to the filtered list or to reconciliation, for the same days. With nothing in it, it says so.
  - **By status:** a pill per status that has payments, with its count, linking to the payments list filtered by that status and those days.
  - The tiles are a description list (`<dl>`), so a screen reader reads each label with its figure.
- **Reason:** a merchant opening the panel should see at once how the week went and what to do next, without opening each page.
- **Rejected alternatives:**
  - **A chart of the statuses:** ten statuses are too many parts for one figure, and the counts are what the merchant acts on. The charts go in the metrics page (plan #44, 16c).
  - **A period filter on the home page:** the payments and metrics pages already have one; the home page answers one question, "how is this week going".

## D-050 — Charts in the metrics page: bars drawn with HTML and CSS on the server

- **Status:** Accepted · 2026-12-21
- **Decision:**
  - **Three horizontal bar charts** above the metrics tables: approval rate, failure rate and time to answer (p95), one bar per processor, in the same order as the tables, so a processor sits on the same row in every chart. Comparing a few values is what bars on one baseline do best; the exact numbers stay in the tables below, which are the charts' table view.
  - **One series, one color:** slot 1 of a data palette validated for color-blind readers, run against the panel's own surfaces (`#257de0` on white, `#338ced` on the dark surface; both pass every check, contrast at least 3:1). No colors by rank or by good and bad: the title says what is measured.
  - **The marks follow fixed rules:** bars 16px thick, square at the zero baseline and rounded at the data end; the value at the tip, one number; hairline gridlines at round ticks (rates every 25 %, time in about three steps of 1, 2, 2.5 or 5 times a power of ten, so their labels fit a narrow chart, never shorter than 100 ms); a processor with no data draws no bar and says why.
  - **HTML and CSS, not SVG:** a bar is an element whose width is its value as a percentage. Text stays at reading size on any screen, where a scaled SVG would shrink its labels on a phone; the layout is a CSS grid, and nothing runs in the browser (D-039).
  - **Accessible without seeing or hovering:** each chart is an image to screen readers, named with all its values ("Approval rate: alpha 50.0 %, bravo No answers, …"); hovering a bar shows what it is made of ("1 approved of 2 answers"), which the table also gives.
- **Reason:** the table of 12 columns answers every question but no question at a glance; which processor approves least, fails most or answers slowest should be visible before reading a number.
- **Rejected alternatives:**
  - **A charting library (Chart.js, ApexCharts):** JavaScript in a panel that runs none, for three bar charts.
  - **One stacked bar of outcomes per processor:** shows everything at once, but six colors for six outcomes, and rates are what the merchant compares.
  - **A latency histogram per processor:** its shape matters less than the p95, and the table below keeps every range.

## D-051 — The panel shows codes in words, and lists lead with what a person looks for

- **Status:** Accepted · 2026-12-21
- **Decision:**
  - **Codes in words:** statuses, circuit states and decline reasons are shown as words ("Partially refunded", "Half open", "insufficient funds"). The API keeps its codes (`PartiallyRefunded`, `insufficient_funds`): they are a contract; the panel is read by people. The status filter's options read the same way and still send the code.
  - **The payments list leads with amount and status,** then the creation time, what was refunded and the processor. On a phone the table scrolls sideways, so its first columns are the ones in view.
  - **The amount opens the payment:** it is the first column, so the link is in view on a phone too.
  - **A payment in the list is told apart by its id's last 8 characters** ("…eac2ee00"); hovering shows the whole id, and so does the payment's page. Not the first ones: ids are version 7 GUIDs, which start with their creation time, so payments made together share them.
  - **A page's explanation sits apart from what it explains,** and a table's note sits just under the table.
- **Reason:** the screenshots of every page, light and dark, desktop and phone, showed codes written as one word, a list whose first columns on a phone were a date and nothing else, and 36-character ids taking a third of the table.
- **Rejected alternatives:**
  - **Turning each table into cards on a phone:** a second layout to keep right for every table; the scrolling frame (D-047) keeps the table a table, and the column order puts what matters in view.
  - **Mapping each code to a hand-written label:** one more list to keep in step with the domain; splitting the code's words gives the same text for every code, new ones included.

## D-052 — The webhook page: the secret shown in the answer that creates it, deliveries sent again from the list

- **Status:** Accepted · 2026-12-21
- **Decision:**
  - **A Webhooks page** in the panel, on the API's endpoints (`/api/v1/webhook-endpoint`, `/api/v1/webhook-events`), with the panel's token like every other page:
    - setting, changing and removing the endpoint;
    - the deliveries, newest first, filtered by status, with their attempts, last answer and when;
    - sending again one that is done (succeeded, failed or skipped).
  - **The secret is shown in the answer to the form that creates the endpoint, and nowhere else.**
    - The panel's other forms redirect after they succeed, so a reload never sends them twice. This one cannot: after a redirect the secret would be gone, because the API gives it only once (D-029) and the panel never stores it.
    - It is the same choice as the API key at sign-up (D-039): the page warns to copy it now.
    - A reload sends the form again, which is harmless: the endpoint exists, so the API changes nothing and answers without the secret.
    - Every panel page is already `no-store` (D-039), so the browser does not keep it.
  - **Changing the URL keeps the secret** (the API's rule); the page says so.
  - **Removing the endpoint asks for a ticked box.** It stops the deliveries, and a new endpoint gets a new secret that the merchant's systems must learn. There is no JavaScript for a confirmation dialog, and a second page would be more than this needs.
  - **The panel checks only that the URL is whole, with http or https.** Which schemes and hosts are allowed is the API's rule (D-029). It allows http only in local work, which the store that will consume these webhooks needs.
  - **One form around the deliveries table:** each "Send again" button sends its own event's id as the button's value. Blazor needs a unique name per form, and one form per row would need as many names.
  - **A pending delivery has no button:** it goes out on its own, and the API refuses to send it twice at once (409).
  - **Every form a request may post is rendered whatever the page shows.** Blazor handles a post only if its form is on the page. The list or the endpoint may change after the page was opened (another tab, the delivery job), so the redeliver form wraps the list even when it is empty, and the remove form is kept for its own post when the endpoint is already gone. A load error shows in its own section instead of hiding the page.
- **Reason:** a merchant could set its endpoint and see its deliveries only through the API. The store that will consume these events needs a person to set the endpoint, keep its secret and send again what its server missed.
- **Rejected alternatives:**
  - **Keeping the secret in the session or a temporary cookie to show it after a redirect:** the secret would leave the server, and be stored where it was never meant to be.
  - **Showing the secret on every visit:** the API does not return it after creation (D-029), on purpose.

## D-053 — No AI attribution in the history

- **Status:** Accepted · 2026-12-24
- **Decision:** commits, PRs, issues, comments and docs never carry a `Co-Authored-By` trailer for an AI tool, or a "Generated with" line naming one (golden rule 9). The owner is the only author of the repository. Lines that tools such as release-please or Spring Initializr write about their own output are not AI attribution, and may stay.
- **Reason:** the owner answers for every change, and the history shows one author. This rule does not hide the AI review: the reviewer posts in the open, as the owner's own GitHub App, and its workflow is in the repository (D-007).

## D-054 — A merchant reference on payments

- **Status:** Accepted · 2026-12-24
- **Context:** a store, such as the demo [pc-parts-store](https://github.com/GabiAntico/pc-parts-store), knows a payment by its own order. Without a field for it, the store keeps a map from payment ids to orders, and the payments list cannot answer "which payments has order 123?".
- **Decision:**
  - **`reference`** is optional on `POST /api/v1/payments`. It has 1 to 64 visible ASCII characters with no spaces, so it is safe in a URL, a log line and a CSV cell. It is set when the payment is created and never changes.
  - **It is returned** in the payment and its list items, and **sent in every event** (`data.reference`). An event keeps its own copy, like the other fields it carries (D-028), so a webhook names the order without another call.
  - **`GET /api/v1/payments?reference=`** matches it exactly, served by a `(MerchantId, Reference)` index. On SQL Server the column uses a binary collation, as idempotency keys do (D-019), so `ORDER-1` and `order-1` are different on both databases.
  - **The panel** searches by it, shows it in the list, and links a payment to the others with its reference.
  - **Not unique:** an order paid again after a decline has two payments with its reference. Idempotency stays with `Idempotency-Key`.
  - **It is part of the request's fingerprint** (D-019): a key reused with another reference is `422 idempotency.key_reused`. Without a reference, the fingerprint is the one of 1.2.0 and earlier, so a key saved before the upgrade still matches its retries. With one, the canonical form starts with `v2` and length-prefixes its text fields, so no two requests share it.
  - **Not the processor's reference:** `ProcessorReference` (D-025) and the settlement file's `reference` are the processor's ids. This one is the merchant's.
- **Rejected alternatives:**
  - **Free-form metadata (key and value pairs):** more to validate, store and search, for one need.
  - **A unique reference per merchant:** it would refuse the second attempt to pay a declined order.
  - **Matching by prefix or ignoring case:** an exact match is what an order number needs, and it is the same on both databases.

## D-055 — Tokens that belong to one processor

- **Status:** Accepted · 2026-12-25
- **Context:** the plan is to add a real processor in test mode, Mercado Pago (plan #68). The card's number goes from its form, in the customer's browser, straight to it, and comes back as a one-use token that only it can charge. Until now any processor took any token, and the simulated ones approve every token they do not know: a card would look paid without anyone charging it.
- **Decision:**
  - **The token says whose it is:** `prefix:…`, where the prefix (2 to 10 lowercase letters) is in the processor's profile (`TokenPrefix`). The rest is the processor's business.
  - **Such a payment goes to that processor or nowhere.** The merchant's rules do not apply, because they choose among processors that could all charge it. There is no failover either, for the same reason.
  - **An unknown prefix goes nowhere,** so a token sent to an orchestrator without that processor's credentials ends as `Failed` (`no_processor_available`), never as a simulated approval.
  - **The other way round too:** such a processor never gets a token without its prefix, and a rule that names it is refused when it is saved.
  - **Its fee can be unknown** (`feeBasisPoints: null`): it depends on the merchant's own agreement, and it is never compared with another by price. Reconciliation then compares the captured amounts and not the fees. A processor that takes any token must have one.
- **Rejected alternatives:**
  - **A `processor` field in the payment request:** it could contradict the token, and a merchant that forgets it would still have its card approved by a simulator.
  - **Letting the simulated processors refuse the tokens they do not know:** `tok_approved` is only an example, and merchants of the demo may use any.
  - **Trying each processor until one accepts the token:** every other one would see a token that is not theirs.

## D-056 — Each processor's authorizations last their own time

- **Status:** Accepted · 2026-12-25
- **Context:** every authorization expired 7 days after it was made, a constant of the domain. Mercado Pago (plan #68) holds the funds of an order for less, 5 days. With the constant, a payment would look `Authorized` for two days after its processor had released the money, and its capture would fail.
- **Decision:**
  - **The processor's profile says how long it holds the funds** (`AuthorizationLifetime`, 7 days unless it says otherwise).
  - **The payment saves when its authorization expires** (`AuthorizationExpiresAt`), once, when it is authorized. It used to be worked out each time from the authorization time. A capture, the expiry job and the API all read the saved time.
  - The migration gives every payment already authorized the 7 days it had.
- **Reason:** the date is part of what the merchant was told, so a later change in a processor's profile must not move it. It also keeps the job's query simple: one comparison and one index, whatever the processors.
- **Rejected alternatives:**
  - **The shortest lifetime for everyone** (5 days): merchants of the other processors would lose two days for nothing.
  - **Working it out from the processor's profile when needed:** the job would need a query per lifetime, and a processor taken out of the configuration would leave its payments without an expiry.
- **Trade-off:** while a new version replaces the old one, the old one can still authorize a payment after the migration ran, and it does not save the new column. That payment would never expire by itself. It can still be captured or voided, so in this demo, with seconds of overlap and a simulated processor, it is accepted.

## D-057 — The processor's own id for a payment

- **Status:** Accepted · 2026-12-25
- **Context:** the simulated processors know an authorization by the attempt's id, which is also its idempotency key (D-025). Mercado Pago (plan #68) accepts that id as a reference and a key, but captures, cancels and refunds name **its** order id. It is also the id its panel shows.
- **Decision:**
  - **The answer to an authorization, or to a status query, can carry the processor's own id** (`ProcessorPaymentId`). It is saved with the attempt, and every capture, void, refund and status query sends it back next to the attempt's id. The adapter uses the one its processor wants.
  - **The attempt's id stays the idempotency key.** It exists before the call, so it is the one that survives a lost answer. A status query also says when the attempt started, for a processor whose search needs dates.
  - **A bad id never loses an answer:** one that is not 1 to 64 visible ASCII characters, or that differs from the one already saved, is logged and left out, and the payment keeps its outcome.
  - The API shows it in each attempt, and the panel under the processor's name, to find the payment on the other side.
- **Rejected alternatives:**
  - **Looking the payment up at the processor before each operation,** by the attempt's id: one more call each time, on a search that may lag behind a payment made a second ago.
  - **Replacing `ProcessorReference` with it:** it is not known until the processor answers, and reconciliation and the simulators match by the attempt's id.

## D-058 — Mercado Pago as a processor, in test mode

- **Status:** Accepted · 2026-12-25
- **Context:** the simulated processors show routing and failover, but nothing here had talked to a real one. The owner chose Mercado Pago in its test mode: a real API, real card forms and test cards, and no money.
- **Decision:**
  - **The Orders API** (`/v1/orders`), not `/v1/payments`: Mercado Pago calls the second one legacy and recommends the first for new integrations.
  - **Only with its access token** (`MercadoPago:AccessToken`). Without it the processor is not registered, so the demo, the tests and a clone of the repository work as before. The address is a constant: a setting could send the token somewhere else.
  - **A payment is one order.** The attempt's id is its external reference and its idempotency key. It is made with `capture_mode: manual`, so it only reserves the amount, and the capture is another call, as in every other payment here.
  - **The state of the order decides, not the HTTP status.** Reserved or collected is an approval; `failed` is a decline, whatever the status of the answer. Any state that is not final, or not known here, is a payment without a known outcome (`Unknown`), never a second try.
  - **Unavailable only when nothing can have been reserved:** the connection was never made, or the request was refused before an order existed (400, 401, 403, 404, 422, 429). A 409, a 423, a 5xx or an answer that cannot be read may hide an order.
  - **A lost answer is found by searching** the orders with the attempt's id, around the time of the attempt (D-057). An empty search counts as "not processed" only 10 minutes later, as with any processor (D-027).
  - **Mercado Pago refuses a repeated key (409) instead of repeating its answer,** so "is it done?" is always asked to the order:
    - A capture or a void has a new key each time, because an order can only be captured or cancelled once. When it is refused, the order is read, and it is confirmed only if it is already in that state.
    - A refund compares what the order has refunded with what it should have after this one (`RefundedInTotal`). A refund whose answer was lost is seen as done. Its key is a hash of the attempt and the merchant's key: two merchants may use the same key, and it can be longer than Mercado Pago's 128 characters.
  - **Nothing of an answer is logged but its status, its error codes and its request id.** The rest has data of the payer and the card.
  - **Reconciliation leaves it out** (`PublishesSettlementFiles` in the profile).
- **Rejected alternatives:**
  - **Mercado Pago's .NET SDK:** one more dependency, with its own retries and global configuration, for six calls. What matters here is telling "not charged" from "not known", and that needs the raw answers.
  - **Capturing at once** (`capture_mode: automatic`): merchants here authorize first and capture when they accept the order.
  - **Its webhooks:** the orchestrator starts every change, and the status query covers a lost answer. A change made by hand in Mercado Pago's panel is not seen.
- **Not confirmed yet:** the documentation does not show the body of a rejected card's answer, nor the refunds inside an order. The adapter treats what it does not understand as not known. It will be checked against the sandbox with the owner's test credentials, before a release (plan #68).
