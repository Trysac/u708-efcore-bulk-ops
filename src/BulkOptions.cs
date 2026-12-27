using System.Linq.Expressions;

namespace Trysac.EfcoreBulkOps;

/// <summary>Options for bulk operations.</summary>
public sealed class BulkOptions
{
    private const int DefaultBatchSize = 1000;
    private string[]? _matchOn;

    /// <summary>Number of rows processed per batch. Must be greater than zero.</summary>
    public int BatchSize { get; set; } = DefaultBatchSize;

    /// <summary>Property names used to match existing rows for upsert. Null or empty means primary key.</summary>
    public IReadOnlyList<string>? MatchOn
    {
        get => _matchOn;
        set => _matchOn = value == null ? null : value.ToArray();
    }

    /// <summary>Validates the options.</summary>
    internal void Validate()
    {
        if (BatchSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(BatchSize), "BatchSize must be greater than zero.");
        }
    }
}

/// <summary>Fluent builder for bulk options.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
public sealed class BulkOptionsBuilder<TEntity>
    where TEntity : class
{
    private readonly BulkOptions _options;

    internal BulkOptionsBuilder(BulkOptions options)
    {
        _options = options;
    }

    /// <summary>Sets the property to use for matching existing rows in an upsert.</summary>
    public BulkOptionsBuilder<TEntity> MatchOn<TProperty>(Expression<Func<TEntity, TProperty>> propertyExpression)
    {
        ArgumentNullException.ThrowIfNull(propertyExpression);

        var member = GetMemberExpression(propertyExpression.Body);
        if (member == null)
        {
            throw new ArgumentException("Expression must be a property access.", nameof(propertyExpression));
        }

        var propertyName = member.Member.Name;
        var existing = _options.MatchOn == null ? Array.Empty<string>() : _options.MatchOn.ToArray();
        var newArray = new string[existing.Length + 1];
        existing.CopyTo(newArray, 0);
        newArray[^1] = propertyName;
        _options.MatchOn = newArray;
        return this;
    }

    private static MemberExpression? GetMemberExpression(Expression expression)
    {
        if (expression is MemberExpression member)
        {
            return member;
        }

        if (expression is UnaryExpression unary && unary.Operand is MemberExpression operand)
        {
            return operand;
        }

        return null;
    }
}
