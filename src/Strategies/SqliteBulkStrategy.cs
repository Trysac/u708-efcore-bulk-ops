using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Trysac.EfcoreBulkOps.Internal;

namespace Trysac.EfcoreBulkOps.Strategies;

internal sealed class SqliteBulkStrategy : IBulkStrategy
{
    // SQLite's default SQLITE_MAX_VARIABLE_NUMBER (32766) caps the parameters of one statement.
    private const int MaxParametersPerStatement = 32766;

    private readonly ISqlGenerationHelper _sqlGenerationHelper;

    public SqliteBulkStrategy(ISqlGenerationHelper sqlGenerationHelper)
    {
        _sqlGenerationHelper = sqlGenerationHelper;
    }

    public string BuildSql(IEntityType entityType, BulkOptions options)
    {
        var tableName = entityType.GetTableName()!;
        var schema = entityType.GetSchema();
        var columns = ColumnCollector.CollectColumns(entityType, tableName, schema);
        var matchColumns = GetMatchColumns(entityType, options, columns);

        var insertCols = string.Join(", ", columns.Select(c => _sqlGenerationHelper.DelimitIdentifier(c.ColumnName)));
        var parameterPlaceholders = string.Join(", ", columns.Select((c, i) => $"@p{i}"));
        var conflictTarget = string.Join(", ", matchColumns.Select(c => _sqlGenerationHelper.DelimitIdentifier(c.ColumnName)));
        var updateSet = string.Join(", ", columns.Where(c => !matchColumns.Contains(c)).Select(c => $"{_sqlGenerationHelper.DelimitIdentifier(c.ColumnName)} = excluded.{_sqlGenerationHelper.DelimitIdentifier(c.ColumnName)}"));

        return $@"INSERT INTO {_sqlGenerationHelper.DelimitIdentifier(tableName, schema)} ({insertCols})
VALUES ({parameterPlaceholders})
ON CONFLICT ({conflictTarget}) DO UPDATE SET {updateSet};";
    }

    public async Task<BulkResult> InsertAsync(DbContext context, IEntityType entityType, IEnumerable<object> entities, BulkOptions options, CancellationToken cancellationToken)
    {
        var connection = context.Database.GetDbConnection();
        await EnsureOpenAsync(connection, cancellationToken);
        var transaction = context.Database.CurrentTransaction?.GetDbTransaction();

        var tableName = entityType.GetTableName()!;
        var schema = entityType.GetSchema();
        var columns = ColumnCollector.CollectColumns(entityType, tableName, schema);

        if (columns.Count > MaxParametersPerStatement)
        {
            throw new BulkOperationException($"Entity type '{entityType.Name}' has {columns.Count} columns; SQLite allows at most {MaxParametersPerStatement} parameters per statement.", "too_many_columns");
        }

        var rowsPerStatement = Math.Max(1, Math.Min(options.BatchSize, MaxParametersPerStatement / columns.Count));
        long totalAffected = 0;
        var batch = new List<object>();
        foreach (var entity in entities)
        {
            batch.Add(entity);
            if (batch.Count >= rowsPerStatement)
            {
                totalAffected += await ExecuteBatchInsertAsync(connection, transaction, tableName, schema, columns, batch, cancellationToken);
                batch.Clear();
            }
        }
        if (batch.Count > 0)
        {
            totalAffected += await ExecuteBatchInsertAsync(connection, transaction, tableName, schema, columns, batch, cancellationToken);
        }

        return new BulkResult(totalAffected, totalAffected, 0);
    }

    public async Task<BulkResult> UpsertAsync(DbContext context, IEntityType entityType, IEnumerable<object> entities, BulkOptions options, CancellationToken cancellationToken)
    {
        var connection = context.Database.GetDbConnection();
        await EnsureOpenAsync(connection, cancellationToken);
        var transaction = context.Database.CurrentTransaction?.GetDbTransaction();

        var tableName = entityType.GetTableName()!;
        var schema = entityType.GetSchema();
        var columns = ColumnCollector.CollectColumns(entityType, tableName, schema);
        var matchColumns = GetMatchColumns(entityType, options, columns);

        long inserted = 0, updated = 0;
        foreach (var entity in entities)
        {
            var exists = await RowExistsAsync(connection, transaction, tableName, schema, matchColumns, entity, cancellationToken);
            if (exists)
            {
                updated += await ExecuteUpdateAsync(connection, transaction, tableName, schema, columns, matchColumns, entity, cancellationToken);
            }
            else
            {
                inserted += await ExecuteInsertAsync(connection, transaction, tableName, schema, columns, entity, cancellationToken);
            }
        }

        return new BulkResult(inserted + updated, inserted, updated);
    }

