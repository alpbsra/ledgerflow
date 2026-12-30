# ADR 0006: Idempotency keys on payment requests

## Status
Accepted (2026-12-30).

## Context
Clients retry requests after timeouts and dropped connections. When the first attempt
succeeded but the response was lost, a retry of `POST /payments` creates a second
payment, and the customer can be charged twice. A retried capture or void is already
safe in the database, but the client gets 200 the first time and 409 on the retry, so it
cannot tell whether its own request worked. The provider callback is already idempotent
by design (a duplicate report is answered with 200 and changes nothing).

## Decision
- **Header:** clients send an `Idempotency-Key` header (1 to 255 characters, new for
  every new request) on `POST /payments`, `POST /payments/{id}/capture` and
  `POST /payments/{id}/void`. It is required on these endpoints.
- **Where:** an opt-in endpoint filter (`RequireIdempotencyKey()`), not middleware, so
  only the endpoints that need it pay for it.
- **Storage:** a `payments.idempotency_keys` table owned by the Payments module. The key
  is the primary key, which makes reserving a key race-free. Keys expire after 24 hours.
- **Flow:** reserve the key (status `InProgress`, committed in its own transaction) ->
  run the endpoint -> store its response (status `Completed`) or release the key.
- **Answers:**

  | Situation | Response |
  |---|---|
  | Header missing or invalid | 400 |
  | Same key, different request (SHA-256 of method, path and body) | 422 |
  | Same key while the first request is still `InProgress` | 409 |
  | Same key after the first request finished | The stored response, with `Idempotent-Replayed: true` |

- **What is stored:** responses where a decision was made (2xx, 404, and 409 when a move
  is not allowed). Validation errors (400), server errors (5xx) and concurrency conflicts
  release the key, so the client can retry with the same key. Concurrency conflicts are
  recognised by their ProblemDetails `type`, `urn:ledgerflow:problems:concurrency-conflict`.
- **Capture:** the endpoint's result is executed into a buffer, so the stored response
  is exactly what the client received (status, `Content-Type`, `Location`, body).

## Alternatives considered
- **Idempotent by state** (a capture of a captured payment returns 200): needs no key,
  but a different caller would also get 200 for something it did not do.
- **Middleware that stores the response after the request:** if the process crashes
  after the payment is committed and before the key is stored, a retry creates a second
  payment. Reserving the key first closes this.
- **Redis:** not available yet, not transactional with our data, and its durability
  depends on configuration. A later option for scale.
- **Rebuilding the response from the stored resource:** ties idempotency to every use
  case and cannot reproduce headers and error bodies exactly.
- **Fully atomic keys** (the key and the business change in one transaction, with
  recovery points, as described for Stripe by Brandur Leach): closes every crash window,
  but needs changes in every use case. Planned with the transactional outbox.

## Consequences
- A retried request never runs twice while its key is known.
- If the process crashes between the business change and storing the response, the key
  stays `InProgress`: retries get 409 until the key expires, never a second payment. The
  client has to check the resource's state with `GET`.
- A server error after the business change was committed releases the key, so a retry can
  run the request again. This is rare and is closed by the fully atomic design.
- The body is compared byte for byte: the same JSON with different spacing counts as a
  different request and gets 422. HTTP clients resend identical bytes, so retries are not
  affected.
- Keys are unique across the module, not per client, until authentication exists.
- Expired keys stay in the table until a cleanup job removes them.
- Orders does not use keys yet; the filter will move to a shared project when it does.
