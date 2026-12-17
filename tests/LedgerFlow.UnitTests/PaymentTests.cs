using LedgerFlow.Payments.Domain;
using LedgerFlow.SharedKernel;

namespace LedgerFlow.UnitTests;

public sealed class PaymentTests
{
    private const string ProviderReference = "fake_ref_1";
    private const string FailureReason = "Insufficient funds";

    // The lifecycle as agreed in refinement, written out again on purpose:
    // the tests check the production table against this list, not against itself.
    private static readonly HashSet<(PaymentStatus From, PaymentStatus To)> AllowedMoves =
    [
        (PaymentStatus.Created, PaymentStatus.Pending),
        (PaymentStatus.Pending, PaymentStatus.Authorized),
        (PaymentStatus.Pending, PaymentStatus.Failed),
        (PaymentStatus.Authorized, PaymentStatus.Captured),
        (PaymentStatus.Authorized, PaymentStatus.Voided),
    ];

    private static readonly Dictionary<string, PaymentStatus> ActionTargets = new()
    {
        [nameof(Payment.Submit)] = PaymentStatus.Pending,
        [nameof(Payment.MarkAuthorized)] = PaymentStatus.Authorized,
        [nameof(Payment.MarkFailed)] = PaymentStatus.Failed,
        [nameof(Payment.Capture)] = PaymentStatus.Captured,
        [nameof(Payment.Void)] = PaymentStatus.Voided,
    };

    // PaymentStatus is internal, so theory data uses status names (strings).
    public static TheoryData<string, string, bool> AllStatusPairs
    {
        get
        {
            var data = new TheoryData<string, string, bool>();
            foreach (var from in Enum.GetValues<PaymentStatus>())
            {
                foreach (var to in Enum.GetValues<PaymentStatus>())
                {
                    data.Add(from.ToString(), to.ToString(), AllowedMoves.Contains((from, to)));
                }
            }

            return data;
        }
    }

    public static TheoryData<string, string, bool> AllActionsFromAllStatuses
    {
        get
        {
            var data = new TheoryData<string, string, bool>();
            foreach (var from in Enum.GetValues<PaymentStatus>())
            {
                foreach (var (action, target) in ActionTargets)
                {
                    data.Add(from.ToString(), action, AllowedMoves.Contains((from, target)));
                }
            }

            return data;
        }
    }

    [Fact]
    public void NewPaymentStartsAsCreatedWithOneHistoryRow()
    {
        // Act
        var payment = NewPayment();

        // Assert
        Assert.Equal(PaymentStatus.Created, payment.Status);
        Assert.Null(payment.ProviderReference);

        var change = Assert.Single(payment.StatusChanges);
        Assert.Equal(payment.Id, change.PaymentId);
        Assert.Equal(1, change.Sequence);
        Assert.Null(change.FromStatus);
        Assert.Equal(PaymentStatus.Created, change.ToStatus);
        Assert.Equal(payment.CreatedAt, change.OccurredAt);
    }

