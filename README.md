# Trysac.EfcoreBulkOps

Bulk insert and upsert for EF Core with SqlBulkCopy, PostgreSQL COPY and a portable SQL path, using the mapping of the model.

`SaveChanges` sends one statement per row, which is slow for large loads. This library reads the EF Core model of the `DbContext` and writes the rows with the bulk path of the database (SQL Server, PostgreSQL, SQLite), reusing the store column names, value converters, shadow properties and owned columns that the model already defines.

## Why not `SaveChanges`

`SaveChanges` sends one `INSERT`/`UPDATE` per row and tracks every entity. `BulkInsertAsync` sends the rows in batches through the provider path (batched parameterised `INSERT` on SQLite, `SqlBulkCopy` into a `#staging` table on SQL Server, or binary `COPY` into a temporary table on PostgreSQL), and `BulkUpsertAsync` uses the same staging or copy path on SQL Server and PostgreSQL. On SQLite, `BulkUpsertAsync` runs one `SELECT`, then one `INSERT` or `UPDATE`, per row. Both return only the counts. They do not use the change tracker and do not copy generated keys back to the entities; use `SaveChanges` when you need either of those.

## Installation

The package is not published to a registry. Clone the repository and add a project reference to `src/Library.csproj`:

```
dotnet add reference ../path/to/Trysac.EfcoreBulkOps/src/Library.csproj
```

Add the provider package of the database you use:

```
dotnet add package Microsoft.EntityFrameworkCore.SqlServer
dotnet add package Npgsql.EntityFrameworkCore.PostgreSQL
dotnet add package Microsoft.EntityFrameworkCore.Sqlite
```

## Usage

```csharp
using Microsoft.EntityFrameworkCore;
using Trysac.EfcoreBulkOps;

// ShopDbContext is your DbContext with DbSet<Product> Products; rows is IEnumerable<Product>
await using var context = new ShopDbContext(
    new DbContextOptionsBuilder<ShopDbContext>().UseSqlite("Data Source=shop.db").Options);
BulkResult insert = await context.BulkInsertAsync(rows);
BulkResult upsert = await context.BulkUpsertAsync(rows, o => o.MatchOn(x => x.Sku));
// insert.RowsAffected, upsert.Inserted, upsert.Updated
```

## Public API

| Member | Behaviour |
|---|---|
| `DbContextBulkExtensions.BulkInsertAsync` | Extension method on `DbContext`; inserts the rows in batches and returns `BulkResult`. |
| `DbContextBulkExtensions.BulkUpsertAsync` | Extension method on `DbContext`; updates rows that match the key and inserts the rest, returns `BulkResult`. |
| `DbContextBulkExtensions.GetBulkStrategy` | Returns the `IBulkStrategy` that `BulkStrategyResolver` selected from `Database.ProviderName`. |
| `BulkOptions` / `BulkOptionsBuilder<TEntity>` | `BatchSize` (default 1000, must be greater than zero) and `MatchOn`. |
| `BulkResult` | `RowsAffected`, `Inserted`, `Updated`. |
| `IBulkStrategy` | `BuildSql`, `InsertAsync`, `UpsertAsync`; `BuildSql` returns the SQL text for one provider. |
| `BulkOperationException`, `DuplicateKeyException` | Operation failures; `DuplicateKeyException` names the repeated match key and carries a machine-readable `Code`. |

Options and errors:

- `BatchSize` of 0 throws `ArgumentOutOfRangeException`.
- On SQLite a statement takes at most 32766 parameters, so `BulkInsertAsync` writes `min(BatchSize, 32766 / column count)` rows per statement (at least one). An entity with more than 32766 columns throws `BulkOperationException` with code `too_many_columns`.
- `MatchOn` selects the key columns; when it is not set, the upsert matches on the primary key.
- Two rows with the same match key in one call throw `DuplicateKeyException` before any statement is sent.
- An unknown `Database.ProviderName` throws `NotSupportedException` with the message `no bulk strategy for provider '<name>'`.
- The bulk commands are assigned `Database.CurrentTransaction` when one exists, so a rollback discards the work.

Limits: graphs with children, bulk delete and copying generated keys back to the entities are out of scope.

## How to verify

```
dotnet run --project scripts/Check --
```

The tests use a real SQLite database in memory with an open connection (`Data Source=:memory:`), never the EF in-memory provider. SQLite runs for real; SQL Server and PostgreSQL are checked by the SQL text and the column mapping only, because no server is available in the test environment. No test touches the network.

## Documentation

- [Architecture](docs/ARCHITECTURE.md)
- [Security](docs/SECURITY.md)
- [Testing](docs/TESTING.md)
- [Project](docs/PROJECT.md)
- [Stack](docs/STACK.md)

## License

MIT
