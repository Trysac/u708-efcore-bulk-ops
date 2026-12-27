# Testing

Tests live in `tests/Library.Tests.csproj` (xUnit). They use a real SQLite database in memory with an open
connection (`Data Source=:memory:`), never the EF in-memory provider, and they touch no network and no
remote service.

## What is verified

| File | What it covers |
|---|---|
| `tests/BulkInsertTests.cs` | Bulk insert of 10,000 rows in SQLite returning `RowsAffected` 10,000; batching by `BatchSize`; a rollback leaves no rows (`a rollback leaves no rows`). |
| `tests/BulkUpsertTests.cs` | Upsert with 3 existing and 2 new rows returning `Inserted` 2 and `Updated` 3; upsert without `MatchOn` matching on the primary key; a duplicate match key in one call throwing `DuplicateKeyException` before any statement. |
| `tests/BulkSqlGenerationTests.cs` | `BuildSql` text for SQLite, SQL Server and PostgreSQL with a two-column key (`exact SQL text for each provider`); identifier quoting and escaping (`order`, a name containing a quote); strategy resolution from `Database.ProviderName`, including `NotSupportedException` for an unknown provider; model mapping (an enum stored as text, shadow properties, owned columns) through the SQLite round-trip. |
| `tests/OptionsTests.cs` | `BulkOptions` validation, including `BatchSize` 0 throwing `ArgumentOutOfRangeException`. |
| `tests/ExceptionTests.cs` | The exception types `BulkOperationException` and `DuplicateKeyException`. |
| `tests/TestUtilities.cs` | Shared helpers used by the test classes. |

SQLite runs for real. SQL Server and PostgreSQL are checked by the SQL text and the column mapping only,
because no server is available in the test environment; the strategies compile their commands against
`Microsoft.Data.SqlClient` and `Npgsql` types but are never connected to a live database.

## Commands

```
dotnet restore Library.sln --locked-mode
dotnet test Library.sln
dotnet run --project scripts/Check --
```

The quality gates run formatting, the analyzer build (warnings are errors), Semgrep, the tests under
coverlet with a line coverage threshold of 80 % of the library, the documentation manifest, gitleaks,
`dotnet list package --vulnerable` and OSV-Scanner. They stop at the first failure.
