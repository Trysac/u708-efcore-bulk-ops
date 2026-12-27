using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Trysac.EfcoreBulkOps.Internal;

internal sealed class ColumnInfo
{
    public required string ColumnName { get; init; }
    public required IProperty Property { get; init; }
    public required Func<object, object?> Getter { get; init; }
    public required ValueConverter? Converter { get; init; }
}

internal static class ColumnCollector
{
    public static List<ColumnInfo> CollectColumns(IEntityType entityType, string tableName, string? schema)
    {
        var storeObject = StoreObjectIdentifier.Table(tableName, schema);
        var columns = new List<ColumnInfo>();
        var seenColumnNames = new HashSet<string>(StringComparer.Ordinal);
        CollectFromEntityType(entityType, storeObject, root => root, columns, seenColumnNames);
        return columns;
    }

    private static void CollectFromEntityType(
        IEntityType entityType,
        StoreObjectIdentifier storeObject,
        Func<object, object?> instanceProvider,
        List<ColumnInfo> columns,
        HashSet<string> seenColumnNames)
    {
        foreach (var property in entityType.GetProperties())
        {
            var columnName = property.GetColumnName(storeObject);
            if (columnName == null)
            {
                continue;
            }

            // Table sharing: an owned type's key shadow property maps to the owner's key column, so the same
            // column can be reached twice; keep the first (owner) property only.
            if (!seenColumnNames.Add(columnName))
            {
                continue;
            }

            Func<object, object?> valueGetter;
            if (property.IsShadowProperty())
            {
                // Shadow properties have no CLR member to read from; the column is still part of the table mapping.
                valueGetter = _ => null;
            }
            else
            {
                var getter = property.GetGetter();
                valueGetter = root =>
                {
                    var instance = instanceProvider(root);
                    if (instance == null)
                    {
                        return null;
                    }

                    return getter.GetClrValue(instance);
                };
            }
            var converter = property.GetValueConverter();
            columns.Add(new ColumnInfo
            {
                ColumnName = columnName,
                Property = property,
                Getter = valueGetter,
                Converter = converter
            });
        }

        foreach (var navigation in entityType.GetNavigations())
        {
            if (navigation.TargetEntityType.IsOwned() && !navigation.IsCollection)
            {
                Func<object, object?> ownedInstanceProvider;
                if (navigation.IsShadowProperty())
                {
                    ownedInstanceProvider = _ => null;
                }
                else
                {
                    var navGetter = navigation.GetGetter();
                    ownedInstanceProvider = root =>
                    {
                        var parentInstance = instanceProvider(root);
                        if (parentInstance == null)
                        {
                            return null;
                        }

                        return navGetter.GetClrValue(parentInstance);
                    };
                }
                CollectFromEntityType(navigation.TargetEntityType, storeObject, ownedInstanceProvider, columns, seenColumnNames);
            }
        }
    }
}

internal static class ValueExtractor
{
    public static object? GetColumnValue(ColumnInfo column, object entity)
    {
        var value = column.Getter(entity);
        if (column.Converter != null && value != null)
        {
            value = column.Converter.ConvertToProvider(value);
        }
        return value;
    }
}
