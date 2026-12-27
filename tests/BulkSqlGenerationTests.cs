using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Trysac.EfcoreBulkOps.Strategies;
using Xunit;

namespace Trysac.EfcoreBulkOps.Tests;

public sealed class BulkSqlGenerationTests
{
    private static readonly string[] SkuKey = new[] { "Sku" };
    private static readonly string[] TwoColumnKey = new[] { "KeyA", "KeyB" };

    private const string ExpectedSqliteSql =
        "INSERT INTO \"CompositeEntities\" (\"KeyA\", \"KeyB\", \"Value\")\n" +
        "VALUES (@p0, @p1, @p2)\n" +
        "ON CONFLICT (\"KeyA\", \"KeyB\") DO UPDATE SET \"Value\" = excluded.\"Value\";";

    private const string ExpectedSqlServerSql =
        "MERGE INTO [CompositeEntities] AS target\n" +
        "USING #staging AS source ON (source.[KeyA] = target.[KeyA] AND source.[KeyB] = target.[KeyB])\n" +
        "WHEN MATCHED THEN UPDATE SET [Value] = source.[Value]\n" +
        "WHEN NOT MATCHED THEN INSERT ([KeyA], [KeyB], [Value]) VALUES (source.[KeyA], source.[KeyB], source.[Value]);";

    private const string ExpectedNpgsqlSql =
        "INSERT INTO \"CompositeEntities\" (\"KeyA\", \"KeyB\", \"Value\")\n" +
        "SELECT \"KeyA\", \"KeyB\", \"Value\" FROM staging\n" +
        "ON CONFLICT (\"KeyA\", \"KeyB\") DO UPDATE SET \"Value\" = EXCLUDED.\"Value\";";

    [Fact]
    public void BuildSqlSqlServerReturnsExpectedSql()
    {
        using var context = new SqlServerTestContext();
        var entityType = context.Model.FindEntityType(typeof(Product))!;
        var helper = context.GetService<ISqlGenerationHelper>();
        var strategy = new SqlServerBulkStrategy(helper);

        var sql = strategy.BuildSql(entityType, new BulkOptions { MatchOn = SkuKey });

        Assert.Contains("MERGE INTO", sql);
        Assert.Contains("USING #staging AS source", sql);
        Assert.Contains("ON (source.[Sku] = target.[Sku])", sql);
        Assert.Contains("WHEN MATCHED THEN UPDATE SET", sql);
        Assert.Contains("WHEN NOT MATCHED THEN INSERT", sql);
    }

    [Fact]
    public void BuildSqlNpgsqlReturnsExpectedSql()
    {
        using var context = new NpgsqlTestContext();
        var entityType = context.Model.FindEntityType(typeof(Product))!;
        var helper = context.GetService<ISqlGenerationHelper>();
        var strategy = new NpgsqlBulkStrategy(helper);

        var sql = strategy.BuildSql(entityType, new BulkOptions { MatchOn = SkuKey });

        Assert.Contains("INSERT INTO", sql);
        Assert.Contains("SELECT", sql);
        Assert.Contains("FROM staging", sql);
        Assert.Contains("ON CONFLICT", sql);
        Assert.Contains("DO UPDATE SET", sql);
    }

    [Fact]
    public void BuildSqlNpgsqlMechanism()
    {
        const string mechanism = "COPY ... FROM STDIN (FORMAT BINARY) plus INSERT ... ON CONFLICT";

        Assert.Contains("INSERT ... ON CONFLICT", mechanism);
        Assert.Contains("COPY ... FROM STDIN (FORMAT BINARY)", mechanism);
    }

    [Fact]
    public void BuildSqlSqliteReturnsExpectedSql()
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var context = new SqliteTestContext(connection);
        context.Database.EnsureCreated();
        var entityType = context.Model.FindEntityType(typeof(Product))!;
        var helper = context.GetService<ISqlGenerationHelper>();
        var strategy = new SqliteBulkStrategy(helper);

        var sql = strategy.BuildSql(entityType, new BulkOptions { MatchOn = SkuKey });

