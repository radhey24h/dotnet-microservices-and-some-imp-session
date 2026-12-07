# Configuration — Payment URL per environment without code changes

## Real problem

Same Docker image runs in Dev / Staging / Prod. Payment URL, timeouts, feature flags come from config — not hard-coded.  
Wrong URL in Prod should **fail at startup**, not on the first customer at 3 a.m.

## What this demo shows

| Scenario | Meaning |
|---|---|
| `layering` | Later config wins (json → env → command line). Env uses `Payment__Url` |
| `reload` | `IOptions` stays old; `IOptionsMonitor` / new request see reload |
| `validation` | Bad URL: error on first use vs host refuses to start |
| `named` | Different base URLs for Catalog vs Basket |

## Run

```powershell
cd Session\DotNetCore\04-OptionsConfiguration
dotnet run
dotnet run -- validation
```

## Debug

Break on `GetDebugView()` (who won for each key) and on `ValidateOnStart` host failure.