    private async Task<long> ExecuteBatchInsertAsync(DbConnection connection, DbTransaction? transaction, string tableName, string? schema, List<ColumnInfo> columns, List<object> entities, CancellationToken cancellationToken)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;

        var insertCols = string.Join(", ", columns.Select(c => _sqlGenerationHelper.DelimitIdentifier(c.ColumnName)));
        var valuePlaceholders = new List<string>();
        for (var i = 0; i < entities.Count; i++)
        {
            var rowPlaceholders = new List<string>();
            for (var j = 0; j < columns.Count; j++)
            {
                var paramName = $"@p{(i * columns.Count) + j}";
                rowPlaceholders.Add(paramName);
                var value = ValueExtractor.GetColumnValue(columns[j], entities[i]);
                cmd.Parameters.Add(CreateParameter(cmd, paramName, value));
            }
            valuePlaceholders.Add($"({string.Join(", ", rowPlaceholders)})");
        }

        cmd.CommandText = $"INSERT INTO {_sqlGenerationHelper.DelimitIdentifier(tableName, schema)} ({insertCols}) VALUES {string.Join(", ", valuePlaceholders)};";
        return await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<bool> RowExistsAsync(DbConnection connection, DbTransaction? transaction, string tableName, string? schema, List<ColumnInfo> matchColumns, object entity, CancellationToken cancellationToken)
    {
        var where = string.Join(" AND ", matchColumns.Select((c, i) => $"{_sqlGenerationHelper.DelimitIdentifier(c.ColumnName)} = @p{i}"));
        var sql = $"SELECT 1 FROM {_sqlGenerationHelper.DelimitIdentifier(tableName, schema)} WHERE {where} LIMIT 1;";
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = sql;
        for (var i = 0; i < matchColumns.Count; i++)
        {
            var value = ValueExtractor.GetColumnValue(matchColumns[i], entity);
            cmd.Parameters.Add(CreateParameter(cmd, $"@p{i}", value));
        }
        using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken);
    }

    private async Task<long> ExecuteUpdateAsync(DbConnection connection, DbTransaction? transaction, string tableName, string? schema, List<ColumnInfo> columns, List<ColumnInfo> matchColumns, object entity, CancellationToken cancellationToken)
    {
        var setColumns = columns.Where(c => !matchColumns.Contains(c)).ToList();
        var set = string.Join(", ", setColumns.Select((c, i) => $"{_sqlGenerationHelper.DelimitIdentifier(c.ColumnName)} = @p{i}"));
        var where = string.Join(" AND ", matchColumns.Select((c, i) => $"{_sqlGenerationHelper.DelimitIdentifier(c.ColumnName)} = @p{setColumns.Count + i}"));
        var sql = $"UPDATE {_sqlGenerationHelper.DelimitIdentifier(tableName, schema)} SET {set} WHERE {where};";
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = sql;
        for (var i = 0; i < setColumns.Count; i++)
        {
            var value = ValueExtractor.GetColumnValue(setColumns[i], entity);
            cmd.Parameters.Add(CreateParameter(cmd, $"@p{i}", value));
        }
        for (var i = 0; i < matchColumns.Count; i++)
        {
            var value = ValueExtractor.GetColumnValue(matchColumns[i], entity);
            cmd.Parameters.Add(CreateParameter(cmd, $"@p{setColumns.Count + i}", value));
        }
        return await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<long> ExecuteInsertAsync(DbConnection connection, DbTransaction? transaction, string tableName, string? schema, List<ColumnInfo> columns, object entity, CancellationToken cancellationToken)
    {
        var insertCols = string.Join(", ", columns.Select(c => _sqlGenerationHelper.DelimitIdentifier(c.ColumnName)));
        var paramNames = columns.Select((c, i) => $"@p{i}");
        var sql = $"INSERT INTO {_sqlGenerationHelper.DelimitIdentifier(tableName, schema)} ({insertCols}) VALUES ({string.Join(", ", paramNames)});";
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = sql;
        for (var i = 0; i < columns.Count; i++)
        {
            var value = ValueExtractor.GetColumnValue(columns[i], entity);
            cmd.Parameters.Add(CreateParameter(cmd, $"@p{i}", value));
        }
        return await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static DbParameter CreateParameter(DbCommand command, string name, object? value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value ?? DBNull.Value;
        return parameter;
    }

    private static async Task EnsureOpenAsync(DbConnection connection, CancellationToken cancellationToken)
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
