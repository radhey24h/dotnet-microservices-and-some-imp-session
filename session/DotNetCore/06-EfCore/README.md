# .NET 06 - EF Core: the Pitfalls that Hurt in Production

> EF Core makes data access easy to write and easy to get wrong. This session makes the invisible visible: **count the SQL**,
> watch the **change tracker**, and break things with **concurrent writers**.

Runs on in-memory SQLite (one open connection per scenario) so you need no database. The behaviours shown are provider-independent,
except for details like SQL syntax and `rowversion` support.

## How to run

```powershell
cd Session\DotNetCore\06-EfCore
dotnet run                  # menu
dotnet run -- n+1           # one scenario
dotnet run -- --all
```

## Scenarios

| Key | What to observe |
|---|---|
| `n+1` | Same data four ways: **11** SQL commands (N+1) vs **1** (`Include`) vs **2** (`AsSplitQuery`) vs **1** (projection). The `QueryLog` interceptor prints the SQL |
| `tracking` | 42 tracked entities after a query; modifying a property marks it `Modified` and `SaveChanges` writes it. With `AsNoTracking`: 0 tracked, `SaveChanges` writes **0 rows** (silent!) and related objects are duplicated |
| `concurrency` | Without a token: final stock 8 instead of 5 (a sale vanished). With `IsConcurrencyToken`: `DbUpdateConcurrencyException`, reload, retry => 5. Third way: an atomic `ExecuteUpdate` |
| `bulk` | 21 commands (load + save loop) vs 1 `ExecuteUpdate` vs 1 `ExecuteDelete` |
| `transactions` | Without a transaction a failure between two `SaveChanges` leaves an order behind; with one it rolls back |

## Where to put breakpoints

| File | Place | What you learn |
|---|---|---|
| `Model.cs` | `QueryLog.Record` | Every SQL command with its call stack: *who* issued this query? |
| `Scenarios.cs` | `LoadAsync()` inside the `foreach` of the N+1 loop | The query per iteration; step with the "Locals" showing `ctx.ChangeTracker` |
| `Scenarios.cs` | `context.Entry(orders[0]).State` | `Unchanged` -> `Modified` just by assigning a property (DetectChanges) |
| `Scenarios.cs` | `catch (DbUpdateConcurrencyException ...)` | `ex.Entries`, `entry.OriginalValues` vs `entry.GetDatabaseValues()` |
| `Model.cs` | `OnModelCreating` | Where the concurrency token is declared |

## Rules of thumb

1. **Look at the SQL** (`LogTo`, interceptors, `ToQueryString()`, MiniProfiler) and **assert query counts in tests** for hot paths.
2. **N+1 sources**: loops that touch navigation properties, lazy loading proxies (avoid them), repository calls inside loops.
3. **Read screens: project** (`Select` to a DTO). Loading full entities for display wastes bandwidth and tracking effort.
4. **`AsNoTracking` for reads**, tracking for load-modify-save. A `DbContext` is a short-lived unit of work: **scoped**, never a singleton, never shared between threads.
5. **Cartesian explosion**: `Include` of several collections multiplies rows; use `AsSplitQuery` (or separate queries) then.
6. **Concurrency**: any "read, change, write" on shared data needs a token (or `rowversion` on SQL Server / `xmin` on PostgreSQL) or an atomic update.
7. **Bulk work**: `ExecuteUpdate/Delete`, batching, or raw SQL; don't materialise 100k entities.
8. **Transactions**: wrap multi-`SaveChanges` logic; combine with the **outbox** (Microservices demo 06) so events and state change commit together.
9. **Pagination**: always `OrderBy` before `Skip/Take`; prefer keyset pagination for large tables.
10. **Migrations in microservices**: run them as a separate deploy step/job, not at startup of every replica.
11. **Compiled models / `DbContext` pooling** (`AddDbContextPool`) reduce start-up and allocation costs in high-throughput services (keep pooled contexts stateless).

## Exercises

1. Make `ctx.Orders.Include(o => o.Lines)` also include `Customer`. How many commands for tracked vs split? How many rows does the single query return?
2. Add `.AsNoTrackingWithIdentityResolution()` in `tracking`. How many distinct customers now?
3. Add a unique index on `Product.Name` and try inserting a duplicate: which exception do you get, and how would you map it to HTTP 409?
4. In `concurrency`, retry up to 3 times in a loop instead of once. Extract it into a helper `SaveWithRetryAsync`.
5. Write an xUnit test that fails when `ListOrders` issues more than 2 queries (use `QueryLog`).

## Connection to this repository

`src/Services/Ordering` uses EF Core with MediatR handlers (a CQRS-style structure), and Catalog/Basket use other stores.
Open the Ordering repositories and check each query for the traps above: do read endpoints use `AsNoTracking`? Does any loop call the repository per item?
