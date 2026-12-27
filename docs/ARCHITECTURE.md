# Architecture

`Trysac.EfcoreBulkOps` is a small library that adds `BulkInsertAsync` and `BulkUpsertAsync` extension
methods to `DbContext`. It reads the EF Core model instead of re-declaring the column mapping, so store
column names, value converters, shadow properties and owned columns of the same table are written exactly
as the model defines them.

## Public API

| Type | Role |
|---|---|
| `DbContextBulkExtensions` | `BulkInsertAsync`, `BulkUpsertAsync` and `GetBulkStrategy`. |
| `BulkOptions` / `BulkOptionsBuilder<TEntity>` | `BatchSize` (default 1000, must be greater than zero) and `MatchOn`. |
| `BulkResult` | `RowsAffected`, `Inserted` and `Updated` counts. |
| `IBulkStrategy` | `BuildSql`, `InsertAsync` and `UpsertAsync` for one provider. |
| `BulkOperationException` / `DuplicateKeyException` | Failures with a machine-readable `Code`. |

## Model mapping

`Internal.ColumnCollector` walks `IEntityType.GetProperties()` and the navigations to owned types, asking
each property for its column name with `GetColumnName(StoreObjectIdentifier.Table(table, schema))`. Every
column keeps its `IProperty`, its compiled `IClrPropertyGetter` and its optional `ValueConverter`.
`ValueExtractor` reads the CLR value and converts it to the provider value when a converter exists.
Empty `MatchOn` falls back to the primary key.

## Strategies

- `SqliteBulkStrategy` — portable SQL path: batched parameterised `INSERT ... VALUES (...)` statements for
  inserts, and a per-row existence check plus `UPDATE` or `INSERT ... ON CONFLICT DO UPDATE` for upserts.
- `SqlServerBulkStrategy` — `SqlBulkCopy` into `#staging`, then `INSERT ... SELECT` or `MERGE INTO ...
  USING #staging` with `OUTPUT $action` to count inserts and updates.
- `NpgsqlBulkStrategy` — `CREATE TEMP TABLE staging`, `COPY ... FROM STDIN (FORMAT BINARY)` into it, then
  `INSERT ... SELECT ... ON CONFLICT (...) DO UPDATE SET ...`.

`BulkStrategyResolver` maps `Database.ProviderName` to a strategy and throws
`NotSupportedException("no bulk strategy for provider '<name>'")` for anything else.

## Identifiers, values and transactions

Identifiers are always delimited by the provider's `ISqlGenerationHelper.DelimitIdentifier`, so a column
named `order` is quoted and a name containing a quote is escaped. Values never appear in the SQL text: they
are always sent as parameters (SQLite, SQL Server) or as binary COPY values (PostgreSQL). Every command
uses the `DbTransaction` of `Database.CurrentTransaction`, so the bulk work joins the caller's transaction
and a rollback discards it.

`DbContextBulkExtensions` validates the options and rejects duplicate match keys inside one batch with
`DuplicateKeyException` before any statement is sent.

## Out of scope

Graphs with children, bulk delete, and copying generated keys back to the entities.
