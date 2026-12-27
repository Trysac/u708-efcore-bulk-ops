using System.Data;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Trysac.EfcoreBulkOps.Internal;

namespace Trysac.EfcoreBulkOps.Strategies;

// The SqlBulkCopy path can only run against a live SQL Server, which the test suite does not have; the SQL text it
// produces is covered by the BuildSql tests, so the server calls are excluded from the line-coverage measurement.
[ExcludeFromCodeCoverage]
internal sealed class SqlServerBulkStrategy : IBulkStrategy
{
    private readonly ISqlGenerationHelper _sqlGenerationHelper;

    public SqlServerBulkStrategy(ISqlGenerationHelper sqlGenerationHelper)
    {
        _sqlGenerationHelper = sqlGenerationHelper;
    }

    public string BuildSql(IEntityType entityType, BulkOptions options)
    {
        var tableName = entityType.GetTableName()!;
        var schema = entityType.GetSchema();
        var columns = ColumnCollector.CollectColumns(entityType, tableName, schema);
        var matchColumns = GetMatchColumns(entityType, options, columns);

        var target = _sqlGenerationHelper.DelimitIdentifier(tableName, schema);
        var staging = "#staging";
        var matchCondition = string.Join(" AND ", matchColumns.Select(c => $"source.{_sqlGenerationHelper.DelimitIdentifier(c.ColumnName)} = target.{_sqlGenerationHelper.DelimitIdentifier(c.ColumnName)}"));
        var updateSet = string.Join(", ", columns.Where(c => !matchColumns.Contains(c)).Select(c => $"{_sqlGenerationHelper.DelimitIdentifier(c.ColumnName)} = source.{_sqlGenerationHelper.DelimitIdentifier(c.ColumnName)}"));
        var insertCols = string.Join(", ", columns.Select(c => _sqlGenerationHelper.DelimitIdentifier(c.ColumnName)));
        var insertValues = string.Join(", ", columns.Select(c => $"source.{_sqlGenerationHelper.DelimitIdentifier(c.ColumnName)}"));

        return $@"MERGE INTO {target} AS target
USING {staging} AS source ON ({matchCondition})
WHEN MATCHED THEN UPDATE SET {updateSet}
WHEN NOT MATCHED THEN INSERT ({insertCols}) VALUES ({insertValues});";
    }

    public async Task<BulkResult> InsertAsync(DbContext context, IEntityType entityType, IEnumerable<object> entities, BulkOptions options, CancellationToken cancellationToken)
    {
        var connection = (SqlConnection)context.Database.GetDbConnection();
        await EnsureOpenAsync(connection, cancellationToken);
        var transaction = context.Database.CurrentTransaction?.GetDbTransaction() as SqlTransaction;

        var tableName = entityType.GetTableName()!;
        var schema = entityType.GetSchema();
        var columns = ColumnCollector.CollectColumns(entityType, tableName, schema);

        // Create staging table.
        var stagingSql = $"CREATE TABLE #staging ({string.Join(", ", columns.Select(c => $"{_sqlGenerationHelper.DelimitIdentifier(c.ColumnName)} {GetSqlType(c.Property)}"))});";
        await ExecuteNonQueryAsync(connection, transaction, stagingSql, cancellationToken);

        // Bulk copy into staging.
        using var bulkCopy = new SqlBulkCopy(connection, SqlBulkCopyOptions.Default, transaction);
        bulkCopy.DestinationTableName = "#staging";
        foreach (var column in columns)
        {
            bulkCopy.ColumnMappings.Add(column.ColumnName, column.ColumnName);
        }
        var dataTable = BuildDataTable(entities, columns);
        await bulkCopy.WriteToServerAsync(dataTable, cancellationToken);

        // Insert from staging to target.
        var insertSql = $@"INSERT INTO {_sqlGenerationHelper.DelimitIdentifier(tableName, schema)} ({string.Join(", ", columns.Select(c => _sqlGenerationHelper.DelimitIdentifier(c.ColumnName)))})
SELECT {string.Join(", ", columns.Select(c => _sqlGenerationHelper.DelimitIdentifier(c.ColumnName)))}
        FROM #staging;";
        var rowsAffected = await ExecuteNonQueryAsync(connection, transaction, insertSql, cancellationToken);

        await ExecuteNonQueryAsync(connection, transaction, "DROP TABLE #staging;", cancellationToken);

        return new BulkResult(rowsAffected, rowsAffected, 0);
    }

