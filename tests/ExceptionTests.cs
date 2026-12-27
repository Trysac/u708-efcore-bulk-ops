using Xunit;

namespace Trysac.EfcoreBulkOps.Tests;

public sealed class ExceptionTests
{
    [Fact]
    public void BulkOptionsBatchSizeZeroThrowsArgumentOutOfRange()
    {
        var options = new BulkOptions { BatchSize = 0 };
        Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
    }

    [Fact]
    public void BulkOptionsBuilderMatchOnWithNonMemberExpressionThrowsArgumentException()
    {
        var builder = new BulkOptionsBuilder<Product>(new BulkOptions());
        Assert.Throws<ArgumentException>(() => builder.MatchOn(x => x.Id + ""));
    }

    [Fact]
    public void DuplicateKeyExceptionHasCodeAndMessage()
    {
        var ex = new DuplicateKeyException("Sku");
        Assert.Equal("duplicate_key", ex.Code);
        Assert.Equal("Duplicate key detected for Sku.", ex.Message);
        Assert.Equal("Sku", ex.KeyDescription);
    }

    [Fact]
    public void BulkOperationExceptionKeepsInnerException()
    {
        var inner = new InvalidOperationException("inner");
        var ex = new BulkOperationException("outer", "bulk_error", inner);

        Assert.Equal("outer", ex.Message);
        Assert.Equal("bulk_error", ex.Code);
        Assert.Same(inner, ex.InnerException);
    }
}
