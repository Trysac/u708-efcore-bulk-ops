# Provider-specific bulk operation strategies

Status: accepted (generated, pending human review)

## Context

Bulk insert and upsert need to be efficient for large datasets. EF Core's SaveChanges sends one statement per row, which is slow. We need to support SQL Server, PostgreSQL, and SQLite with their fast paths while maintaining model mapping fidelity.

## Decision

Implement provider-specific strategies implementing IBulkStrategy, selected at runtime based on the DbContext's provider name. SQL Server uses SqlBulkCopy and MERGE, PostgreSQL uses COPY and ON CONFLICT, SQLite uses batched parameterized INSERTs and row-by-row upsert within a transaction. All strategies read the EF Core model to respect column mappings, value converters, shadow properties, and owned types.

## Consequences

The code is modular and extensible; adding a new provider requires implementing IBulkStrategy. The library depends on provider-specific ADO.NET drivers (Microsoft.Data.SqlClient, Npgsql) and EF Core relational services. Transaction participation is handled by using the current ambient transaction.
