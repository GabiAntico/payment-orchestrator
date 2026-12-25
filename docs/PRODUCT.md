# Product: Payment Orchestrator

What the system does and the business rules it must respect. The reasoning behind each technical choice lives in [`DECISIONS.md`](DECISIONS.md).

## The problem

A merchant that sells online usually integrates one payment processor. That has three costs:

- **Outages are lost sales.** When the processor is down, every payment fails.
- **Price.** Processors charge different fees, and the cheapest one is not always the most reliable.
- **Integration effort.** Integrating a second processor means a second API, a second set of states and a second settlement file to reconcile.

A **payment orchestrator** solves this: the merchant integrates one API once, and the orchestrator decides which processor handles each payment, fails over when a processor is down, and reconciles what every processor says it settled.

## Actors

| Actor                     | How it interacts                                                                                     |
| ------------------------- | ---------------------------------------------------------------------------------------------------- |
| **Merchant (API client)** | Calls the REST API with its API key: creates, captures, voids and refunds payments. Receives webhooks. |
| **Merchant (panel user)** | Signs in to the Blazor panel (JWT): payments, routing rules, processor metrics, reconciliation, webhooks.|
| **Processors**            | Simulated (see below). They authorize, capture, void and refund, and publish a daily settlement file. Mercado Pago can be added in its test mode. |

Customers never talk to the orchestrator directly: the merchant sends a **payment method token**, never a card number.

## Simulated processors

The orchestrator talks to simulated processors behind an `IPaymentProcessor` interface. One real processor is behind it too, in test mode (see "Mercado Pago, in test mode"). Each has a different personality, so routing decisions matter:

| Processor   | Currencies | Fee           | Behavior                                                         |
| ----------- | ---------- | ------------- | ---------------------------------------------------------------- |
| **Alpha**   | ARS, USD   | 1.9 %         | Cheapest, but unreliable: is unavailable or times out now and then. |
| **Bravo**   | ARS, USD   | 2.9 % + 0.30 USD or 250 ARS | Expensive and reliable.                                          |
| **Charlie** | USD only   | 2.4 %         | Mid price, only for USD.                                         |

Outcomes are deterministic for a given test token, so tests and demos are repeatable. Failure rates can be configured to show failover live.

Each simulated processor keeps **its own records** of what it did: authorizations, captures, voids and refunds (D-032). They are written in their own transactions, apart from the orchestrator's, as a real processor's database would be. They answer status queries, after a restart too, and produce the settlement files used by reconciliation.

| Test token                        | Processor outcome                                    |
| --------------------------------- | ---------------------------------------------------- |
| `tok_declined_insufficient_funds` | Declined, reason `insufficient_funds`                |
| `tok_declined_card_blocked`       | Declined, reason `card_blocked`                      |
| `tok_processor_unavailable`       | Unavailable before processing: nothing was charged   |
| `tok_processor_timeout`           | Timeout, but the processor did authorize it: the status query resolves it to `Authorized` |
| `tok_processor_timeout_not_processed` | Timeout, and the processor never processed it: the status query resolves it to `Failed` |
| `tok_alpha_unavailable` (or `bravo`, `charlie`) | Unavailable at that processor only: the next one approves (failover) |
| `tok_alpha_timeout` (or `bravo`, `charlie`)     | Timeout at that processor only, which did authorize it: `Unknown`, then resolved to `Authorized` |
| `tok_settlement_missing`          | Approved; once captured, the processor leaves the capture out of its settlement file (see "Reconciliation") |
| `tok_settlement_amount_mismatch`  | Approved; the processor settles the capture for 1.00 more                |
| `tok_settlement_fee_mismatch`     | Approved; the processor keeps a fee 1.00 higher than its rate on the capture |
| Any other token (`tok_approved`)  | Approved, unless it belongs to one processor (`prefix:…`, see "Routing") |

## Mercado Pago, in test mode

