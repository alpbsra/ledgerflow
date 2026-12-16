using System.Net.NetworkInformation;

namespace LedgerFlow.SharedKernel;

public sealed record Money
{
    private static readonly HashSet<string> SupportedCurrencies =
        new(StringComparer.Ordinal) { "EUR", "USD", "GBP", "TRY" };

    private Money(decimal amount, string currency)
    {
        Amount = amount;
        Currency = currency;
    }

    public decimal Amount { get; }

    public string Currency { get; }

    public static Money Create(decimal amount, string currency)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        ArgumentException.ThrowIfNullOrWhiteSpace(currency);

        if (!HasValidPrecision(amount))
        {
            throw new ArgumentException("Amount cannot have more than two decimal places.", nameof(amount));
        }

        var code = currency.ToUpperInvariant();
        if (!IsSupportedCurrency(code))
        {
            throw new ArgumentException($"Currency '{currency}' is not supported.", nameof(currency));
        }

        return new Money(amount, code);
    }

    public static Money Zero(string currency) => Create(0m, currency);

    public Money Add(Money other)
    {
        ArgumentNullException.ThrowIfNull(other);
        EnsureSameCurrency(other);

        return new Money(Amount + other.Amount, Currency);
    }

    public Money Subtract(Money other)
    {
        ArgumentNullException.ThrowIfNull(other);
        EnsureSameCurrency(other);

        if (other.Amount > Amount)
        {
            throw new InvalidOperationException("Cannot subtract more than the current amount.");
        }

        return new Money(Amount - other.Amount, Currency);
    }

    public static bool IsSupportedCurrency(string? currency)
    {
        return !string.IsNullOrWhiteSpace(currency) && SupportedCurrencies.Contains(currency.ToUpperInvariant());
    }

    public static bool HasValidPrecision(decimal amount)
    {
        return amount == decimal.Round(amount, 2);
    }

    private void EnsureSameCurrency(Money other)
    {
        if (Currency != other.Currency)
        {
            throw new InvalidOperationException($"Cannot combine {Currency} with {other.Currency}.");
        }
    }
}
