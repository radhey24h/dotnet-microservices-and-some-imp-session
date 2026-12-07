# Session — learn microservices & .NET with realistic shop problems

Small demos you can **run and debug**. Each one starts from a real checkout/shop problem, then shows the pattern that fixes it.

Everything stays inside this `Session` folder. It uses the same ideas as the main `src/` shopping services (Basket, Ordering, Catalog, Aggregator).

## How to run

Need .NET 10 SDK (or Docker — see below).

```powershell
cd Session\Microservices\03-Resilience
dotnet run                 # menu
dotnet run -- breaker      # one scenario
dotnet run -- --all        # all scenarios
```

Web demos:

| Demo | URL | Helper |
|---|---|---|
| CQRS | http://localhost:5301 | `requests.http` |
| Idempotency | http://localhost:5307 | `requests.http` |
| Middleware | http://localhost:5402 | `requests.http` |

If Windows blocks local builds, use Docker:

```powershell
.\docker-run.ps1 Microservices/03-Resilience breaker
.\docker-run.ps1 Microservices/01-Cqrs -Port 5301
```

Or open `Session` in a Dev Container (`.devcontainer`).

## Suggested order

### Microservices (shop / checkout)

| # | Folder | Real problem |
|---|---|---|
| 1 | `01-Cqrs` | Place order vs list orders need different models |
| 2 | `02-EventSourcing` | Wallet balance — keep history, not only the number |
| 3 | `03-Resilience` | Inventory is down — don’t take Basket down with it |
| 4 | `04-SagaOrchestration` | Checkout across 3 services — undo when shipping fails |
| 5 | `05-SagaChoreography` | Same checkout with events only |
| 6 | `06-OutboxInbox` | Don’t lose the checkout event |
| 7 | `07-Idempotency` | Double-click Pay must not charge twice |
| 8 | `08-DistributedTracing` | Checkout failed — which service? |

### .NET Core (day-to-day skills)

| # | Folder | Real problem |
|---|---|---|
| 1 | `01-DependencyInjection` | Singleton holding a DbContext |
| 2 | `02-MiddlewarePipeline` | Errors, rate limit, health checks |
| 3 | `03-BackgroundChannels` | Background email/outbox without blocking |
| 4 | `04-OptionsConfiguration` | Payment URL per environment |
| 5 | `05-AsyncAwait` | Blocking async freezes the API |
| 6 | `06-EfCore` | N+1 on order list, lost stock updates |

Open each folder’s **README** first (short: problem → what to run → what to watch).

## Solution

`Session.sln` — open in Visual Studio / Rider / VS Code and set any project as startup, then F5.