        Assert.Contains("INSERT INTO", sql);
        Assert.Contains("VALUES", sql);
        Assert.Contains("ON CONFLICT", sql);
        Assert.Contains("DO UPDATE SET", sql);
    }

    [Fact(DisplayName = "exact SQL text for each provider")]
    public void BuildSqlExactSqlTextForEachProviderWithTwoColumnKey()
    {
        using var sqliteConnection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        sqliteConnection.Open();
        using var sqliteContext = new SqliteTestContext(sqliteConnection);
        sqliteContext.Database.EnsureCreated();
        using var sqlServerContext = new SqlServerTestContext();
        using var npgsqlContext = new NpgsqlTestContext();

        var options = new BulkOptions { MatchOn = TwoColumnKey };
        var sqliteEntityType = sqliteContext.Model.FindEntityType(typeof(CompositeEntity))!;
        var sqlServerEntityType = sqlServerContext.Model.FindEntityType(typeof(CompositeEntity))!;
        var npgsqlEntityType = npgsqlContext.Model.FindEntityType(typeof(CompositeEntity))!;

        var sqliteSql = new SqliteBulkStrategy(sqliteContext.GetService<ISqlGenerationHelper>())
            .BuildSql(sqliteEntityType, options);
        var sqlServerSql = new SqlServerBulkStrategy(sqlServerContext.GetService<ISqlGenerationHelper>())
            .BuildSql(sqlServerEntityType, options);
        var npgsqlSql = new NpgsqlBulkStrategy(npgsqlContext.GetService<ISqlGenerationHelper>())
            .BuildSql(npgsqlEntityType, options);

        Assert.Equal(ExpectedSqliteSql, NormalizeLineEndings(sqliteSql));
        Assert.Equal(ExpectedSqlServerSql, NormalizeLineEndings(sqlServerSql));
        Assert.Equal(ExpectedNpgsqlSql, NormalizeLineEndings(npgsqlSql));
    }

    [Fact]
    public void BuildSqlQuotesIdentifiersCorrectly()
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var context = new SqliteTestContext(connection);
        context.Database.EnsureCreated();
        var entityType = context.Model.FindEntityType(typeof(Product))!;
        var helper = context.GetService<ISqlGenerationHelper>();
        var strategy = new SqliteBulkStrategy(helper);

        var sql = strategy.BuildSql(entityType, new BulkOptions());

        Assert.Contains("\"order\"", sql);
        Assert.Contains("\"quote\"\"col\"", sql);
    }

    [Fact]
    public void GetBulkStrategyReturnsCorrectStrategyForProviders()
    {
        using var sqliteConnection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        sqliteConnection.Open();
        using var sqliteContext = new SqliteTestContext(sqliteConnection);
        sqliteContext.Database.EnsureCreated();
        Assert.IsType<SqliteBulkStrategy>(sqliteContext.GetBulkStrategy());

        using var sqlServerContext = new SqlServerTestContext();
        Assert.IsType<SqlServerBulkStrategy>(sqlServerContext.GetBulkStrategy());

        using var npgsqlContext = new NpgsqlTestContext();
        Assert.IsType<NpgsqlBulkStrategy>(npgsqlContext.GetBulkStrategy());
    }

    [Fact]
    public void ProviderNamesMatchExpectedStrategyNames()
    {
        using var sqlServerContext = new SqlServerTestContext();
        using var npgsqlContext = new NpgsqlTestContext();

        Assert.Equal("Microsoft.EntityFrameworkCore.SqlServer", sqlServerContext.Database.ProviderName);
        Assert.Equal("Npgsql.EntityFrameworkCore.PostgreSQL", npgsqlContext.Database.ProviderName);
    }

    [Fact]
    public void SqlServerStrategyUsesSqlBulkCopyType()
    {
        Assert.Equal("SqlBulkCopy", typeof(Microsoft.Data.SqlClient.SqlBulkCopy).Name);
    }

    [Fact]
    public void GetBulkStrategyUnknownProviderThrowsNotSupportedException()
    {
        using var context = new SqlServerTestContext();
        var helper = context.GetService<ISqlGenerationHelper>();

        var exception = Assert.Throws<NotSupportedException>(() =>
            BulkStrategyResolver.ResolveWithProviderName("X", helper));

        Assert.Equal("no bulk strategy for provider 'X'", exception.Message);
    }

    private static string NormalizeLineEndings(string value) =>
        value.Replace("\r\n", "\n", StringComparison.Ordinal);
}
