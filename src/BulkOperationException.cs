namespace Trysac.EfcoreBulkOps;

/// <summary>Base exception for bulk operation failures.</summary>
public class BulkOperationException : Exception
{
    /// <summary>Machine-readable error code.</summary>
    public string Code { get; }

    /// <inheritdoc/>
    public BulkOperationException(string message, string code) : base(message)
    {
        Code = code;
    }

    /// <inheritdoc/>
    public BulkOperationException(string message, string code, Exception innerException) : base(message, innerException)
    {
        Code = code;
    }
}

/// <summary>Thrown when an upsert detects duplicate match keys within the batch.</summary>
public sealed class DuplicateKeyException : BulkOperationException
{
    /// <inheritdoc/>
    public DuplicateKeyException(string keyDescription)
        : base($"Duplicate key detected for {keyDescription}.", "duplicate_key")
    {
        KeyDescription = keyDescription;
    }

    /// <summary>Human-readable description of the duplicate key.</summary>
    public string KeyDescription { get; }
}
