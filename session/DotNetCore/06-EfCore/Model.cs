using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Session.EfCore;

public class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public List<Order> Orders { get; set; } = [];
}

public class Order
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public DateTime Placed { get; set; }
    public List<OrderLine> Lines { get; set; } = [];
}

public class OrderLine
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public string Sku { get; set; } = "";
    public int Qty { get; set; }
    public double Price { get; set; }
}

/// <summary>Stock is configured as a CONCURRENCY TOKEN (see OnModelCreating).</summary>
public class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Stock { get; set; }
    public double Price { get; set; }
}

/// <summary>Identical, but WITHOUT a concurrency token: updates silently overwrite each other.</summary>
public class UnsafeProduct
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Stock { get; set; }
}

public class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderLine> OrderLines => Set<OrderLine>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<UnsafeProduct> UnsafeProducts => Set<UnsafeProduct>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // UPDATE Products SET Stock = @new WHERE Id = @id AND Stock = @valueWeOriginallyRead
        // 0 rows affected => someone else changed it => DbUpdateConcurrencyException.
        modelBuilder.Entity<Product>().Property(p => p.Stock).IsConcurrencyToken();
    }
}

/// <summary>Counts every SQL command EF sends. This is how you PROVE an N+1 instead of guessing.</summary>
public sealed class QueryLog : DbCommandInterceptor
{
    public int Count { get; private set; }

    public List<string> Statements { get; } = [];

    public void Reset()
    {
        Count = 0;
        Statements.Clear();
    }

    private void Record(DbCommand command)
    {
        Count++;
        Statements.Add(command.CommandText);
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Record(command);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Record(command);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Record(command);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Record(command);
        return ValueTask.FromResult(result);
    }
}

/// <summary>An in-memory SQLite database that lives as long as this object (one open connection) with seed data.</summary>
public sealed class TestDb : IAsyncDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public QueryLog Log { get; } = new();

    public static async Task<TestDb> CreateAsync(int products = 1)
    {
        var db = new TestDb();
        await db._connection.OpenAsync();

        await using var context = db.NewContext();
        await context.Database.EnsureCreatedAsync();

        var customers = new[] { new Customer { Name = "Alice" }, new Customer { Name = "Bob" } };
        context.Customers.AddRange(customers);
        for (var i = 1; i <= 10; i++)
        {
            context.Orders.Add(new Order
            {
                Customer = customers[i % 2],
                Placed = new DateTime(2026, 1, i, 0, 0, 0, DateTimeKind.Utc),
                Lines = [.. Enumerable.Range(1, 3).Select(l => new OrderLine { Sku = $"SKU-{l}", Qty = l, Price = 10.0 * l })],
            });
        }

        context.Products.Add(new Product { Name = "Keyboard", Stock = 10, Price = 50 });
        for (var i = 2; i <= products; i++)
        {
            context.Products.Add(new Product { Name = $"Product {i}", Stock = 10, Price = 10 * i });
        }

        context.UnsafeProducts.Add(new UnsafeProduct { Name = "Keyboard", Stock = 10 });
        await context.SaveChangesAsync();

        db.Log.Reset();
        return db;
    }

    public ShopContext NewContext() =>
        new(new DbContextOptionsBuilder<ShopContext>().UseSqlite(_connection).AddInterceptors(Log).Options);

    public ValueTask DisposeAsync() => _connection.DisposeAsync();
}
