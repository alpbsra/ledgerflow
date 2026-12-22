# ADR 0005: Payment lifecycle

## Status
Accepted (2026-12-22). Refunds, partial capture and request-level versioning (ETag) are
left for later decisions.

## Context
A payment is not one step. The bank first answers whether the money can be taken
(authorization) and the money is taken later (capture), sometimes in the same message.
The answer arrives asynchronously, through the payment provider, and providers retry
their callbacks. Every change must be explainable afterwards, for support, disputes and
record-keeping rules, and two requests must never be able to change the same payment
based on stale data. These rules are expensive to change once payments exist.

## Decision
- **Model:** authorize then capture. A one-step "sale" is the same model with the capture
  following immediately; a capture mode setting can be added later.
- **States and transitions:** one static table in `Payment` is the only source of the rules.

  | From | Allowed to |
  |---|---|
  | `Created` | `Pending` |
  | `Pending` | `Authorized`, `Failed` |
  | `Authorized` | `Captured`, `Voided` |
  | `Captured`, `Voided`, `Failed` | none (final) |

  `Created` means saved but not yet sent to the provider; `Pending` means sent and waiting
  for the bank's answer. Method names say who decided: `Submit`, `Capture` and `Void` are
  our actions; `MarkAuthorized` and `MarkFailed` record the provider's answer.
- **Refunds:** a separate entity linked to a payment, built with the Ledger. There is no
  `Refunded` status, because a payment can have several and partial refunds.
- **History:** an append-only `payment_status_changes` table, one row per transition, saved
  in the same `SaveChanges` as the status change. Each row has a per-payment `Sequence`,
  unique together with `PaymentId`, so the order never depends on timestamps. A payment that
  will be changed is always loaded with its history.
- **Provider reference:** our payment id is sent to the provider as the merchant reference;
  the provider's own id is stored as `ProviderReference` (unique) and used to match callbacks.
- **Use cases:** `PaymentService` holds create, capture, void and apply-provider-result, and
  returns results (`Ok`, `NotFound`, `NotAllowed`, `AlreadyApplied`, `Conflict`) instead of
  throwing for expected outcomes. The same service will serve the queue consumer and the saga.
- **Endpoints, by caller:** clients create payments and poll `GET /payments/{id}`; our own
  system calls `POST /payments/{id}/capture` and `/void`; the provider calls
  `POST /payment-provider/callbacks`. A callback that is a duplicate or no longer valid gets
  200 and is logged, so the provider stops retrying; only an unknown reference gets 404.
- **Concurrency:** optimistic, with Postgres `xmin` as the row version (a shadow property;
  no schema change). On a conflict the service retries the whole decision once, after
  clearing the change tracker, then returns `Conflict` (409). A unique violation on the
  history sequence is treated as the same conflict. The callback answers `Conflict` with
  409 on purpose, so the provider retries.
- **Errors:** invalid moves are 409 ProblemDetails; every error response has a `traceId`.

## Alternatives considered
- **Sale only (no authorize/capture split):** simpler, but cannot express capture on
  shipment, and every compensation becomes a refund instead of a free void.
- **A `Refunded` status on `Payment`:** breaks as soon as a second or partial refund exists.
- **Recording history in logs, per-state timestamp columns, or event sourcing:** logs are
  not transactional and rotate; columns cannot hold reasons or repeated states; event
  sourcing is a different architecture for the whole module.
- **Ordering history by timestamp or by the version 7 id:** both can tie within the same
  millisecond.
- **A generic `PATCH` of the status:** lets callers set state instead of requesting an
  action, and spreads the state machine over every caller.
- **Exceptions for expected outcomes, or a mediator library:** hides outcomes from method
  signatures, ties the mapping to HTTP, and adds indirection a single module does not need.
- **Pessimistic locking (`SELECT ... FOR UPDATE`) or Serializable isolation:** correct, but
  holds locks during requests or needs retry logic for every transaction. Our flows read
  and write in separate statements, so a version check at write time fits better.
- **An explicit `Version` column:** portable to other databases, but has to be maintained;
  Postgres maintains `xmin` itself.

## Consequences
- Every allowed move is in one table and covered by a test over all status pairs.
- Concurrent changes to a payment cannot overwrite each other; the loser gets a definite
  answer after one retry, or 409.
- Known gaps, each with a planned fix:
  - The provider is called before the payment is saved (dual write). If the save fails, the
    provider has a payment we do not know about. Fixed by the transactional outbox.
  - A payment can stay `Pending` if the provider never answers. Resolved by reconciliation.
  - Callbacks are not authenticated yet. Fixed by provider signature checks.
  - The version check covers one request; a client acting on data loaded earlier is not
    protected until the API exposes versions (ETag and If-Match).
- Rules spanning several payments (for example one captured payment per order) are not
  protected by row versions and will need database constraints.
- `xmin` ties the concurrency check to PostgreSQL; moving databases means an explicit column.
- Capture and refund use the full amount; partial amounts need the Ledger first.
