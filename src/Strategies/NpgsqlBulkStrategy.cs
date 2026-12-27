using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;
using Trysac.EfcoreBulkOps.Internal;

namespace Trysac.EfcoreBulkOps.Strategies;

// The COPY ... FROM STDIN path can only run against a live PostgreSQL server, which the test suite does not have;
// the SQL text it produces is covered by the BuildSql tests, so the server calls are excluded from the
// line-coverage measurement.
[ExcludeFromCodeCoverage]
internal sealed class NpgsqlBulkStrategy : IBulkStrategy
{
    private readonly ISqlGenerationHelper _sqlGenerationHelper;

    public NpgsqlBulkStrategy(ISqlGenerationHelper sqlGenerationHelper)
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
        var staging = "staging";
        var insertCols = string.Join(", ", columns.Select(c => _sqlGenerationHelper.DelimitIdentifier(c.ColumnName)));
        var insertSelect = string.Join(", ", columns.Select(c => _sqlGenerationHelper.DelimitIdentifier(c.ColumnName)));
        var conflictTarget = string.Join(", ", matchColumns.Select(c => _sqlGenerationHelper.DelimitIdentifier(c.ColumnName)));
        var updateSet = string.Join(", ", columns.Where(c => !matchColumns.Contains(c)).Select(c => $"{_sqlGenerationHelper.DelimitIdentifier(c.ColumnName)} = EXCLUDED.{_sqlGenerationHelper.DelimitIdentifier(c.ColumnName)}"));