    [Fact]
    public void PaymentAmountMustBeGreaterThanZero()
    {
        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => Payment.Create(Guid.NewGuid(), Money.Zero("EUR")));
    }

    [Theory]
    [MemberData(nameof(AllStatusPairs))]
    public void CanTransitionToFollowsTheLifecycle(string from, string to, bool expected)
    {
        // Arrange
        var payment = PaymentIn(Parse(from));

        // Act & Assert
        Assert.Equal(expected, payment.CanTransitionTo(Parse(to)));
    }

    [Theory]
    [MemberData(nameof(AllActionsFromAllStatuses))]
    public void EachActionWorksOnlyFromItsAllowedStatus(string from, string action, bool allowed)
    {
        // Arrange
        var payment = PaymentIn(Parse(from));
        var historyCountBefore = payment.StatusChanges.Count;

        if (allowed)
        {
            // Act
            Apply(payment, action);

            // Assert: status moved and exactly one history row was added for this move.
            Assert.Equal(ActionTargets[action], payment.Status);
            Assert.Equal(historyCountBefore + 1, payment.StatusChanges.Count);

            var last = payment.StatusChanges.Last();
            Assert.Equal(historyCountBefore + 1, last.Sequence);
            Assert.Equal(Parse(from), last.FromStatus);
            Assert.Equal(ActionTargets[action], last.ToStatus);
        }
        else
        {
            // Act & Assert: rejected, and nothing changed.
            Assert.Throws<InvalidOperationException>(() => Apply(payment, action));
            Assert.Equal(Parse(from), payment.Status);
            Assert.Equal(historyCountBefore, payment.StatusChanges.Count);
        }
    }

    [Fact]
    public void FullLifecycleRecordsEveryStepInOrder()
    {
        // Arrange
        var payment = NewPayment();

        // Act
        payment.Submit(ProviderReference);
        payment.MarkAuthorized();
        payment.Capture();

        // Assert
        Assert.Collection(
            payment.StatusChanges,
            change => AssertChange(change, 1, null, PaymentStatus.Created),
            change => AssertChange(change, 2, PaymentStatus.Created, PaymentStatus.Pending),
            change => AssertChange(change, 3, PaymentStatus.Pending, PaymentStatus.Authorized),
            change => AssertChange(change, 4, PaymentStatus.Authorized, PaymentStatus.Captured));
    }

    [Fact]
    public void SubmitStoresTheProviderReference()
    {
        // Arrange
        var payment = NewPayment();

        // Act
        payment.Submit(ProviderReference);

        // Assert
        Assert.Equal(ProviderReference, payment.ProviderReference);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void SubmitRequiresAProviderReference(string providerReference)
    {
        // Arrange
        var payment = NewPayment();

        // Act & Assert
        Assert.Throws<ArgumentException>(() => payment.Submit(providerReference));
        Assert.Equal(PaymentStatus.Created, payment.Status);
    }

    [Fact]
    public void SubmitRejectsATooLongProviderReference()
    {
        // Arrange
        var payment = NewPayment();
        var tooLong = new string('x', Payment.ProviderReferenceMaxLength + 1);

        // Act & Assert
        Assert.Throws<ArgumentException>(() => payment.Submit(tooLong));
        Assert.Equal(PaymentStatus.Created, payment.Status);
        Assert.Null(payment.ProviderReference);
    }

    [Fact]
    public void ARejectedSecondSubmitKeepsTheFirstProviderReference()
    {
        // Arrange
        var payment = NewPayment();
        payment.Submit(ProviderReference);

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => payment.Submit("other_ref"));
        Assert.Equal(ProviderReference, payment.ProviderReference);
    }

    [Fact]
    public void MarkFailedRecordsTheReason()
    {
        // Arrange
        var payment = PaymentIn(PaymentStatus.Pending);

        // Act
        payment.MarkFailed(FailureReason);

        // Assert
        Assert.Equal(PaymentStatus.Failed, payment.Status);
        Assert.Equal(FailureReason, payment.StatusChanges.Last().Reason);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void MarkFailedRequiresAReason(string reason)
    {
        // Arrange
        var payment = PaymentIn(PaymentStatus.Pending);

        // Act & Assert
        Assert.Throws<ArgumentException>(() => payment.MarkFailed(reason));
        Assert.Equal(PaymentStatus.Pending, payment.Status);
    }

    [Fact]
    public void MarkFailedRejectsATooLongReason()
    {
        // Arrange
        var payment = PaymentIn(PaymentStatus.Pending);
        var tooLong = new string('x', PaymentStatusChange.ReasonMaxLength + 1);

        // Act & Assert
        Assert.Throws<ArgumentException>(() => payment.MarkFailed(tooLong));
        Assert.Equal(PaymentStatus.Pending, payment.Status);
    }

    private static Payment NewPayment() => Payment.Create(Guid.NewGuid(), Money.Create(100m, "EUR"));

    // Builds a payment in the given status by going through the real methods.
    private static Payment PaymentIn(PaymentStatus status)
    {
        var payment = NewPayment();

        switch (status)
        {
            case PaymentStatus.Created:
                break;
            case PaymentStatus.Pending:
                payment.Submit(ProviderReference);
                break;
            case PaymentStatus.Authorized:
                payment.Submit(ProviderReference);
                payment.MarkAuthorized();
                break;
            case PaymentStatus.Captured:
                payment.Submit(ProviderReference);
                payment.MarkAuthorized();
                payment.Capture();
                break;
            case PaymentStatus.Voided:
                payment.Submit(ProviderReference);
                payment.MarkAuthorized();
                payment.Void();
                break;
            case PaymentStatus.Failed:
                payment.Submit(ProviderReference);
                payment.MarkFailed(FailureReason);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown payment status.");
        }

        return payment;
    }

    private static void Apply(Payment payment, string action)
    {
        switch (action)
        {
            case nameof(Payment.Submit):
                payment.Submit(ProviderReference);
                break;
            case nameof(Payment.MarkAuthorized):
                payment.MarkAuthorized();
                break;
            case nameof(Payment.MarkFailed):
                payment.MarkFailed(FailureReason);
                break;
            case nameof(Payment.Capture):
                payment.Capture();
                break;
            case nameof(Payment.Void):
                payment.Void();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action), action, "Unknown action.");
        }
    }

    private static PaymentStatus Parse(string status) => Enum.Parse<PaymentStatus>(status);

    private static void AssertChange(PaymentStatusChange change, int sequence, PaymentStatus? from, PaymentStatus to)
    {
        Assert.Equal(sequence, change.Sequence);
        Assert.Equal(from, change.FromStatus);
        Assert.Equal(to, change.ToStatus);
    }
}