With a test access token (`MercadoPago:AccessToken`), the orchestrator also has the processor `mercadopago`, through Mercado Pago's Orders API (D-058). **It is only for its test mode: the owner enters test credentials, and no money moves.** Without the token it does not exist, and nothing else changes.

- **Credit cards in ARS, in one payment.** Its fee is not known here (`feeBasisPoints: null`).
- **The card's number never reaches the orchestrator.** Mercado Pago's form, in the customer's browser, changes it for a one-use token. The merchant sends `mp:<card brand>:<token>`, with the brand as Mercado Pago names it (`mp:visa:…`, `mp:master:…`). Such a payment goes only there (see "Routing").
- **Its declines** use the simulated processors' reasons when they mean the same (`insufficient_funds`, `card_blocked`), and Mercado Pago's own otherwise (`rejected_by_issuer`, `high_risk`…). A malformed or used token is `invalid_card_token`.
- **A payment under review is `Unknown`** until Mercado Pago decides: the status query settles it.
- **An authorization lasts 5 days**, not 7.
- **It is not reconciled:** it publishes no settlement file in the format used here.

## Money

- Amounts are **minor units** (`long`, cents) plus an **ISO 4217** currency code. Never `double` or `float`.
- Supported currencies: `ARS` and `USD`.
- Every operation on an amount checks the currency: adding ARS to USD is an error, not a conversion.

## Payment lifecycle

```mermaid
stateDiagram-v2
    [*] --> Pending
    Pending --> Authorized
    Pending --> Declined
    Pending --> Failed: no processor available
    Pending --> Unknown: ambiguous processor response
    Unknown --> Authorized: resolved by status query or reconciliation
    Unknown --> Declined: resolved by status query or reconciliation
    Unknown --> Failed: the processor confirms it never processed it
    Authorized --> Captured
    Authorized --> Voided
    Authorized --> Expired: not captured in time (7 days)
    Captured --> PartiallyRefunded
    Captured --> Refunded
    PartiallyRefunded --> PartiallyRefunded: another partial refund
    PartiallyRefunded --> Refunded
```

- The state machine lives in the domain. An invalid transition fails with a clear error and changes nothing. Every broken rule has a stable error code (for example `payment.invalid_transition`, `payment.refund_exceeds_captured_amount`), so clients can react to it.
- **Capture is total** (partial capture is out of scope). **Refunds can be partial**, and the sum of refunds can never exceed the captured amount.
- An authorization that is not captured within **7 days** expires, or sooner if its processor holds the funds for less time (D-056). The payment says when, in `authorizationExpiresAt`. A background job marks it `Expired` at startup and every 15 minutes (D-022); a capture after that time fails even before the job runs.
- **A payment can carry the merchant's own `reference`**, such as an order number. It is optional, 1 to 64 visible ASCII characters with no spaces, and it never changes. It is returned with the payment, sent in every one of its events, and matched exactly by `GET /api/v1/payments?reference=`. It is not unique: an order paid again after a decline has two payments with its reference (D-054).
- Merchants capture (`POST /api/v1/payments/{id}/capture`) or void (`POST /api/v1/payments/{id}/void`) an Authorized payment. The change is saved only when the processor confirms it; otherwise nothing changes and the answer is `503` (`processor_unavailable`), safe to retry.
- Merchants list their payments with `GET /api/v1/payments`, newest first: by status, processor, reference and days of creation (UTC), a page at a time. Each item has the payment's amounts, status and processor; `GET /api/v1/payments/{id}` adds its attempts and its refunds, oldest first (D-038, D-040).
- Merchants refund a captured payment with `POST /api/v1/payments/{id}/refunds` (amount and currency, and an `Idempotency-Key`, which works as for payments). A refund is saved only when the processor confirms it (D-021).
- A broken rule answers `409 Conflict` when it is about the payment's current state (for example, capturing a payment that is not Authorized) and `422 Unprocessable Entity` otherwise, with the rule's `code`. Two requests changing the same payment at once cannot both win: the second gets `409` (`concurrency_conflict`) (D-020).

## Idempotency

