using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace Trysac.EfcoreBulkOps.Strategies;

internal static class BulkStrategyResolver
{
    public static IBulkStrategy Resolve(DbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var providerName = context.Database.ProviderName;
        var sqlGenerationHelper = context.GetService<ISqlGenerationHelper>();

        return ResolveWithProviderName(providerName, sqlGenerationHelper);
    }

    internal static IBulkStrategy ResolveWithProviderName(string? providerName, ISqlGenerationHelper sqlGenerationHelper)
    {
        ArgumentNullException.ThrowIfNull(sqlGenerationHelper);

        return providerName switch
        {
            "Microsoft.EntityFrameworkCore.SqlServer" => new SqlServerBulkStrategy(sqlGenerationHelper),
            "Npgsql.EntityFrameworkCore.PostgreSQL" => new NpgsqlBulkStrategy(sqlGenerationHelper),
            "Microsoft.EntityFrameworkCore.Sqlite" => new SqliteBulkStrategy(sqlGenerationHelper),
            _ => throw new NotSupportedException($"no bulk strategy for provider '{providerName}'")
        };
    }
}
