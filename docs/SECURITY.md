# Security

## Reporting a vulnerability

Open a private vulnerability report on the repository (Security tab) or email the maintainer listed in the
repository metadata. Please do not open a public issue for a suspected vulnerability. Expect an initial
answer within a week.

## Threat model

### Defended

- **Row values in SQL.** Row values never appear in SQL text. SQLite and SQL Server statements use
  parameters; PostgreSQL values travel inside the binary `COPY` stream. No data string is concatenated into
  a statement.
- **Identifiers.** Table, schema and column names come from the EF Core model and are never interpolated by
  hand. Every identifier is delimited by the provider's `ISqlGenerationHelper.DelimitIdentifier`, which also
  escapes embedded delimiters, so a column named `order` is quoted and a name containing a quote is escaped.
- **Repeated match keys.** Duplicate match keys inside one call are rejected with `DuplicateKeyException`
  before any statement is sent, so a repeated key cannot cause a partially written batch.
- **Staging data.** The SQL Server staging table is a session-scoped temporary table (`#staging`) and the
  PostgreSQL staging table is a session-scoped `TEMP` table, so their rows are not visible to other sessions.
- **Transactions.** Every command is assigned the caller's `DbTransaction` (`Database.CurrentTransaction`)
  when one exists, so the bulk work is part of the caller's transaction and a rollback discards it.

### Not defended

- **Authentication and authorization.** The library authenticates nothing and grants nothing. Connection
  strings and credentials belong to the host application; the database enforces permissions on the target
  table (including the right to use temporary tables for the PostgreSQL path).
- **Untrusted model metadata or callers.** The entity types, table and column names handed to the library are
  trusted developer input; the library does not sanitize an entity type supplied by an untrusted party.
- **Row content.** Rows are written as given. The library performs no range, length, format or business
  validation; constraints of the database are the only checks.
- **Intermediate failure without a transaction.** When the caller passes no transaction, each batch is sent
  as its own unit of work, so a failure after the first batch leaves the earlier batches written.
- **Concurrent writers.** The library adds no locking beyond what the database applies to its own statements
  and to the caller's transaction.
- **Transport encryption.** Encryption of the connection (for example TLS) is configured in the connection
  string; the library encrypts nothing itself.
- **A compromised server or provider.** A malicious database server or a tampered provider assembly is
  outside the threat model.

## Design rules that keep bulk statements safe

- Identifiers (table, schema, columns) are never interpolated by hand; they go through
  `ISqlGenerationHelper.DelimitIdentifier`.
- Row values are sent as parameters (SQLite, SQL Server) or in the binary `COPY` stream (PostgreSQL).
- Staging tables are session-scoped (`#staging` on SQL Server, `TEMP` table on PostgreSQL).
- Every command joins the caller's `DbTransaction` when one exists.
- Duplicate match keys inside one batch are rejected before any statement is sent.

## Data and secrets

The library stores nothing and calls no remote service. It reads the EF Core model and writes to the
database the caller configured. No secret is needed by the library; connection strings belong to the host
application. The repository holds no credentials, and CI runs gitleaks to keep it that way.

## Dependencies

Runtime dependencies are limited to `Microsoft.EntityFrameworkCore.Relational`, `Microsoft.Data.SqlClient`
and `Npgsql`. The provider packages (`Microsoft.EntityFrameworkCore.Sqlite`,
`Microsoft.EntityFrameworkCore.SqlServer`, `Npgsql.EntityFrameworkCore.PostgreSQL`) are development
dependencies used by the tests only. `dotnet list package --vulnerable` and OSV-Scanner run in every gate
run over the locked package graph.
