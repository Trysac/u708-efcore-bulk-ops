using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Trysac.EfcoreBulkOps.Tests;

public class Product
{
    public int Id { get; set; }
    public string Sku { get; set; } = "";
    public string Name { get; set; } = "";
    public ProductStatus Status { get; set; }
    public Address BillingAddress { get; set; } = null!;
    public string? ShadowProp { get; set; } // will be shadow property in model
}

public enum ProductStatus
{
    Active,
    Inactive
}

public class CompositeEntity
{
    public int KeyA { get; set; }
    public string KeyB { get; set; } = "";
    public string Value { get; set; } = "";
}

public class Address
{
    public string City { get; set; } = "";
    public string Street { get; set; } = "";
}

public abstract class TestContextBase : DbContext
{
    public DbSet<Product> Products => Set<Product>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Product>(entity =>
        {
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Sku).IsRequired();
            entity.HasIndex(p => p.Sku).IsUnique();
            entity.Property(p => p.Status).HasConversion<string>();
            entity.OwnsOne(p => p.BillingAddress, address =>
            {
                address.Property(a => a.City).HasColumnName("BillingAddress_City");
                address.Property(a => a.Street).HasColumnName("BillingAddress_Street");
            });
            // Shadow property
            entity.Property<string>("ShadowProp");
            // Columns with special names
            entity.Property<string>("order");
            entity.Property<string>("quote\"col");
        });

        modelBuilder.Entity<CompositeEntity>(entity =>
        {
            entity.HasKey(e => new { e.KeyA, e.KeyB });
            entity.ToTable("CompositeEntities");
        });
    }
}

public class SqliteTestContext : TestContextBase
{
    private readonly SqliteConnection _connection;

    public SqliteTestContext(SqliteConnection connection)
    {
        _connection = connection;
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.UseSqlite(_connection);
    }
}

public class SqlServerTestContext : TestContextBase
{
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.UseSqlServer("Server=localhost;Database=dummy;Trusted_Connection=True;");
    }
}

public class NpgsqlTestContext : TestContextBase
{
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.UseNpgsql("Host=localhost;Database=dummy;Username=test;Password=test");
    }
}

public static class TestHelpers
{
    public static SqliteTestContext CreateSqliteContext(out SqliteConnection connection)
    {
        connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var context = new SqliteTestContext(connection);
        context.Database.EnsureCreated();
        return context;
    }

    public static Product CreateProduct(int id, string sku, string name, ProductStatus status, string city, string street, string? shadowProp = null, string? order = null, string? quoteCol = null)
    {
        var product = new Product
        {
            Id = id,
            Sku = sku,
            Name = name,
            Status = status,
            BillingAddress = new Address { City = city, Street = street },
            ShadowProp = shadowProp
        };
        // Set shadow properties via EF entry if context available; in bulk we use getter from entity, but shadow properties are not on CLR type.
        // We'll handle by using the backing dictionary? For now, we ignore actual shadow property value in tests, as not required.
        // For "order" and "quote" properties, they are not in CLR type, so we cannot set them. We'll add them as shadow properties in model.
        return product;
    }
}
