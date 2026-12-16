using LedgerFlow.SharedKernel;

namespace LedgerFlow.UnitTests;

public sealed class MoneyUnitTests
{
    public static TheoryData<decimal> AmountsWithTooManyDecimals => new() { 0.001m, 10.005m };

    public static TheoryData<decimal, bool> PrecisionCases => new()
    {
        { 10m, true },
        { 10.5m, true },
        { 10.50m, true },
        { 0.001m, false },
        { 10.005m, false },
    };

    [Fact]
    public void MoneyCanBeCreatedSuccessfully()
    {
        // Act
        var money = Money.Create(100m, "USD");

        // Assert
        Assert.Equal(100m, money.Amount);
        Assert.Equal("USD", money.Currency);
    }

    [Fact]
    public void CurrencyIsNormalizedToUpperCase()
    {
        // Act
        var money = Money.Create(10.50m, "eur");

        // Assert
        Assert.Equal("EUR", money.Currency);
    }

    [Fact]
    public void MoneyCannotBeNegative()
    {
        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => Money.Create(-100m, "USD"));
    }

    [Theory]
    [MemberData(nameof(AmountsWithTooManyDecimals))]
    public void MoneyCannotHaveMoreThanTwoDecimalPlaces(decimal amount)
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => Money.Create(amount, "EUR"));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void MoneyCannotBeNullOrWhitespace(string currency)
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => Money.Create(100m, currency));
    }

    [Theory]
    [InlineData("EU")]
    [InlineData("EURO")]
    [InlineData("XYZ")]
    [InlineData("JPY")]
    public void MoneyCannotBeUnsupportedCurrency(string currency)
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => Money.Create(100m, currency));
    }

    [Fact]
    public void MoneyZeroCanBeCreatedSuccessfully()
    {
        // Act
        var money = Money.Zero("USD");

        // Assert
        Assert.Equal(0m, money.Amount);
        Assert.Equal("USD", money.Currency);
    }

    [Fact]
    public void MoneyZeroCannotBeUnsupportedCurrency()
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => Money.Zero("XYZ"));
    }

    [Fact]
    public void MoneyWithSameValueAndCurrencyIsEqual()
    {
        // Arrange
        var money1 = Money.Create(10.5m, "EUR");
        var money2 = Money.Create(10.50m, "EUR");

        // Assert
        Assert.Equal(money1, money2);
    }

    [Fact]
    public void MoneyCanBeAddedSuccessfully()
    {
        // Arrange
        var money1 = Money.Create(100m, "USD");
        var money2 = Money.Create(50m, "USD");

        // Act
        var result = money1.Add(money2);

        // Assert
        Assert.Equal(150m, result.Amount);
        Assert.Equal("USD", result.Currency);
    }

    [Fact]
    public void TwoDifferentCurrenciesCannotBeAdded()
    {
        // Arrange
        var money1 = Money.Create(100m, "USD");
        var money2 = Money.Create(50m, "EUR");

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => money1.Add(money2));
    }

    [Fact]
    public void AddingNullThrows()
    {
        // Arrange
        var money = Money.Create(100m, "USD");

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => money.Add(null!));
    }

    [Fact]
    public void MoneyCanBeSubtractedSuccessfully()
    {
        // Arrange
        var money1 = Money.Create(100m, "USD");
        var money2 = Money.Create(50m, "USD");

        // Act
        var result = money1.Subtract(money2);

        // Assert
        Assert.Equal(50m, result.Amount);
        Assert.Equal("USD", result.Currency);
    }

    [Fact]
    public void TwoDifferentCurrenciesCannotBeSubtracted()
    {
        // Arrange
        var money1 = Money.Create(100m, "USD");
        var money2 = Money.Create(50m, "EUR");

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => money1.Subtract(money2));
    }

    [Fact]
    public void MoneyCannotSubtractMoreThanCurrentAmount()
    {
        // Arrange
        var money = Money.Create(100m, "USD");
        var otherMoney = Money.Create(150m, "USD");

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => money.Subtract(otherMoney));
    }

    [Theory]
    [InlineData("EUR", true)]
    [InlineData("eur", true)]
    [InlineData("TRY", true)]
    [InlineData("XYZ", false)]
    [InlineData("JPY", false)]
    [InlineData("", false)]
    [InlineData(" ", false)]
    [InlineData(null, false)]
    public void IsSupportedCurrencyChecksTheAllowlist(string? currency, bool expected)
    {
        // Act & Assert
        Assert.Equal(expected, Money.IsSupportedCurrency(currency));
    }

    [Theory]
    [MemberData(nameof(PrecisionCases))]
    public void HasValidPrecisionAllowsAtMostTwoDecimalPlaces(decimal amount, bool expected)
    {
        // Act & Assert
        Assert.Equal(expected, Money.HasValidPrecision(amount));
    }
}
