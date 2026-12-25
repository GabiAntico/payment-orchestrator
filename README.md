# Payment Orchestrator

A small payment orchestrator built with .NET 11, ASP.NET Core, EF Core and Blazor.

Merchants integrate one API. Each payment is routed among several (simulated) payment processors by cost and availability, fails over without ever charging twice, notifies the merchant through signed webhooks, and is reconciled against each processor's settlement file.

> **Live demo:** the [merchant panel](https://payment-orchestrator-panel.onrender.com) and the [API reference](https://payment-orchestrator-api-lx5u.onrender.com/scalar). They run on free plans: after 15 minutes without visits the first page takes about a minute.

> **Status:** work in progress. See [`docs/PRODUCT.md`](docs/PRODUCT.md) for the business rules and [`docs/DECISIONS.md`](docs/DECISIONS.md) for the design decisions.

## How it fits together

```mermaid
flowchart LR
    staff([Merchant's staff]) -->|browser| panel[Merchant panel<br/>Blazor, static SSR]
    system([Merchant's system]) -->|X-Api-Key| api
    panel -->|Bearer token| api[Payment API<br/>ASP.NET Core]
    api --> db[(SQL Server or<br/>PostgreSQL)]
    api -->|route, fail over| processors[Simulated processors<br/>alpha · bravo · charlie]
    subgraph jobs [Background jobs in the API]
        webhooks[Webhook delivery<br/>outbox]
        resolution[Unknown payments<br/>and expiry]
        reconciliation[Daily reconciliation]
    end
    api --- jobs
    webhooks -->|signed POST| receiver([Merchant's webhook endpoint])
    reconciliation -->|settlement files| processors
```

- The **API** is the only way in: the panel is one more client of it (D-039). Clean Architecture: Domain, Application, Infrastructure, Api (D-002).
- **Payments** are routed by rules and cost, and fail over only when the processor surely did not charge (D-023 to D-026).
- **Webhooks** are written in the same transaction as the payment (outbox) and delivered with retries and signatures (D-028 to D-031).
- **Reconciliation** compares each processor's daily settlement file with the orchestrator's records (D-034).

## Run it locally

Requires only [Docker](https://docs.docker.com/get-docker/).

```bash
cp .env.example .env          # then set MSSQL_SA_PASSWORD
docker compose up --build
```

- Merchant panel (sign up, sign in, see your payments and refund them): http://localhost:8081
- API reference (try the endpoints from the browser): http://localhost:8080/scalar
- Health: http://localhost:8080/health (liveness) and http://localhost:8080/health/ready (readiness: the database answers)

**Mercado Pago (optional):** with the access token of your *test* credentials in `MERCADOPAGO_ACCESS_TOKEN`, the API also has a real processor in its test mode, `mercadopago`. It takes the tokens made by Mercado Pago's card form ([`docs/PRODUCT.md`](docs/PRODUCT.md#mercado-pago-in-test-mode)).

`docker compose down` stops everything; add `-v` to delete the database and the panel's session keys as well.

### Try it

1. In Scalar, call `POST /api/v1/merchants` with `{ "name": "My Store" }`. The response has your `apiKey`: it is shown only once.
2. Set it as the `ApiKey` authentication in Scalar (it is sent as the `X-Api-Key` header).
3. Call `GET /api/v1/merchants/me`. People sign in another way: `POST /api/v1/auth/sign-up` registers a merchant with an email and a password, and `POST /api/v1/auth/token` returns a token to send as `Authorization: Bearer` instead of the key (the `PanelToken` authentication in Scalar).
4. Call `POST /api/v1/payments` with an `Idempotency-Key` header (any unique value, such as a UUID) and `{ "amount": 1050, "currency": "USD", "paymentMethodToken": "tok_approved" }`. Send it again with the same key: you get the same payment back, not a second one. Other test tokens decline or fail the payment ([`docs/PRODUCT.md`](docs/PRODUCT.md#simulated-processors)).
5. Call `POST /api/v1/payments/{id}/capture` with the payment's id: it becomes `Captured`. Capturing it again gets a `409` with the code `payment.invalid_transition`. A new payment can be voided instead (`/void`). `GET /api/v1/payments` lists your payments, newest first (`?status=Captured` for the captured ones).
6. Call `POST /api/v1/payments/{id}/refunds` with an `Idempotency-Key` and `{ "amount": 300, "currency": "USD" }`: the payment becomes `PartiallyRefunded`. Asking for more than what is left gets a `422` with the code `payment.refund_exceeds_captured_amount`.
7. Call `PUT /api/v1/routing-rules` with `{ "rules": [{ "currency": "USD", "minAmount": 50000, "processors": ["bravo", "charlie"] }] }`. A new USD payment of 500.00 or more then shows `"processor": "bravo"`; smaller ones still go to `alpha`, the cheapest. `GET /api/v1/processors` lists the processors.
8. Create a payment with the token `tok_alpha_unavailable`: alpha is down, so it fails over to charlie, and `attempts` shows both calls. With `tok_alpha_timeout` it stays `Unknown` instead: alpha may have charged, so no other processor is tried.
9. Create 5 payments with `tok_alpha_unavailable`: `GET /api/v1/processors` then shows alpha's circuit `Open`, and new payments go straight to charlie, with a single attempt. After 30 seconds the next payment tries alpha again.
10. Create a payment with `tok_processor_timeout`: it is `Unknown`. About a minute later the resolution job asks the processor, which did authorize it, and the payment becomes `Authorized`. With `tok_processor_timeout_not_processed` it becomes `Failed` after 10 minutes.
11. Call `GET /api/v1/payments/{id}/events` for any of these payments: each status change is an event, numbered in order. The `Unknown` payment of step 10 shows `payment.unknown` and then `payment.authorized`.
12. Call `PUT /api/v1/webhook-endpoint` with `{ "url": "https://example.com/hooks" }`: the answer has the endpoint's `secret`, shown only this once. A URL like `https://169.254.169.254/` is refused with `webhook.invalid_url` outside Development.
13. Point the endpoint to a receiver of your own (in Development, `http://host.docker.internal:<port>/` works from Docker Compose) and create a payment: within a few seconds it receives a `POST` with the `webhook-id`, `webhook-timestamp` and `webhook-signature` headers. If the receiver is down, the API logs a warning for each failed attempt and retries on the schedule in PRODUCT.
14. Call `GET /api/v1/webhook-events?status=Failed` to see the deliveries that ran out of attempts, and `POST /api/v1/webhook-events/{eventId}/redeliver` to send one again once the receiver is back. The panel's Webhooks page does the same from the browser.
15. Open `http://localhost:8080/simulator/alpha/settlements/<today, yyyy-MM-dd>`: the settlement file of the processor `alpha`, with today's captures and refunds and their fees (Development only). Payments made with `tok_settlement_amount_mismatch` or `tok_settlement_fee_mismatch` and captured show a wrong amount or fee there; one made with `tok_settlement_missing` and captured is missing.
16. The next day, an hour after midnight UTC, the reconciliation job compares that file with the orchestrator's records and saves the run and its discrepancies (tables `ReconciliationRuns` and `ReconciliationDiscrepancies`).
17. Call `GET /api/v1/reconciliation/discrepancies` to see what it found about your payments (`?kind=StatusMismatch` for the payments the processor captured although the orchestrator voided them).
18. Open the panel at `http://localhost:8081` and sign up: it shows your API key once. Set it in Scalar (step 2) and create payments with any token of step 4, then capture one (step 5): the overview counts them and shows what needs attention; the payments page lists them, and each one opens its attempts, refunds and events. Refund the captured one from there with an amount such as `2.50`; sending the same form twice refunds once. The routing page edits the routing rules of step 7 and shows the processors. The metrics page shows how each processor did: try `tok_alpha_unavailable` and `tok_declined_insufficient_funds` (step 4) to see failovers and declines. The reconciliation page shows the discrepancies of step 17.

## Deploy (Render + Neon)

The public demo runs on Render's free plan, as two Docker web services described in [`render.yaml`](render.yaml), with the database on Neon's free plan (D-046). Render deploys `main`, so each release goes live.

1. **Neon:** create a project with PostgreSQL 17 in AWS US East (N. Virginia), next to Render's Virginia region. In *Connect*, turn connection pooling off and build an Npgsql connection string from the parts shown: `Host=<host>;Database=<database>;Username=<user>;Password=<password>;SSL Mode=Require`.
2. **Render:** *New* → *Blueprint*, connect this repository, branch `main`. Render reads `render.yaml` and asks for two values:
   - `ConnectionStrings__PaymentOrchestrator`: the connection string of step 1.
   - `PanelApi__BaseUrl`: `https://example.invalid/` for now. The API's address does not exist yet, and guessing it is unsafe: when a name is taken Render adds a suffix, and the plain name may be someone else's service, which would then receive the panel's sign-ins.

   Render generates `PanelTokens__SigningKey` itself; nobody needs to see it.
3. Wait for both deploys: the API runs the migrations when it starts. Copy the API's address from its page in Render (for example `https://payment-orchestrator-api-xxxx.onrender.com`) and check it is yours: `/health/ready` answers `Healthy` and `/scalar` shows this API. Then set it, with a trailing slash, as the panel's `PanelApi__BaseUrl` in its *Environment*.
4. Open the panel at the address on its page in Render, and the API reference at the API's `/scalar`.

On the free plan a service sleeps after 15 minutes without traffic, and the first request after that takes about a minute. The background jobs run only while the API is awake; reconciliation catches up on the days it missed. A restart signs people out of the panel (D-044).

## License

[MIT](LICENSE)
