using Store.Api;
using Xunit;

namespace Store.Api.Tests;

public sealed class CommerceRulesTests
{
    [Fact]
    public void CalculateTotalUsesIntegerMinorUnits()
    {
        var total = CommerceRules.CalculateTotal([(1299L, 2), (500L, 1)]);
        Assert.Equal(3098L, total);
    }

    [Fact]
    public void CalculateTotalRejectsOverflow()
    {
        Assert.Throws<OverflowException>(() => CommerceRules.CalculateTotal([(long.MaxValue, 2)]));
    }
}
