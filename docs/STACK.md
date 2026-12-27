# Stack

| Item | Choice |
|---|---|
| Language | C# 14 |
| Runtime | .NET 10 LTS (`net10.0`) |
| Library assembly | `Trysac.EfcoreBulkOps` (`src/Library.csproj`) |
| Tests | xUnit, `tests/Library.Tests.csproj` |

## Runtime dependencies

| Package | Version | Why |
|---|---|---|
| `Microsoft.EntityFrameworkCore.Relational` | >= 10, < 11 | Model metadata, `ISqlGenerationHelper`, store object identifiers. |
| `Microsoft.Data.SqlClient` | >= 7.0, < 8 | `SqlBulkCopy` and `SqlConnection` for the SQL Server strategy. |
| `Npgsql` | >= 10, < 11 | `NpgsqlConnection` binary `COPY` for the PostgreSQL strategy. |

## Development dependencies

| Package | Version | Why |
|---|---|---|
| `Microsoft.EntityFrameworkCore.Sqlite` | >= 10, < 11 | Real in-memory SQLite database in the tests. |
| `Microsoft.EntityFrameworkCore.SqlServer` | >= 10, < 11 | Builds the SQL Server model to check the SQL text. |
| `Npgsql.EntityFrameworkCore.PostgreSQL` | >= 10, < 11 | Builds the PostgreSQL model to check the SQL text. |

No other dependency is used. Restore runs in locked mode (`dotnet restore Library.sln --locked-mode`), so
the resolved graph is the one recorded in the `packages.lock.json` files.

## Tooling

`dotnet format` with `.editorconfig` for style, the .NET analyzers at `latest-recommended` with nullable
reference types and warnings as errors, Semgrep with the factory rules in `.semgrep/`, coverlet for line
coverage (threshold 80 % of the library), gitleaks, `dotnet list package --vulnerable` and OSV-Scanner. All
of them are driven by `dotnet run --project scripts/Check --`.
