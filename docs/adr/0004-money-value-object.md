# ADR 0004: Money as a value object

## Status
Accepted (2026-12-16). Supersedes the money section of ADR 0002.

## Context
Orders and payments stored money as two loose fields: a `decimal` amount and a currency
string. Nothing stopped code from adding euros to dollars, storing 10.005, or using a
currency code such as "XYZ", and each module repeated its own checks. The Ledger module
will add many more money calculations. Mistakes with money are expensive, and the rules
are hard to change once data exists.

## Decision
- **Type:** `Money` is a `sealed record` in SharedKernel with get-only `Amount` and
  `Currency`, a private constructor, and a validating `Money.Create` factory. Get-only
  properties mean a `with` expression cannot bypass validation.
- **Currencies:** an allowlist of EUR, USD, GBP and TRY, all with two decimal places.
  Input is normalized to upper case.
- **Amounts:** zero or positive. Direction (debit or credit, payment or refund) is
  carried by the operation, not the sign. More than two decimal places is rejected,
  never rounded.
- **Arithmetic:** `Add` and `Subtract` methods. Mixing currencies throws
  `InvalidOperationException`, and so does a subtraction that would go below zero.
  No operator overloads.
- **Validation:** `Money` exposes `IsSupportedCurrency` and `HasValidPrecision`.
  Endpoints use them to return 400 with a clear message; `Money.Create` throws as a last
  guard. Rules that belong to an entity stay in that entity (a payment must be greater
  than zero).
- **Persistence:** mapped as an EF Core complex type (`ComplexProperty`). `HasColumnName`
  keeps the existing columns (`TotalAmount` and `Currency` in `orders`, `Amount` and
  `Currency` in `payments`), still `numeric(18,2)` and `varchar(3)`. The
  `UseMoneyValueObject` migrations contain no schema changes.
- **Naming:** `Order.Total` and `Payment.Amount`. The API contracts are unchanged and
  stay flat (`amount` or `totalAmount`, plus `currency`).

## Alternatives considered
- **Keep separate decimal and string fields:** no new type, but every rule is repeated
  and easy to forget.
- **`record struct`:** no heap allocation, but `default(Money)` is an invalid value
  (zero with no currency) that nothing can prevent.
- **EF Core owned type (`OwnsOne`):** works, but an owned type is an entity with a hidden
  key and identity, which fits a value object poorly.
- **Minor units as `long` (cents):** exact integer arithmetic and common among payment
  providers, but needs conversion at every boundary and still needs a per-currency
  exponent.
- **Full ISO 4217 with per-currency decimal places (JPY 0, BHD 3):** correct worldwide,
  but needs per-currency precision in validation and storage. Not needed for the target
  markets.
- **Catching `ArgumentException` in endpoints:** fewer methods on `Money`, but exceptions
  drive normal control flow and messages carry the .NET parameter suffix.
- **A copy of `Money` per module:** fully decoupled, but the rules can drift apart.

## Consequences
- Invalid money cannot be constructed, and mixed-currency arithmetic fails immediately.
- Adding a currency is a code change with a test. A currency without two decimal places
  means revisiting this ADR and the column precision.
- Every module depends on SharedKernel, so `Money` must stay small and stable. When
  Payments is extracted, it is shared as a small package or copied.
- The rules are defined once but checked in two places: the endpoint and the factory.
- `payment.Amount.Amount` reads awkwardly.
- Column names no longer match C# names (`TotalAmount` and `Total`); `HasColumnName`
  links them. Renaming a column is a separate, deliberate migration.
- Rounding rules (fees, splits) are not decided yet and will get their own ADR.
