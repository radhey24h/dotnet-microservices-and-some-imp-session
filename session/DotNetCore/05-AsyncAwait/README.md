# async/await — don’t block the payment call

## Real problem

Checkout awaits Payment, Catalog, Inventory. If you use `.Result` / `.Wait()` or fire-and-forget email:

- threads get stuck → API becomes unresponsive (starvation)  
- email failures disappear  
- cancelled client still burns DB/CPU  

In microservices almost everything is I/O — async done right keeps the site alive under load.

## What this demo shows

| Scenario | Meaning |
|---|---|
| `deadlock` | `.Result` on a UI-like context never finishes; `await` does |
| `whenall` | Call 5 services together (~200ms) vs one-by-one (~1000ms) |
| `fire-and-forget` | Un-awaited email fails silently |
| `cancellation` | Pass the token or work keeps running after the user left |
| `starvation` | Many blocking calls delay everyone else ~2s; async stays at 0ms |

## Run

```powershell
cd Session\DotNetCore\05-AsyncAwait
dotnet run
dotnet run -- starvation
```

## Debug

Break during `deadlock` A in Threads/Tasks windows. Break in `Charge`-style delay during `starvation`.
