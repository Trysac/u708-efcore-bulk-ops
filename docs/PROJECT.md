# Project record

## Problem

`SaveChanges` sends one statement per row and is slow for large loads. This library reads the EF Core model
and loads the rows with the fast path of each database, with the same column names and converters.

## Scope

In scope, with the acceptance items this repository is verified against:

1. `context.BulkInsertAsync(rows)` inserts 10,000 rows in SQLite through batched parameterised `INSERT`
   statements and returns `RowsAffected` 10,000.
2. `context.BulkUpsertAsync(rows, o => o.MatchOn(x => x.Sku))` updates existing rows and inserts new ones;
   with 3 existing and 2 new it returns `Inserted` 2 and `Updated` 3.
3. The provider picks the strategy: `Microsoft.EntityFrameworkCore.SqlServer` uses `SqlBulkCopy` into
   `#staging` plus `MERGE`, `Npgsql.EntityFrameworkCore.PostgreSQL` uses `COPY ... FROM STDIN (FORMAT BINARY)`
   plus `INSERT ... ON CONFLICT`; SQLite uses the portable SQL path.
4. `strategy.BuildSql(entityType, options)` returns the exact SQL; tests compare the text for the three
   providers with a two-column key (`exact SQL text for each provider`).
5. Identifiers are always quoted by the provider's `ISqlGenerationHelper`: a column named `order` works and
   a name with a quote is escaped.
6. Value converters, shadow properties and owned columns of the same table are written; a test stores an
   enum as text and reads `Active`.
7. The work joins the current transaction: a rollback leaves 0 rows (`a rollback leaves no rows`).
8. `BatchSize` 0 throws `ArgumentOutOfRangeException`, and an upsert without `MatchOn` uses the primary key.
9. Two rows with the same match key in one call throw `DuplicateKeyException` that names the key before any
   statement is sent.
10. An unknown provider throws `NotSupportedException` with message `no bulk strategy for provider 'X'`.

Out of scope: graphs with children, bulk delete and generated keys copied back to the entities.

## Public API

`BulkInsertAsync`, `BulkUpsertAsync`, `GetBulkStrategy`, `BulkOptions`, `BulkOptionsBuilder<TEntity>`,
`BulkResult`, `IBulkStrategy`, and the exceptions `BulkOperationException` and `DuplicateKeyException`.

## Distribution

Public open-source project under the MIT licence. Package metadata and the publishing workflow are prepared
(dry run) but the package is not uploaded to a registry, so installation is from the repository as a project
reference to `src/Library.csproj`. The repository is generic: no employer code, data, names or context.

## Known limits

SQLite runs for real in the tests, while SQL Server and PostgreSQL are checked by the SQL text and the
column mapping only, because no server is available. `README.md` states exactly that.
