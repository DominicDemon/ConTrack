using ContractManagement.Domain.Internal;

namespace ContractManagement.Tests.Domain;

public sealed class PaperCopyPolicyTests
{
    private static readonly DateOnly Sent = new(2026, 12, 10);

    [Theory]
    [InlineData(2, 1, 0, 0, true)]
    [InlineData(2, 1, 2, 0, true)]
    [InlineData(2, 1, 2, 1, true)]
    [InlineData(0, 0, 0, 0, false)]
    [InlineData(2, 3, 0, 0, false)]
    [InlineData(2, 1, 3, 0, false)]
    [InlineData(4, 2, 1, 0, false)]
    [InlineData(2, 1, 1, 2, false)]
    [InlineData(2, 1, 0, 1, false)]
    public void Quantities(int printed, int expected, int sent, int returned, bool valid) =>
        Assert.Equal(valid, PaperCopyPolicy.Problem(printed, expected, sent, sent > 0 ? Sent : null, returned,
            returned > 0 ? Sent.AddDays(1) : null, Sent.AddDays(2)) is null);

    [Fact]
    public void Dates_AreRequiredInOrderAndNotInTheFuture()
    {
        Assert.NotNull(PaperCopyPolicy.Problem(2, 1, 2));
        Assert.NotNull(PaperCopyPolicy.Problem(2, 1, 2, Sent, 1, null, Sent));
        Assert.NotNull(PaperCopyPolicy.Problem(2, 1, 2, Sent, 1, Sent.AddDays(-1), Sent));
        Assert.NotNull(PaperCopyPolicy.Problem(2, 1, 2, Sent.AddDays(1), today: Sent));
    }
}
