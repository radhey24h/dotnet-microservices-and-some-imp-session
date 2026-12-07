# EF Core — slow order list and lost stock updates

## Real problem

1. **Order list page** loads 100 orders and for each order loads lines → **101 SQL queries** (N+1). Fine in Dev, dies in Prod.  
2. Two customers buy the last items at once → both read stock 10 → both write → **one sale vanishes**.  
3. Place order + reduce stock as two `SaveChanges` without a transaction → failure leaves a half-done order.

## What this demo shows

| Scenario | Meaning |
|---|---|
| `n+1` | Same data: 11 queries vs 1 (`Include`) vs projection |
| `tracking` | EF tracks entities so `SaveChanges` works; `AsNoTracking` for reads |
| `concurrency` | Without token stock becomes 8 instead of 5; with token + retry → 5 |
| `bulk` | Raise all prices: 21 SQL vs 1 `ExecuteUpdate` |
| `transactions` | Two `SaveChanges` without a transaction leave a ghost order |

## Run

```powershell
cd Session\DotNetCore\06-EfCore
dotnet run
dotnet run -- n+1
```

## Debug

Break in `QueryLog.Record` — see every SQL. Break on `DbUpdateConcurrencyException` in `concurrency`.