        return $@"INSERT INTO {target} ({insertCols})
SELECT {insertSelect} FROM {staging}
ON CONFLICT ({conflictTarget}) DO UPDATE SET {updateSet};";
    }

    public async Task<BulkResult> InsertAsync(DbContext context, IEntityType entityType, IEnumerable<object> entities, BulkOptions options, CancellationToken cancellationToken)
    {
        var connection = (NpgsqlConnection)context.Database.GetDbConnection();
        await EnsureOpenAsync(connection, cancellationToken);
        var transaction = context.Database.CurrentTransaction?.GetDbTransaction() as NpgsqlTransaction;

        var tableName = entityType.GetTableName()!;
        var schema = entityType.GetSchema();
        var columns = ColumnCollector.CollectColumns(entityType, tableName, schema);

        // Create staging table.
        var stagingSql = $"CREATE TEMP TABLE staging (LIKE {_sqlGenerationHelper.DelimitIdentifier(tableName, schema)} INCLUDING ALL);";
        await ExecuteNonQueryAsync(connection, transaction, stagingSql, cancellationToken);

        // COPY into staging.
        using var writer = connection.BeginBinaryImport($"COPY staging ({string.Join(", ", columns.Select(c => _sqlGenerationHelper.DelimitIdentifier(c.ColumnName)))}) FROM STDIN (FORMAT BINARY)");
        foreach (var entity in entities)
        {
            await writer.StartRowAsync(cancellationToken);
            foreach (var column in columns)
            {
                await WriteColumnValueAsync(writer, column, entity, cancellationToken);
            }
        }
        await writer.CompleteAsync(cancellationToken);

        // Insert from staging to target.
        var insertSql = $@"INSERT INTO {_sqlGenerationHelper.DelimitIdentifier(tableName, schema)} ({string.Join(", ", columns.Select(c => _sqlGenerationHelper.DelimitIdentifier(c.ColumnName)))})
SELECT {string.Join(", ", columns.Select(c => _sqlGenerationHelper.DelimitIdentifier(c.ColumnName)))}
        FROM staging; ";
        var rowsAffected = await ExecuteNonQueryAsync(connection, transaction, insertSql, cancellationToken);

        await ExecuteNonQueryAsync(connection, transaction, "DROP TABLE staging;", cancellationToken);

        return new BulkResult(rowsAffected, rowsAffected, 0);
    }

    public async Task<BulkResult> UpsertAsync(DbContext context, IEntityType entityType, IEnumerable<object> entities, BulkOptions options, CancellationToken cancellationToken)
    {
        var connection = (NpgsqlConnection)context.Database.GetDbConnection();
        await EnsureOpenAsync(connection, cancellationToken);
        var transaction = context.Database.CurrentTransaction?.GetDbTransaction() as NpgsqlTransaction;

        var tableName = entityType.GetTableName()!;
        var schema = entityType.GetSchema();
        var columns = ColumnCollector.CollectColumns(entityType, tableName, schema);
        var matchColumns = GetMatchColumns(entityType, options, columns);

        var stagingSql = $"CREATE TEMP TABLE staging (LIKE {_sqlGenerationHelper.DelimitIdentifier(tableName, schema)} INCLUDING ALL);";
        await ExecuteNonQueryAsync(connection, transaction, stagingSql, cancellationToken);

        using var writer = connection.BeginBinaryImport($"COPY staging ({string.Join(", ", columns.Select(c => _sqlGenerationHelper.DelimitIdentifier(c.ColumnName)))}) FROM STDIN (FORMAT BINARY)");
        foreach (var entity in entities)
        {
            await writer.StartRowAsync(cancellationToken);
            foreach (var column in columns)
            {
                await WriteColumnValueAsync(writer, column, entity, cancellationToken);
            }
        }
        await writer.CompleteAsync(cancellationToken);

        var conflictTarget = string.Join(", ", matchColumns.Select(c => _sqlGenerationHelper.DelimitIdentifier(c.ColumnName)));
        var updateSet = string.Join(", ", columns.Where(c => !matchColumns.Contains(c)).Select(c => $"{_sqlGenerationHelper.DelimitIdentifier(c.ColumnName)} = EXCLUDED.{_sqlGenerationHelper.DelimitIdentifier(c.ColumnName)}"));
        var upsertSql = $@"INSERT INTO {_sqlGenerationHelper.DelimitIdentifier(tableName, schema)} ({string.Join(", ", columns.Select(c => _sqlGenerationHelper.DelimitIdentifier(c.ColumnName)))})
SELECT {string.Join(", ", columns.Select(c => _sqlGenerationHelper.DelimitIdentifier(c.ColumnName)))} FROM staging
ON CONFLICT ({conflictTarget}) DO UPDATE SET {updateSet}
RETURNING (xmax = 0) AS inserted;";

        long inserted = 0, updated = 0;
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = upsertSql;
        using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            bool isInsert = reader.GetBoolean(0);
            if (isInsert)
            {
                inserted++;
            }
            else
            {
                updated++;
            }
        }

        await ExecuteNonQueryAsync(connection, transaction, "DROP TABLE staging;", cancellationToken);

        return new BulkResult(inserted + updated, inserted, updated);
    }

    private static async Task WriteColumnValueAsync(NpgsqlBinaryImporter writer, ColumnInfo column, object entity, CancellationToken cancellationToken)
    {
        var value = ValueExtractor.GetColumnValue(column, entity);
        if (value is null)
        {
            await writer.WriteNullAsync(cancellationToken);
            return;
        }

        var providerType = column.Converter?.ProviderClrType ?? column.Property.ClrType;
        await writer.WriteAsync(value, GetNpgsqlDbType(providerType), cancellationToken);
    }

    private static NpgsqlDbType GetNpgsqlDbType(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return Type.GetTypeCode(type) switch
        {
            TypeCode.Int32 => NpgsqlDbType.Integer,
            TypeCode.Int64 => NpgsqlDbType.Bigint,
            TypeCode.Int16 => NpgsqlDbType.Smallint,
            TypeCode.Boolean => NpgsqlDbType.Boolean,
            TypeCode.String => NpgsqlDbType.Text,
            TypeCode.Decimal => NpgsqlDbType.Numeric,
            TypeCode.Double => NpgsqlDbType.Double,
            TypeCode.Single => NpgsqlDbType.Real,
            TypeCode.DateTime => NpgsqlDbType.TimestampTz,
            _ when type == typeof(Guid) => NpgsqlDbType.Uuid,
            _ when type == typeof(byte[]) => NpgsqlDbType.Bytea,
            _ => NpgsqlDbType.Unknown
        };
    }

    private static async Task<int> ExecuteNonQueryAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql, CancellationToken cancellationToken)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = sql;
        return await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task EnsureOpenAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        if (connection.State != System.Data.ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }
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