`POST /api/v1/payments` requires an `Idempotency-Key` header (1 to 255 visible ASCII characters without spaces, unique per payment; a UUID or the merchant's order id). Keys belong to each merchant and are compared exactly (D-019):

- Same merchant, same key, same body → the same payment is returned (`201`, with `Idempotent-Replayed: true`) and nothing is charged again.
- Same merchant, same key, different body → `422 Unprocessable Entity` (`idempotency.key_reused`).
- A request with the same key that is still being processed → `409 Conflict` (`idempotency.key_in_use`) with `Retry-After`.
- A request that stopped before saving the processor's answer (a crash) is treated as abandoned after 2 minutes: the next retry gets the payment as `Unknown`, because the processor may have charged.

A payment the processor declines is still created, with status `Declined` and the reason: the request worked, the issuer said no.

The orchestrator also sends its own id to the processor as the processor's idempotency key: the **attempt id**, which the payment keeps as its `ProcessorReference` and sends with every capture, void and refund (D-025). Retries toward a processor can never charge twice either.

## Routing

Each payment is routed by the merchant's **routing rules**, evaluated in order. A rule has conditions (currency, amount range) and an ordered list of processors. Without a matching rule, the default is: processors that support the currency, cheapest first.

Merchants manage their rules with `GET` and `PUT /api/v1/routing-rules` (D-024):

- `PUT` replaces every rule at once, in order; an empty list goes back to the default route.
- A rule has an optional currency, an optional amount range in minor units (inclusive; it needs a currency, because 100 ARS and 100 USD are different amounts), and 1 to 5 processors. A merchant has at most 20 rules.
- Rules are checked when they are saved: an unknown processor (`routing.unknown_processor`), or one that does not accept the rule's currency (`routing.processor_does_not_accept_currency`), is a `422`, and the saved rules stay as they were.
- When a payment is routed, the rule's processors that are no longer configured or do not accept the payment's currency are skipped. If none is left, the payment takes the default route instead of failing.
- `GET` sends the rules' revision as an `ETag` (`"0"` before any rules are saved, then one more per save). `PUT` with `If-Match` set to it replaces the rules only if nobody replaced them since; otherwise it answers `412` (`stale_revision`) and changes nothing. Without `If-Match`, `PUT` replaces whatever is saved (D-041).

The processor a payment is sent to is stored on it (`processor` in the API): only that processor captures, voids and refunds it, even if routing would choose another one today. `GET /api/v1/processors` lists the processors, their currencies, fees and circuit state. The first processor of the route is tried, and the next one only when it refused before processing (D-025). `GET /api/v1/processors/metrics` reports how each processor did with the merchant's payments over some days: attempts by outcome, approval and failure rates, failovers, and latency as a histogram with its p95 (D-042).

A **circuit breaker** per processor skips a processor that keeps failing, for a short cool-down, instead of making every payment wait for it to time out (D-026):

- 5 consecutive failures (Unavailable, timeout or error) open the processor's circuit: new payments skip it for 30 seconds. A decline is not a failure: the processor answered.
- Then one trial payment goes to it (half-open). If it answers, the circuit closes; if not, it opens again for another 30 seconds.
- When every processor of a route is skipped, the payment is `Failed` (`no_processor_available`) without calling any. Nothing was charged.
- Only new payments are affected: capture, void and refund always go to the payment's processor.
- `GET /api/v1/processors` shows each circuit (`Closed`, `Open`, `HalfOpen`). Circuits live in memory, one set per API instance.

**A token can belong to one processor** (D-055). A processor whose card form runs in the customer's browser makes its own tokens, and only it can charge them. They are written `prefix:…`, with the processor's prefix. A payment with one goes to that processor alone: rules do not apply to it, there is no failover, and when the processor is not configured or does not accept the currency the payment is `Failed` (`no_processor_available`). Any other token never reaches such a processor, and a rule that names it is a `422` (`routing.processor_takes_only_its_own_tokens`).

## Failover: never charge twice

Every call to a processor is recorded as a **payment attempt** (processor, outcome, latency). Attempts are saved before the processor is called and shown, in order, in the payment's `attempts`. A processor that has its own id for the payment gives it with its answer, and the attempt shows it as `processorPaymentId` (D-057). The domain refuses a new attempt unless the previous one was Unavailable, and no attempt starts when it could still be running after the idempotency key counts as abandoned (2 minutes, D-019). What happens after a failed attempt depends on whether the processor could have charged the customer:

| Processor response                                   | Could it have charged? | What the orchestrator does                                                    |
| ---------------------------------------------------- | ---------------------- | ----------------------------------------------------------------------------- |
| Approved                                             | Yes                    | Payment → `Authorized`.                                                       |
| Declined (insufficient funds, card blocked…)         | No                     | Payment → `Declined`. **No failover**: it is the issuer's decision, not an outage. |
| Unavailable before processing (connection refused, explicit "unavailable") | No                     | **Fail over** to the next processor in the route.                             |
| Timeout, or error after the request was accepted     | **Unknown**            | Payment → `Unknown`. **No failover**. Resolved later by a status query or by reconciliation. |
| Every processor in the route unavailable             | No                     | Payment → `Failed`.                                                           |

Failing over after a timeout is the classic double-charge bug: the first processor may have approved the payment even though its answer never arrived.

### Resolving `Unknown` payments

A background job asks the processor what it did with each `Unknown` payment, by the id of its latest attempt (D-027). It runs every minute and asks about a payment from one minute after its last change.

| The processor says          | The payment becomes                                                                 |
| --------------------------- | ----------------------------------------------------------------------------------- |
| Approved                    | `Authorized`, counted from when its latest attempt started, so it never expires later than at the processor. |
| Declined                    | `Declined`, with the issuer's reason.                                               |
| Never processed (not found) | `Failed` (`not_processed`), but only 10 minutes after the attempt started: before that, the request may still be on its way. |
| Still processing, no answer, or its circuit is open | Stays `Unknown`: asked again at the next run.                     |

A payment that stays `Unknown` is also resolved by reconciliation, with the processor's settlement file.

## Webhooks

Every status change writes an **event** to an outbox table in the same database transaction as the change (D-028). A saved change always has its event, and an event never describes a change that was not saved.

- **Types:** `payment.` and the new status in snake_case: `payment.authorized`, `payment.declined`, `payment.failed`, `payment.unknown`, `payment.captured`, `payment.voided`, `payment.expired`, `payment.partially_refunded` and `payment.refunded`.
- **Content:** each event has a unique `id`, a `number` (1, 2, 3… per payment, in the order the changes happened) and the payment right after the change (`data`), with its `reference` when it has one.
- **Not events:** failing over is not a status change, so a failed-over payment has a single `payment.authorized` event. A change the processor did not confirm is not saved, so it has no event.
- **Where to see them:** `GET /api/v1/payments/{id}/events` lists a payment's events, oldest first.

A merchant sets where it receives them with `PUT /api/v1/webhook-endpoint` (D-029). The URL must use https and point to a public host: private networks are refused, so no merchant can make the orchestrator call internal services. The first call answers with the endpoint's **secret**, shown only then.

A background service delivers each event to that URL as a `POST`, a few seconds after it happens (D-030):

- **The body** is the event exactly as `GET /api/v1/payments/{id}/events` shows it.
- **Signed** as the [Standard Webhooks](https://www.standardwebhooks.com/) specification says, so its libraries can verify it. The headers are:
  - `webhook-id`: the event's id, the same on every attempt;
  - `webhook-timestamp`: when the attempt was made, in Unix seconds;
  - `webhook-signature`: `v1,` and the base64 HMAC-SHA256 of `{id}.{timestamp}.{body}`, keyed with the secret.
  - A receiver checks the signature, and rejects timestamps more than a few minutes old to stop replays.
- **Delivered at least once:** an event can arrive twice, for example when the endpoint answered but the answer was lost. Receivers drop repeats by `webhook-id`.
- **Not in order:** a retried event can arrive after a later one. The event's `number` gives each payment's order.
- **A success** is a `2xx` answer within 10 seconds. Anything else is a failed attempt, redirects included: they are not followed.
- **Retries:** up to 8 attempts, after 1 min, 5 min, 30 min, 2 h, 5 h, 8 h and 8 h, each with up to 10% of random delay. The last one comes about a day after the first. Then the delivery is **dead**: no more attempts are made on their own.
- Events of a merchant without an endpoint are **skipped**, and are not sent if it sets one later.

A merchant follows its deliveries with `GET /api/v1/webhook-events` (newest first; filter with `?status=Failed` to find the dead ones) and `GET /api/v1/webhook-events/{eventId}` (D-031). Each one shows its status, attempts, next attempt, and the last answer or error. `POST /api/v1/webhook-events/{eventId}/redeliver` sends an event again with a new set of 8 attempts and the same `webhook-id`: after fixing an endpoint, or when a delivered event was lost on the merchant's side.

## Reconciliation

Every simulated processor publishes a daily **settlement file** (CSV, D-033), made from its own records: one line per capture or refund it did that day (UTC). Authorizations and voids move no money, so they are not in it.

```
reference,authorization_id,type,amount,currency,fee,settled_at
01a28a00-…-0001,01a28a00-…-00a1,capture,1050,USD,20,2031-03-10T14:30:00.0000000Z
01a28a00-…-0002,01a28a00-…-00a1,refund,300,USD,0,2031-03-10T15:02:11.0000000Z
```

- `reference` is the processor's own id for the operation; `authorization_id` is the attempt id the orchestrator sent (the payment's processor reference).
- Amounts and fees are in minor units, always positive. A capture's fee is the processor's rate; a refund has none.
- In Development, `GET /simulator/{processor}/settlements/{yyyy-MM-dd}` shows a file. It is what a processor would publish, not part of the orchestrator's API, so it exists only there.

A reconciliation job (every hour) compares each processor's file of every past day with the orchestrator's records, and saves what it finds (D-034). A day is reconciled once, at least an hour after it ended, and the last 7 days are caught up after an outage. It reports:

| Discrepancy                  | Meaning                                                              |
| ---------------------------- | -------------------------------------------------------------------- |
| Missing in our records       | The processor settled something the orchestrator does not know about. |
| Missing in settlement        | The orchestrator captured a payment the processor did not settle.     |
| Amount or currency mismatch  | Both sides know the payment, with different amounts.                 |
| Fee mismatch                 | The processor charged a different fee than its agreed rate. Not checked when the rate is not known here (`feeBasisPoints: null`). |
| Status mismatch              | The processor settled a capture of a payment the orchestrator has as voided, expired, authorized or unknown (D-035). |

The two sides record an operation a moment apart, so midnight can fall in between: a capture the processor settled at 23:59:59 and the orchestrator saved at 00:00:01 is no discrepancy. Captures match by authorization; refunds, which share no id, by authorization and amount.

A status mismatch is money the processor moved while the orchestrator says it did not. It happens when a capture and a void race and both reach the processor (D-020): the void saves, but the processor captured too. It also happens when a capture's answer is lost and the merchant never retries: the payment stays `Authorized`.

The settlement test tokens (see "Simulated processors") make the simulator settle a capture wrong on purpose, so the demo has something to find. Its own records stay right; only the file is wrong.

A merchant sees the discrepancies about its own payments (D-036):

- `GET /api/v1/reconciliation/discrepancies`, newest settlement day first. Filter with `kind` (for example `?kind=StatusMismatch`), `processor`, and settlement days `from` and `to` (inclusive, `yyyy-MM-dd`); page with `after` and `limit` (1 to 100, 20 by default).
- `GET /api/v1/reconciliation/discrepancies/{id}` reads one. Another merchant's gets `404`.
- Each one shows the processor and day of the file, both sides' amounts, the fees for a fee mismatch, and the payment's status for a status mismatch.
- A discrepancy about an authorization the orchestrator has no payment for belongs to no merchant. It stays in the database for the operator.

## Merchants

- A merchant **registers** with a name (1 to 100 characters, trimmed) through `POST /api/v1/merchants` and receives its **API key once**, in that response. The orchestrator keeps only a hash of the key and its first 12 characters (`po_test_` plus 4), so a merchant can tell which key is in use.
- Registration is open so that anyone can try the demo. A real orchestrator would onboard merchants after a review (KYC); that is out of scope.
- Every other API call sends the key in the `X-Api-Key` header. A missing or invalid key gets `401 Unauthorized`.
- `GET /api/v1/merchants/me` returns the merchant the key belongs to, never the key.
- `GET /api/v1/overview` sums up the merchant's activity over some UTC days (by default the last 7): the payments created on them, by their status now; the approval rate by payment (approved ÷ approved and declined); per currency, the money held (authorized, not captured yet), captured and refunded; and the discrepancies of those settlement days (D-048).
- **Panel users** (D-037): `POST /api/v1/auth/sign-up` with `merchantName`, `email` and `password` (12 to 128 characters) registers a merchant together with its first panel user, and returns the API key once, as above. One account per email, however it is typed; a second one gets `409` (`account.email_taken`).
- `POST /api/v1/auth/token` with the email and password returns an **access token** (a JWT, valid for 1 hour, no refresh tokens). Every other call accepts it as `Authorization: Bearer {token}`, instead of the API key: both act as the same merchant. A wrong email or password gets the same `401` (`auth.invalid_credentials`), so the answer never tells whether an email has an account.
- **The panel** (D-039), at `http://localhost:8081` in Docker Compose: it follows the system's light or dark theme and works on a phone (D-047). A person signs up (and sees the API key once) or signs in with an email and a password, and lands on an overview of the last 7 days: totals, what needs attention, payments by status and the latest ones (D-049). The payments page lists the merchant's payments, newest first, filtered by status and days, a page at a time. Each payment opens its detail (attempts, refunds, status changes), where a captured payment can be refunded: the same form sent twice refunds once (D-040). The routing page edits the rules (add, move, remove, then save) and shows the processors with their fees and circuit state; rules saved by someone else while editing are shown, never overwritten (D-041). The metrics page shows, per processor and period, attempts by outcome, approval and failure rates, failovers and time to answer (D-042). The reconciliation page lists what reconciliation found about the merchant's payments, explained, each linked to its payment (D-043). The webhooks page sets the endpoint (its secret shown once, in the answer that creates it), lists the deliveries with their attempts and last answer, and sends again one that is done (D-052). The session lasts as long as the token: after an hour, the panel asks to sign in again.

## Multi-merchant

Every merchant sees only its own payments, rules, webhooks and reconciliation results. Every query filters by merchant.

## Security and compliance

- **No card data, ever.** Payments carry a test payment method token. A real system would need PCI DSS compliance to store or transmit card numbers; this project stays out of that scope on purpose.
- **API keys** are random, high-entropy strings shown once; only their hash is stored (D-016).
- **Panel passwords** are hashed with PBKDF2 (HMAC-SHA512, random salt, 100,000 iterations); the panel's tokens are JWTs signed with HMAC-SHA256 and a key from the environment (D-037).
- **The panel** keeps the access token in an encrypted, HTTP-only cookie, never readable by the page's scripts; its forms carry an antiforgery token, and its pages are never cached or framed (D-039).
- **Rate limiting** (D-017): 100 calls per minute per merchant, 10 anonymous calls per minute per client IP; beyond that, `429 Too Many Requests` with `Retry-After`.
- **Secrets** come from environment variables or User Secrets, never from the repository.

## Out of scope

Real money and production credentials (Mercado Pago is used in its test mode only), debit cards and installments, partial captures, currency conversion, 3-D Secure, chargebacks and disputes, microservices, Kubernetes, Azure, Blazor WebAssembly.
