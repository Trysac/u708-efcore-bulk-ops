using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Trysac.EfcoreBulkOps;

/// <summary>Bulk operation strategy for a specific database provider.</summary>
public interface IBulkStrategy
{
    /// <summary>Builds the SQL statement used by this strategy for the given entity type and options.</summary>
    string BuildSql(IEntityType entityType, BulkOptions options);

    /// <summary>Performs a bulk insert.</summary>
    Task<BulkResult> InsertAsync(DbContext context, IEntityType entityType, IEnumerable<object> entities, BulkOptions options, CancellationToken cancellationToken = default);

    /// <summary>Performs a bulk upsert.</summary>
    Task<BulkResult> UpsertAsync(DbContext context, IEntityType entityType, IEnumerable<object> entities, BulkOptions options, CancellationToken cancellationToken = default);
}
