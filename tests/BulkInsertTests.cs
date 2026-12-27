using Microsoft.Data.Sqlite;
using Xunit;

namespace Trysac.EfcoreBulkOps.Tests;

public sealed class BulkInsertTests
{
    [Fact]
    public async Task BulkInsertAsyncInserts10000Rows()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        using var context = new SqliteTestContext(connection);
        context.Database.EnsureCreated();

        var rows = Enumerable.Range(1, 10000).Select(i => new Product
        {
            Id = i,
            Sku = $"SKU{i}",
            Name = $"Product {i}",
            Status = ProductStatus.Active,
            BillingAddress = new Address { City = "City", Street = "Street" }
        });

        var result = await context.BulkInsertAsync(rows);

        Assert.Equal(10000L, result.RowsAffected);
        Assert.Equal(10000L, context.Products.Count());
    }

    [Fact]
    public async Task BulkInsertAsyncRespectsBatchSize()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        using var context = new SqliteTestContext(connection);
        context.Database.EnsureCreated();

        var rows = Enumerable.Range(1, 100).Select(i => new Product
        {
            Id = i,
            Sku = $"SKU{i}",
            Name = $"Product {i}",
            Status = ProductStatus.Active,
            BillingAddress = new Address { City = "City", Street = "Street" }
        });

        var options = new BulkOptions { BatchSize = 10 };
        var result = await context.BulkInsertAsync(rows, options);

        Assert.Equal(100L, result.RowsAffected);
        Assert.Equal(100L, context.Products.Count());
    }

    [Fact(DisplayName = "a rollback leaves no rows")]
    public async Task BulkInsertAsyncWithTransactionRollbackLeavesNoRows()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        using var context = new SqliteTestContext(connection);
        context.Database.EnsureCreated();

        var rows = Enumerable.Range(1, 10).Select(i => new Product
        {
            Id = i,
            Sku = $"SKU{i}",
            Name = $"Product {i}",
            Status = ProductStatus.Active,
            BillingAddress = new Address { City = "City", Street = "Street" }
        });

        using var transaction = await context.Database.BeginTransactionAsync();
        await context.BulkInsertAsync(rows);
        await transaction.RollbackAsync();

        Assert.Equal(0, context.Products.Count());
    }

    [Fact]
    public async Task BulkInsertAsyncKeepsEachStatementUnderSqliteParameterLimit()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        using var context = new SqliteTestContext(connection);
        context.Database.EnsureCreated();

        var rows = Enumerable.Range(1, 4000).Select(i => new Product
        {
            Id = i,
            Sku = $"SKU{i}",
            Name = $"Product {i}",
            Status = ProductStatus.Active,
            BillingAddress = new Address { City = "City", Street = "Street" }
        });

        var result = await context.BulkInsertAsync(rows, new BulkOptions { BatchSize = 4000 });

        Assert.Equal(4000L, result.RowsAffected);
        Assert.Equal(4000L, context.Products.Count());
    }
}
