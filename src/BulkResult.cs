namespace Trysac.EfcoreBulkOps;

/// <summary>Outcome of a bulk operation.</summary>
public sealed class BulkResult
{
    /// <summary>Total number of rows affected by the operation.</summary>
    public long RowsAffected { get; init; }

    /// <summary>Number of rows inserted. Zero for insert operations.</summary>
    public long Inserted { get; init; }

    /// <summary>Number of rows updated. Zero for insert operations.</summary>
    public long Updated { get; init; }

    /// <summary>Creates a result with the given counts.</summary>
    public BulkResult(long rowsAffected, long inserted = 0, long updated = 0)
    {
        RowsAffected = rowsAffected;
        Inserted = inserted;
        Updated = updated;
    }
}
