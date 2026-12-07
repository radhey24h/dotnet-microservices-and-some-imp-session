# Dependency Injection — why lifetimes matter

## Real problem

Your API creates a `DbContext` **per request** (scoped). A background job or cache is a **singleton** (one for the whole app).  
If the singleton keeps the DbContext in a field, every request shares a disposed/stale context → random bugs, memory leaks, wrong data.

That bug is called a **captive dependency**. It shows up a lot with caches and `BackgroundService`.

## What this demo shows

| Scenario | Meaning |
|---|---|
| `lifetimes` | Transient = new each time, Scoped = once per request, Singleton = once for the app |
| `captive` | Singleton holding DbContext — silent bug, then validation catches it, then the fix |
| `disposal` | Who disposes what (and the leak of resolving from the root) |
| `keyed` | Stripe vs PayPal as named services |
| `decorator` | Wrap a service with logging without changing callers |

## Run

```powershell
cd Session\DotNetCore\01-DependencyInjection
dotnet run
dotnet run -- captive
```

## Debug

Break after resolving `CaptiveCache` — same DbContext id across “requests”. Then break in `CorrectCache.Lookup` — new scope each time.
