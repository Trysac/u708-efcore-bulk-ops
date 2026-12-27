# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project
adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- Added bulk insert and upsert support for EF Core with provider-specific strategies for SQL Server, PostgreSQL, and SQLite.
- Initial project structure from the factory utility template.
- Fixed `BulkUpsertAsync` mutating the caller's `BulkOptions.MatchOn` when it defaulted to the primary key; the default is now kept local to the call.
- Fixed SQLite `BulkInsertAsync` exceeding the 32766-parameter limit: rows per statement are now `min(BatchSize, 32766 / column count)`, and an entity with more than 32766 columns throws `BulkOperationException` with code `too_many_columns`.
