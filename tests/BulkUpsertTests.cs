using Microsoft.Data.Sqlite;
using Xunit;

namespace Trysac.EfcoreBulkOps.Tests;

public sealed class BulkUpsertTests
{
    [Fact]
    public async Task BulkUpsertAsyncWith3ExistingAnd2NewReturnsCorrectCounts()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        using var context = new SqliteTestContext(connection);
        context.Database.EnsureCreated();

        var existing = new[]
        {
            new Product { Id = 1, Sku = "A", Name = "Old A", Status = ProductStatus.Active, BillingAddress = new Address { City = "Old City", Street = "Old Street" } },
            new Product { Id = 2, Sku = "B", Name = "Old B", Status = ProductStatus.Active, BillingAddress = new Address { City = "Old City", Street = "Old Street" } },
            new Product { Id = 3, Sku = "C", Name = "Old C", Status = ProductStatus.Active, BillingAddress = new Address { City = "Old City", Street = "Old Street" } }
        };
        await context.BulkInsertAsync(existing);

        var upsertRows = new[]
        {
            new Product { Id = 1, Sku = "A", Name = "New A", Status = ProductStatus.Inactive, BillingAddress = new Address { City = "New City", Street = "New Street" } },
            new Product { Id = 2, Sku = "B", Name = "New B", Status = ProductStatus.Inactive, BillingAddress = new Address { City = "New City", Street = "New Street" } },
            new Product { Id = 3, Sku = "C", Name = "New C", Status = ProductStatus.Inactive, BillingAddress = new Address { City = "New City", Street = "New Street" } },
            new Product { Id = 4, Sku = "D", Name = "New D", Status = ProductStatus.Active, BillingAddress = new Address { City = "New City", Street = "New Street" } },
            new Product { Id = 5, Sku = "E", Name = "New E", Status = ProductStatus.Active, BillingAddress = new Address { City = "New City", Street = "New Street" } }
        };

        var result = await context.BulkUpsertAsync(upsertRows, o => o.MatchOn(x => x.Sku));

        Assert.Equal(2L, result.Inserted);
        Assert.Equal(3L, result.Updated);
        Assert.Equal(5L, context.Products.Count());

        var product1 = context.Products.Single(p => p.Sku == "A");
        Assert.Equal("New A", product1.Name);
        Assert.Equal(ProductStatus.Inactive, product1.Status);
        Assert.Equal("New City", product1.BillingAddress.City);
    }

    [Fact]
    public async Task BulkUpsertAsyncWithoutMatchOnUsesPrimaryKey()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        using var context = new SqliteTestContext(connection);
        context.Database.EnsureCreated();

        var existing = new Product { Id = 1, Sku = "A", Name = "Old", Status = ProductStatus.Active, BillingAddress = new Address { City = "Old", Street = "Old" } };
        var existingRows = new[] { existing };
        await context.BulkInsertAsync(existingRows);

        var upsert = new Product { Id = 1, Sku = "B", Name = "New", Status = ProductStatus.Inactive, BillingAddress = new Address { City = "New", Street = "New" } };
        var upsertRows = new[] { upsert };
        var result = await context.BulkUpsertAsync(upsertRows);

        Assert.Equal(0L, result.Inserted);
        Assert.Equal(1L, result.Updated);
        var fromDb = context.Products.Single();
        Assert.Equal(1, fromDb.Id);
        Assert.Equal("B", fromDb.Sku);
        Assert.Equal("New", fromDb.Name);
    }

    [Fact]
    public async Task BulkUpsertAsyncDoesNotChangeCallerMatchOn()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        using var context = new SqliteTestContext(connection);
        context.Database.EnsureCreated();

        await context.BulkInsertAsync(new[]
        {
            new Product { Id = 1, Sku = "A", Name = "Old", Status = ProductStatus.Active, BillingAddress = new Address { City = "Old", Street = "Old" } }
        });

        var options = new BulkOptions();
        var upsertRows = new[]
        {
            new Product { Id = 1, Sku = "A", Name = "New", Status = ProductStatus.Inactive, BillingAddress = new Address { City = "New", Street = "New" } }
        };
        var result = await context.BulkUpsertAsync(upsertRows, options);

        Assert.Null(options.MatchOn);
        Assert.Equal(1L, result.Updated);
        Assert.Equal("New", context.Products.Single().Name);
    }

    [Fact]
    public async Task BulkUpsertAsyncDuplicateKeyInBatchThrowsDuplicateKeyException()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        using var context = new SqliteTestContext(connection);
        context.Database.EnsureCreated();

        var rows = new[]
        {
            new Product { Id = 1, Sku = "A", Name = "One", Status = ProductStatus.Active, BillingAddress = new Address { City = "C", Street = "S" } },
            new Product { Id = 2, Sku = "A", Name = "Two", Status = ProductStatus.Active, BillingAddress = new Address { City = "C", Street = "S" } }
        };

        var exception = await Assert.ThrowsAsync<DuplicateKeyException>(async () =>
            await context.BulkUpsertAsync(rows, o => o.MatchOn(x => x.Sku)));

        Assert.Contains("Sku", exception.KeyDescription);
        Assert.Equal(0, context.Products.Count());
    }
}
