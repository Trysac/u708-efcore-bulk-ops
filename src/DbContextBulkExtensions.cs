using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Trysac.EfcoreBulkOps.Internal;
using Trysac.EfcoreBulkOps.Strategies;

namespace Trysac.EfcoreBulkOps;

/// <summary>Bulk operation extension methods for DbContext.</summary>
public static class DbContextBulkExtensions
{
    /// <inheritdoc/>
    public static Task<BulkResult> BulkInsertAsync<TEntity>(this DbContext context, IEnumerable<TEntity> entities, BulkOptions? options = null, CancellationToken cancellationToken = default)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(entities);

        var entityType = context.Model.FindEntityType(typeof(TEntity));
        if (entityType == null)
        {
            throw new InvalidOperationException($"Entity type '{typeof(TEntity).Name}' is not part of the model.");
        }

        var bulkOptions = options ?? new BulkOptions();
        bulkOptions.Validate();

        var strategy = BulkStrategyResolver.Resolve(context);
        return strategy.InsertAsync(context, entityType, entities.Cast<object>(), bulkOptions, cancellationToken);
    }

    /// <inheritdoc/>
    public static Task<BulkResult> BulkUpsertAsync<TEntity>(this DbContext context, IEnumerable<TEntity> entities, Action<BulkOptionsBuilder<TEntity>>? configureOptions = null, CancellationToken cancellationToken = default)
        where TEntity : class
    {
        var options = new BulkOptions();
        if (configureOptions != null)
        {
            var builder = new BulkOptionsBuilder<TEntity>(options);
            configureOptions(builder);
        }
        return BulkUpsertAsync(context, entities, options, cancellationToken);
    }

    /// <inheritdoc/>
    public static Task<BulkResult> BulkUpsertAsync<TEntity>(this DbContext context, IEnumerable<TEntity> entities, BulkOptions options, CancellationToken cancellationToken = default)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(options);

        options.Validate();

        var entityType = context.Model.FindEntityType(typeof(TEntity));
        if (entityType == null)
        {
            throw new InvalidOperationException($"Entity type '{typeof(TEntity).Name}' is not part of the model.");
        }

        // If MatchOn is null or empty, default to primary key. The caller's options are never mutated.
        var matchOn = options.MatchOn;
        if (matchOn == null || matchOn.Count == 0)
        {
            var pk = entityType.FindPrimaryKey();
            if (pk == null)
            {
                throw new InvalidOperationException($"Entity type '{entityType.Name}' has no primary key; specify MatchOn.");
            }
            matchOn = pk.Properties.Select(p => p.Name).ToArray();
        }

        var strategy = BulkStrategyResolver.Resolve(context);
        var materialized = entities as ICollection<TEntity> ?? entities.ToList();
        ValidateNoDuplicateKeys(entityType, materialized, matchOn);
        return strategy.UpsertAsync(context, entityType, materialized.Cast<object>(), options, cancellationToken);
    }

    private static void ValidateNoDuplicateKeys<TEntity>(IEntityType entityType, IEnumerable<TEntity> entities, IReadOnlyList<string> matchOn)
        where TEntity : class
    {
        var tableName = entityType.GetTableName();
        if (tableName == null)
        {
            return;
        }

        var columns = ColumnCollector.CollectColumns(entityType, tableName, entityType.GetSchema());
        var matchColumns = matchOn
            .Select(name => columns.FirstOrDefault(c => c.Property.Name == name)
                ?? throw new InvalidOperationException($"Property '{name}' not found on entity type '{entityType.Name}'."))
            .ToList();

        var seen = new HashSet<object?[]>(ObjectArrayComparer.Instance);
        foreach (var entity in entities)
        {
            var key = new object?[matchColumns.Count];
            for (var i = 0; i < matchColumns.Count; i++)
            {
                key[i] = ValueExtractor.GetColumnValue(matchColumns[i], entity);
            }

            if (!seen.Add(key))
            {
                throw new DuplicateKeyException(string.Join(", ", matchOn));
            }
        }
    }

    private sealed class ObjectArrayComparer : IEqualityComparer<object?[]>
    {
        public static readonly ObjectArrayComparer Instance = new();

        public bool Equals(object?[]? x, object?[]? y)
        {
            if (ReferenceEquals(x, y))
            {
                return true;
            }

            if (x is null || y is null || x.Length != y.Length)
            {
                return false;
            }

            for (var i = 0; i < x.Length; i++)
            {
                if (!Equals(x[i], y[i]))
                {
                    return false;
                }
            }

            return true;
        }

        public int GetHashCode(object?[] obj)
        {
            ArgumentNullException.ThrowIfNull(obj);

            var hash = new HashCode();
            foreach (var item in obj)
            {
                hash.Add(item);
            }

            return hash.ToHashCode();
        }
    }

    /// <summary>Gets the bulk operation strategy for the context's provider.</summary>
    public static IBulkStrategy GetBulkStrategy(this DbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return BulkStrategyResolver.Resolve(context);
    }
}
