using ConversorUniversal.Core.Updates;
using Xunit;

namespace ConversorUniversal.Tests;

public sealed class SemanticVersionComparerTests
{
    [Theory]
    [InlineData("v0.1.0", "v0.2.0", -1)]
    [InlineData("v0.2.0", "v0.10.0", -1)]
    [InlineData("v1.0.0", "v0.99.9", 1)]
    [InlineData("v1.0.0-rc.1", "v1.0.0", -1)]
    [InlineData("0.2.0", "v0.2.0", 0)]
    public void Compare_OrdersSemanticVersionsCorrectly(string left, string right, int expectedSign)
    {
        var cmp = SemanticVersionComparer.Instance.Compare(left, right);
        Assert.Equal(expectedSign, Math.Sign(cmp));
    }
}
