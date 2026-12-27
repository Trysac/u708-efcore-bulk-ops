# 1. One bulk strategy per provider, chosen from the model

## Context

`SaveChanges` sends one statement per row. Large loads need the fast path of each database, and each
database has a different one: SQLite accepts only portable SQL, SQL Server has `SqlBulkCopy` plus `MERGE`,
PostgreSQL has binary `COPY` plus `INSERT ... ON CONFLICT`. The column mapping, value converters, shadow
properties and owned columns must stay the ones EF Core already knows, so the library has to read the model
rather than ask the caller to repeat it.

## Decision

- `IBulkStrategy` is the seam: `BuildSql`, `InsertAsync` and `UpsertAsync` for one entity type.
- `BulkStrategyResolver` picks the strategy from `DbContext.Database.ProviderName`
  (`Microsoft.EntityFrameworkCore.SqlServer`, `Npgsql.EntityFrameworkCore.PostgreSQL`,
  `Microsoft.EntityFrameworkCore.Sqlite`) and throws
  `NotSupportedException("no bulk strategy for provider '<name>'")` otherwise. An unknown provider never
  silently falls back to the slow path.
- `Internal.ColumnCollector` derives the columns from the model, resolving each property's store column
  name, compiled getter and value converter, and walking owned navigations that share the table.
- Identifiers are delimited through the provider's `ISqlGenerationHelper`; values are always parameters or
  binary `COPY` values.
- `BulkOptions.MatchOn` selects the upsert key and falls back to the primary key; duplicate keys in one
  batch throw `DuplicateKeyException` before any statement is sent.

## Consequences

The fast paths are real: `SqlBulkCopy` into `#staging` plus `MERGE` on SQL Server, `COPY ... FROM STDIN
(FORMAT BINARY)` plus `INSERT ... ON CONFLICT` on PostgreSQL, batched parameterised `INSERT` on SQLite.
`BuildSql` makes the generated SQL testable without a server, which is how SQL Server and PostgreSQL are
verified in this repository. Graphs with children, bulk delete and reading generated keys back are out of
scope, which keeps the strategy contract small.
