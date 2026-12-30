# LedgerFlow
![ci](https://github.com/alpbsra/ledgerflow/actions/workflows/ci.yml/badge.svg)

A payment orchestration platform: customers place orders, payments are processed through a mock provider, and every money movement is recorded in an immutable double-entry ledger. A fulfillment step adds a logistics flavor.

## Architecture

LedgerFlow is a **modular monolith**: one application and one deployment, divided into modules with strict boundaries.

- Each module has a public `Contracts` project and an internal `Module` project.

- A module may reference another module's `Contracts` project only, never its `Module` project.

- Each module owns one PostgreSQL schema and one `DbContext`, with its own migration history.

- There are no cross-schema joins or foreign keys. Modules exchange data through contracts.

- Boundaries are enforced by architecture tests (`tests/LedgerFlow.ArchitectureTests`) that run in CI.

Payments (and possibly the ledger) will be extracted into separate services once the core flow works. The reasoning is recorded in the ADRs below.

## Tech stack

**Today:** .NET 10, ASP.NET Core minimal APIs, EF Core 10, PostgreSQL 17 with pgvector, Docker Compose, xUnit v3, Testcontainers, GitHub Actions.

**Planned:** AWS (EC2, SQS, ECR, SSM Parameter Store), Terraform, OpenTelemetry, `Microsoft.Extensions.AI`.

## Project structure

```
ledgerflow/
├── .github/                      # Copilot instructions and CI workflow
├── docs/adr/                     # Architecture decision records
├── src/
│   ├── LedgerFlow.Host/          # ASP.NET Core entry point, wires modules together
│   ├── LedgerFlow.SharedKernel/  # Small shared building blocks
│   └── Modules/
│       ├── Orders/
│       │   ├── Orders.Contracts/ # Public surface of the module
│       │   └── Orders.Module/    # Domain, infrastructure, API (internal)
│       └── Payments/
│           ├── Payments.Contracts/
│           └── Payments.Module/
├── tests/
│   ├── LedgerFlow.ArchitectureTests/  # Module boundary rules
│   └── LedgerFlow.IntegrationTests/   # API tests with WebApplicationFactory and Testcontainers
├── docker-compose.yml            # Local PostgreSQL
├── Directory.Build.props         # Shared build settings (warnings are errors)
└── global.json                   # Pinned SDK version
```

## Run locally

### Prerequisites

- .NET SDK 10 (the exact version is pinned in `global.json`)

- Docker Desktop (or Docker Engine with Compose)

- Git

### Steps

1. **Clone and restore tools**

   ```powershell
   git clone https://github.com/alpbsra/ledgerflow.git
   cd ledgerflow
   dotnet tool restore
   ```

   `dotnet tool restore` installs the EF Core command-line tool at the version pinned in `dotnet-tools.json`.

2. **Start PostgreSQL** (pgvector image)

   ```powershell
   docker compose up -d
   docker compose ps
   ```

   Wait until the `ledgerflow-postgres` container shows `healthy`.

3. **Apply the database migrations**

   ```powershell
   $env:ASPNETCORE_ENVIRONMENT = "Development"
   dotnet ef database update --project src/Modules/Orders/Orders.Module --startup-project src/LedgerFlow.Host --context OrdersDbContext
   dotnet ef database update --project src/Modules/Payments/Payments.Module --startup-project src/LedgerFlow.Host --context PaymentsDbContext
   ```

   Each module owns its own schema and migration history, so these commands create the `orders` and `payments` schemas. Each new module adds its own command here.

4. **Run the API**

   ```powershell
   dotnet run --project src/LedgerFlow.Host
   ```

   The console prints the listening URL (for example `http://localhost:5165`).

5. **Try it**

   Open `src/LedgerFlow.Host/orders.http` or `payments.http` in Visual Studio or VS Code (REST Client extension) and send the requests, or check a module at `/orders/ping` or `/payments/ping`.

### Stop and clean up

```powershell
docker compose stop          # stop the database, keep the data
docker compose down -v       # remove the container and delete the data
```

### Run the tests

```powershell
dotnet test
```

Docker must be running: the integration tests start a throwaway PostgreSQL container with Testcontainers. The `global.json` file selects the Microsoft.Testing.Platform runner, which xUnit v3 uses.

### Notes

- The database credentials in `docker-compose.yml` and `appsettings.Development.json` are throwaway values for local development only. Real secrets are never committed to this repository.

- If port 5432 is already in use on your machine, change the port mapping in `docker-compose.yml` and the connection string in `appsettings.Development.json` to match.

## Configuration

Each module owns its own settings section and validates it at startup. If a
required value is missing, the app **refuses to start** and names the key.

| Key | Required | Purpose |
|---|---|---|
| `Orders:Database:ConnectionString` | Yes | Postgres connection for the Orders module |
| `Payments:Database:ConnectionString` | Yes | Postgres connection for the Payments module |

Both point at the same database today, with separate schemas (see ADR 0001).

In environments other than Development, set them as environment variables.
`:` becomes `__`:

```powershell
$env:Orders__Database__ConnectionString = "..."
$env:Payments__Database__ConnectionString = "..."
```

Never commit real secrets. `appsettings.Development.json` holds throwaway local values only.

## Logging

Logs are structured JSON on the console outside Development. In Development
they use a readable single-line format. Every line written during a request
carries the request's `TraceId`.

To see the JSON format locally:

```powershell
$env:Logging__Console__FormatterName = "json"
dotnet run --project src/LedgerFlow.Host
```

Log messages for domain events use `[LoggerMessage]` source generation. Event ids: 1000s for Orders, 2000s for Payments.

| Event id | Level | Meaning |
|---|---|---|
| 2002 | Information | Payment submitted to the provider |
| 2003 | Information | Payment captured |
| 2004 | Information | Payment voided |
| 2005 | Information | Provider result applied |
| 2006 | Warning | Provider result ignored (duplicate, or no longer a valid move) |
| 2007 | Warning | Payment modified concurrently; the request gave up after a retry |

Event id 2001 is retired and not reused.

## API

| Method | Path | Description | Responses |
|---|---|---|---|
| `POST` | `/orders` | Create an order | `201` with a `Location` header, `400` for invalid input |
| `GET` | `/orders/{id}` | Get an order by id | `200`, `404` |
| `GET` | `/orders/ping` | Module health check | `200` |
| `POST` | `/payments` | Create a payment and submit it to the provider | `201` with status `Pending` and a `Location` header, `400` for invalid input |
| `GET` | `/payments/{id}` | Get a payment by id (clients poll this for the result) | `200`, `404` |
| `POST` | `/payments/{id}/capture` | Take the authorized amount | `200`, `404`, `409` if the payment is not `Authorized` or was changed concurrently |
| `POST` | `/payments/{id}/void` | Release the authorization without taking money | `200`, `404`, `409` as for capture |
| `POST` | `/payment-provider/callbacks` | Called by the payment provider with the bank's answer | `200` (also for duplicates and moves that are no longer valid), `400`, `404` for an unknown reference, `409` to ask the provider to retry |
| `GET` | `/payments/ping` | Module health check | `200` |

Every error response is a ProblemDetails body (`application/problem+json`) with a `traceId`.
The middle part of the `traceId` is the trace id that appears in the log lines for that request.

Example request:

```json
POST /orders
{
  "totalAmount": 125.50,
  "currency": "EUR"
}
```

## Payment lifecycle

```mermaid
stateDiagram-v2
    [*] --> Created: create payment
    Created --> Pending: submitted to the provider
    Pending --> Authorized: provider reports authorized
    Pending --> Failed: provider reports failed
    Authorized --> Captured: capture
    Authorized --> Voided: void
    Captured --> [*]
    Voided --> [*]
    Failed --> [*]
```

- **Authorized** means the bank holds the money; **Captured** means it was taken; **Voided**
  means the hold was released and no money moved.
- Every transition is stored in `payments.payment_status_changes`, numbered per payment.
- Concurrent changes to a payment are detected with the PostgreSQL `xmin` row version and
  retried once; see [ADR 0005](docs/adr/0005-payment-lifecycle.md).
- Refunds will be a separate entity, built together with the ledger.

The requests in `src/LedgerFlow.Host/payments.http` walk through the whole lifecycle.

## Idempotency

`POST /payments`, `POST /payments/{id}/capture` and `POST /payments/{id}/void` require an
`Idempotency-Key` header: 1 to 255 characters, new for every new request (a UUID works well).
Retrying a request with the same key is safe; it never runs twice.

| Situation | Response |
|---|---|
| Header missing or invalid | `400` |
| Same key, different request (method, path or body) | `422` |
| Same key while the first request is still running | `409`, retry later |
| Same key after the first request finished | The original response, with `Idempotent-Replayed: true` |

Keys are kept for 24 hours. A request that ended in a validation error, a server error or a
concurrency conflict (ProblemDetails `type` `urn:ledgerflow:problems:concurrency-conflict`)
does not keep its key, so it can be retried with the same one. See
[ADR 0006](docs/adr/0006-idempotency-keys.md).

## Conventions

- Warnings are treated as errors (`Directory.Build.props`).

- Every change ships with tests: unit tests for domain rules, integration tests for endpoints and persistence.

- Decisions that are hard to reverse get an ADR in `docs/adr`.

- EF Core and Npgsql package versions match the .NET major version.

- Changes go through short-lived branches and pull requests. `main` is always working; CI must pass before merging, and merges are squashed.

## Known limitations

- Payments does not verify that the referenced order exists. The two modules share no foreign key or code reference by design (see ADR 0001); the check will be added through a contract or an event.

- The payment provider is a fake (`FakePaymentProvider`). Results arrive only when the callback endpoint is called, for example from `payments.http`.

- The provider is called before the payment is saved, so a failed save can leave a payment the provider knows about and we do not. The transactional outbox will fix this.

- Provider callbacks are not authenticated yet. Signature checks are planned.

- Idempotency keys are not yet atomic with the change they protect: a crash in between leaves the key in progress (retries get `409`), and a server error after the change was saved lets a retry run again. See ADR 0006.

## How AI is used in this project

GitHub Copilot is used as an assistant, guided by `.github/copilot-instructions.md`. Every suggestion is reviewed, built and tested before it is committed. Notes on where the assistant was wrong, and how it was corrected, will be added here as the project grows.