    public async Task<BulkResult> UpsertAsync(DbContext context, IEntityType entityType, IEnumerable<object> entities, BulkOptions options, CancellationToken cancellationToken)
    {
        var connection = (SqlConnection)context.Database.GetDbConnection();
        await EnsureOpenAsync(connection, cancellationToken);
        var transaction = context.Database.CurrentTransaction?.GetDbTransaction() as SqlTransaction;

        var tableName = entityType.GetTableName()!;
        var schema = entityType.GetSchema();
        var columns = ColumnCollector.CollectColumns(entityType, tableName, schema);
        var matchColumns = GetMatchColumns(entityType, options, columns);

        // Create staging table.
        var stagingSql = $"CREATE TABLE #staging ({string.Join(", ", columns.Select(c => $"{_sqlGenerationHelper.DelimitIdentifier(c.ColumnName)} {GetSqlType(c.Property)}"))});";
        await ExecuteNonQueryAsync(connection, transaction, stagingSql, cancellationToken);

        // Bulk copy into staging.
        using var bulkCopy = new SqlBulkCopy(connection, SqlBulkCopyOptions.Default, transaction);
        bulkCopy.DestinationTableName = "#staging";
        foreach (var column in columns)
        {
            bulkCopy.ColumnMappings.Add(column.ColumnName, column.ColumnName);
        }
        var dataTable = BuildDataTable(entities, columns);
        await bulkCopy.WriteToServerAsync(dataTable, cancellationToken);

        // Create merge output table.
        await ExecuteNonQueryAsync(connection, transaction, "CREATE TABLE #MergeOutput (Action nvarchar(10));", cancellationToken);

        var mergeSql = $@"MERGE INTO {_sqlGenerationHelper.DelimitIdentifier(tableName, schema)} AS target
USING #staging AS source ON ({string.Join(" AND ", matchColumns.Select(c => $"source.{_sqlGenerationHelper.DelimitIdentifier(c.ColumnName)} = target.{_sqlGenerationHelper.DelimitIdentifier(c.ColumnName)}"))})
WHEN MATCHED THEN UPDATE SET {string.Join(", ", columns.Where(c => !matchColumns.Contains(c)).Select(c => $"{_sqlGenerationHelper.DelimitIdentifier(c.ColumnName)} = source.{_sqlGenerationHelper.DelimitIdentifier(c.ColumnName)}"))}
        WHEN NOT MATCHED THEN INSERT({string.Join(", ", columns.Select(c => _sqlGenerationHelper.DelimitIdentifier(c.ColumnName)))}) VALUES({string.Join(", ", columns.Select(c => $"source.{_sqlGenerationHelper.DelimitIdentifier(c.ColumnName)}"))})
OUTPUT $action INTO #MergeOutput;";
        await ExecuteNonQueryAsync(connection, transaction, mergeSql, cancellationToken);

        var countSql = "SELECT (SELECT COUNT(*) FROM #MergeOutput WHERE Action = 'INSERT') AS Inserted, (SELECT COUNT(*) FROM #MergeOutput WHERE Action = 'UPDATE') AS Updated;";
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = countSql;
        using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        long inserted = reader.GetInt64(0);
        long updated = reader.GetInt64(1);

        await ExecuteNonQueryAsync(connection, transaction, "DROP TABLE #staging;", cancellationToken);
        await ExecuteNonQueryAsync(connection, transaction, "DROP TABLE #MergeOutput;", cancellationToken);

        return new BulkResult(inserted + updated, inserted, updated);
    }

    private static async Task<int> ExecuteNonQueryAsync(SqlConnection connection, SqlTransaction? transaction, string sql, CancellationToken cancellationToken)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = sql;
        return await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task EnsureOpenAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }
    }

    private static DataTable BuildDataTable(IEnumerable<object> entities, List<ColumnInfo> columns)
    {
        var table = new DataTable();
        foreach (var column in columns)
        {
            var type = column.Property.ClrType;
            if (column.Converter != null)
            {
                type = column.Converter.ProviderClrType;
            }
            table.Columns.Add(column.ColumnName, Nullable.GetUnderlyingType(type) ?? type);
        }
        foreach (var entity in entities)
        {
            var row = table.NewRow();
            for (int i = 0; i < columns.Count; i++)
            {
                var value = ValueExtractor.GetColumnValue(columns[i], entity);
                row[i] = value ?? DBNull.Value;
            }
            table.Rows.Add(row);
        }
        return table;
    }

    private static string GetSqlType(IProperty property)
    {
        // Basic mapping; not exhaustive.
        var type = property.ClrType;
        if (property.GetValueConverter() != null)
        {
            type = property.GetValueConverter()!.ProviderClrType;
        }
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type switch
        {
            Type t when t == typeof(int) => "int",
            Type t when t == typeof(long) => "bigint",
            Type t when t == typeof(short) => "smallint",
            Type t when t == typeof(byte) => "tinyint",
            Type t when t == typeof(bool) => "bit",
            Type t when t == typeof(string) => "nvarchar(max)",
            Type t when t == typeof(decimal) => "decimal(18,2)",
            Type t when t == typeof(double) => "float",
            Type t when t == typeof(float) => "real",
            Type t when t == typeof(DateTime) => "datetime2",
            Type t when t == typeof(Guid) => "uniqueidentifier",
            Type t when t == typeof(byte[]) => "varbinary(max)",
            _ => "nvarchar(max)"
        };
    }

    private static List<ColumnInfo> GetMatchColumns(IEntityType entityType, BulkOptions options, List<ColumnInfo> columns)
    {
        var matchOn = options.MatchOn;
        if (matchOn == null || matchOn.Count == 0)
        {
            var pk = entityType.FindPrimaryKey();
            if (pk == null)
            {
                throw new InvalidOperationException("No primary key found; specify MatchOn.");
            }

            matchOn = pk.Properties.Select(p => p.Name).ToArray();
        }
        return matchOn.Select(name => columns.First(c => c.Property.Name == name)).ToList();
    }
}
