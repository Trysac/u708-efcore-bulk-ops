using Xunit;

namespace Trysac.EfcoreBulkOps.Tests;

public sealed class OptionsTests
{
    private static readonly string[] ExpectedMatchOn = new[] { "Sku", "Id" };
    private static readonly string[] SkuOnly = new[] { "Sku" };

    [Fact]
    public void BulkOptionsDefaultValues()
    {
        var options = new BulkOptions();
        Assert.Equal(1000, options.BatchSize);
        Assert.Null(options.MatchOn);
    }

    [Fact]
    public void BulkOptionsBuilderMatchOnAddsPropertyNames()
    {
        var options = new BulkOptions();
        var builder = new BulkOptionsBuilder<Product>(options);
        builder.MatchOn(x => x.Sku);
        builder.MatchOn(x => x.Id);

        Assert.Equal(ExpectedMatchOn, options.MatchOn);
    }

    [Fact]
    public void BulkOptionsBuilderMatchOnAcceptsConvertedPropertyExpression()
    {
        var options = new BulkOptions();
        var builder = new BulkOptionsBuilder<Product>(options);
        builder.MatchOn(x => (object)x.Sku);

        Assert.Equal(SkuOnly, options.MatchOn);
    }
}
