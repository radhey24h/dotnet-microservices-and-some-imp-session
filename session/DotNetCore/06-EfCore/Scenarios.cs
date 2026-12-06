using Microsoft.EntityFrameworkCore;
using Session.Shared;

namespace Session.EfCore;

public static class Scenarios
{
    // =========================================================================================== 1
    public static async Task NPlusOne()
    {
        await using var db = await TestDb.CreateAsync();

        async Task Measure(string title, Func<ShopContext, Task<int>> query)
        {
            await using var context = db.NewContext();
            db.Log.Reset();
            var linesSeen = await query(context);
            Demo.Info($"  {title,-52} -> {db.Log.Count,2} SQL command(s), {linesSeen} order lines loaded");
        }

        Demo.Step("Show me the orders with their lines (10 orders x 3 lines):");

        await Measure("1) loop + explicit Load per order (the N+1)", async ctx =>
        {
            var orders = await ctx.Orders.ToListAsync();
            foreach (var order in orders)
            {
                await ctx.Entry(order).Collection(o => o.Lines).LoadAsync();         // <-- one query PER order
            }

            return orders.Sum(o => o.Lines.Count);
        });

        await Measure("2) Include(o => o.Lines)", async ctx =>
            (await ctx.Orders.Include(o => o.Lines).ToListAsync()).Sum(o => o.Lines.Count));

        await Measure("3) Include + AsSplitQuery", async ctx =>
            (await ctx.Orders.Include(o => o.Lines).AsSplitQuery().ToListAsync()).Sum(o => o.Lines.Count));

        await Measure("4) projection to exactly what the screen needs", async ctx =>
        {
            var rows = await ctx.Orders
                .Select(o => new { o.Id, o.Placed, Total = o.Lines.Sum(l => l.Qty * l.Price) })
                .ToListAsync();
            return rows.Count * 3;
        });

        Demo.Step("The SQL behind (1): one statement per order, found by the QueryLog interceptor");
        await using (var context = db.NewContext())
        {
            db.Log.Reset();
            var order = await context.Orders.FirstAsync();
            await context.Entry(order).Collection(o => o.Lines).LoadAsync();
            foreach (var sql in db.Log.Statements)
            {
                Demo.Info("    " + sql.Replace("\r", "").Replace("\n", " ").Trim());
            }
        }

        Demo.Lesson("N+1 = 1 query for the list + 1 per row for related data; invisible with 10 rows, a disaster with 10,000 (and each query is a network round trip). Count queries in tests, prefer Include/split query for entities and projections for read screens (CQRS read side, demo 01).");
    }

    // =========================================================================================== 2
    public static async Task Tracking()
    {
        await using var db = await TestDb.CreateAsync();

        Demo.Step("Change tracking: EF remembers every entity it loads so it can detect changes");
        await using (var context = db.NewContext())
        {
            var orders = await context.Orders.Include(o => o.Customer).Include(o => o.Lines).ToListAsync();
            Demo.Info($"  tracked entities after load: {context.ChangeTracker.Entries().Count()}   (10 orders + 30 lines + 2 customers)");
            Demo.Info($"  distinct Customer objects among the 10 orders: {orders.Select(o => o.Customer).Distinct(ReferenceEqualityComparer.Instance).Count()}   (identity resolution: one object per row in the database)");

            orders[0].Placed = orders[0].Placed.AddDays(1);
            Demo.Info($"  after changing a property: state = {context.Entry(orders[0]).State}");
            Demo.Good($"  SaveChanges wrote {await context.SaveChangesAsync()} row(s) (no Update() call was needed)");
        }

        Demo.Step("AsNoTracking: read-only queries, no tracking overhead");
        await using (var context = db.NewContext())
        {
            var orders = await context.Orders.AsNoTracking().Include(o => o.Customer).Include(o => o.Lines).ToListAsync();
            Demo.Info($"  tracked entities after load: {context.ChangeTracker.Entries().Count()}");
            Demo.Info($"  distinct Customer objects among the 10 orders: {orders.Select(o => o.Customer).Distinct(ReferenceEqualityComparer.Instance).Count()}   (duplicated objects, no identity resolution)");

            orders[0].Placed = orders[0].Placed.AddDays(1);
            Demo.Warn($"  SaveChanges wrote {await context.SaveChangesAsync()} row(s): the modification was silently ignored");
        }

        Demo.Lesson("Use tracking for load-modify-save; use AsNoTracking (or projections) for reads. Tracking costs memory and CPU proportional to the entities loaded, and a long-lived DbContext keeps growing: one DbContext per unit of work (scoped).");
    }

    // =========================================================================================== 3
    public static async Task Concurrency()
    {
        await using var db = await TestDb.CreateAsync();

        Demo.Step("Without a concurrency token: two customers buy at the same time, one sale is LOST");
        await using (var a = db.NewContext())
        await using (var b = db.NewContext())
        {
            var productA = await a.UnsafeProducts.FirstAsync();     // both read stock = 10
            var productB = await b.UnsafeProducts.FirstAsync();

            productA.Stock -= 3;
            await a.SaveChangesAsync();                             // writes 7
            productB.Stock -= 2;
            await b.SaveChangesAsync();                             // writes 8, overwriting A's change without noticing

            await using var check = db.NewContext();
            Demo.Bad($"  final stock = {(await check.UnsafeProducts.FirstAsync()).Stock}   (should be 10 - 3 - 2 = 5)");
        }

        Demo.Step("WITH a concurrency token on Stock: the second writer is told");
        await using (var a = db.NewContext())
        await using (var b = db.NewContext())
        {
            var productA = await a.Products.FirstAsync();
            var productB = await b.Products.FirstAsync();

            productA.Stock -= 3;
            await a.SaveChangesAsync();

            productB.Stock -= 2;
            try
            {
                await b.SaveChangesAsync();                         // UPDATE ... WHERE Id = 1 AND Stock = 10  -> 0 rows
            }
            catch (DbUpdateConcurrencyException ex)
            {
                Demo.Warn($"  DbUpdateConcurrencyException: {ex.Entries.Count} entity was modified by someone else -> reload and retry");
                var entry = ex.Entries.Single();
                await entry.ReloadAsync();                           // take the current database values (7)
                ((Product)entry.Entity).Stock -= 2;                  // re-apply our business operation
                await b.SaveChangesAsync();
            }

            await using var check = db.NewContext();
            Demo.Good($"  final stock = {(await check.Products.FirstAsync()).Stock}   (correct: 5)");
        }

        Demo.Step("Often best: don't read-modify-write at all; let the database do the arithmetic atomically");
        await using (var context = db.NewContext())
        {
            db.Log.Reset();
            var rows = await context.Products.Where(p => p.Id == 1 && p.Stock >= 2)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, p => p.Stock - 2));
            Demo.Info($"  {db.Log.Statements.Single().Replace("\n", " ").Trim()}");
            Demo.Good($"  rows affected: {rows}  (0 would mean 'not enough stock'), and no lost update is possible");
        }

        Demo.Lesson("Read-modify-write is a race. Pick one: optimistic concurrency (token + retry), an atomic SQL update (ExecuteUpdate / 'Stock = Stock - @n WHERE Stock >= @n'), or pessimistic locks (rarely worth it). In microservices, add an idempotency key for retries (demo 07).");
    }

    // =========================================================================================== 4
    public static async Task BulkOperations()
    {
        await using var db = await TestDb.CreateAsync(products: 20);

        await using (var context = db.NewContext())
        {
            db.Log.Reset();
            foreach (var product in await context.Products.ToListAsync())
            {
                product.Price *= 1.10;
            }

            await context.SaveChangesAsync();
            Demo.Info($"  load + modify + SaveChanges       : {db.Log.Count} SQL commands (1 SELECT + 1 UPDATE per product)");
        }

        await using (var context = db.NewContext())
        {
            db.Log.Reset();
            await context.Products.ExecuteUpdateAsync(s => s.SetProperty(p => p.Price, p => p.Price * 1.10));
            Demo.Good($"  ExecuteUpdateAsync                : {db.Log.Count} SQL command");
        }

        await using (var context = db.NewContext())
        {
            db.Log.Reset();
            var deleted = await context.Products.Where(p => p.Id > 10).ExecuteDeleteAsync();
            Demo.Good($"  ExecuteDeleteAsync                : {db.Log.Count} SQL command, {deleted} rows deleted without loading them");
        }

        Demo.Lesson("For set-based changes use ExecuteUpdate/ExecuteDelete (EF 7+). They bypass the change tracker, so tracked entities in the same context are NOT refreshed, and no SaveChanges interceptors/auditing run.");
    }

    // =========================================================================================== 5
    public static async Task Transactions()
    {
        async Task PlaceOrderAsync(ShopContext context, bool useTransaction, bool failAfterOrder)
        {
            await using var transaction = useTransaction ? await context.Database.BeginTransactionAsync() : null;

            context.Orders.Add(new Order { CustomerId = 1, Placed = DateTime.UtcNow, Lines = [new OrderLine { Sku = "SKU-1", Qty = 1, Price = 50 }] });
            await context.SaveChangesAsync();                         // each SaveChanges is its own transaction by default

            if (failAfterOrder)
            {
                throw new InvalidOperationException("payment provider unreachable");
            }

            (await context.Products.FirstAsync()).Stock -= 1;
            await context.SaveChangesAsync();

            if (transaction is not null)
            {
                await transaction.CommitAsync();
            }
        }

        foreach (var useTransaction in new[] { false, true })
        {
            await using var db = await TestDb.CreateAsync();
            Demo.Step(useTransaction ? "WITH an explicit transaction around both SaveChanges" : "WITHOUT a transaction: two SaveChanges calls");

            await using (var context = db.NewContext())
            {
                try { await PlaceOrderAsync(context, useTransaction, failAfterOrder: true); }
                catch (InvalidOperationException ex) { Demo.Warn($"  failed: {ex.Message}"); }
            }

            await using var check = db.NewContext();
            var orders = await check.Orders.CountAsync();
            if (orders == 10)
            {
                Demo.Good($"  orders in database: {orders} (still 10): everything rolled back");
            }
            else
            {
                Demo.Bad($"  orders in database: {orders} (was 10): an order exists although the flow failed");
            }
        }

        Demo.Lesson("One SaveChanges is atomic; several are not. Wrap multi-step changes of ONE database in a transaction. Across services there is no such thing: that is what sagas and the outbox are for (Microservices demos 04-06).");
    }
}
