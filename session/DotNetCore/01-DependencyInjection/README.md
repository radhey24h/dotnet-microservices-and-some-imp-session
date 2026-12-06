# .NET 01 - Dependency Injection

> DI is how every ASP.NET Core service is wired together. Most "weird" production bugs (stale data, memory leaks, "cannot access a
> disposed object", threading errors) come from **lifetimes** and **scopes**.

## Lifetimes

| Lifetime | Instance per... | Typical use | Danger |
|---|---|---|---|
| **Transient** | every resolve | stateless, light services | `IDisposable` transients resolved from the root are retained until shutdown |
| **Scoped** | scope (= one HTTP request in ASP.NET Core) | `DbContext`, unit of work, per-request user context | must not be captured by a singleton |
| **Singleton** | application | caches, `HttpClient` factories, configuration, thread-safe state | must be thread-safe; must not depend on scoped services |

Golden rule: **depend only on services with the same or a longer lifetime.**

## Scenarios

| Key | What you see |
|---|---|
| `lifetimes` | Instance ids across two requests: transient changes on every resolve, scoped stays within a scope, singleton never changes |
| `captive` | A singleton holding a "DbContext": silent bug with validation off; exception with validation on; fix with `IServiceScopeFactory` |
| `disposal` | The container disposes what it created, in reverse order; not what you registered as an instance; transients from the root are retained |
| `keyed` | `AddKeyedSingleton`, `[FromKeyedServices]`, last-registration-wins, `IEnumerable<T>` |
| `decorator` | Decorator via factory lambda; open generic `IRepository<>` registration |

## How to run

```powershell
cd Session\DotNetCore\01-DependencyInjection
dotnet run                 # menu
dotnet run -- captive      # one scenario
dotnet run -- --all
```

## Where to put breakpoints

| File | Place | What you learn |
|---|---|---|
| `Scenarios.cs` | `CaptiveDependency` after `GetRequiredService<CaptiveCache>()` | `cache.Db` is the same object while `db` changes per scope |
| `Services.cs` | `Tracked.Dispose` | The order and moment of disposal (look at the call stack: which scope/provider calls it) |
| `Services.cs` | `CorrectCache.Lookup` | A new scope per call = new scoped instance |
| `Scenarios.cs` | `BuildServiceProvider(new ServiceProviderOptions{...})` | Try `ValidateOnBuild = true` and see errors at start-up instead of first resolve |

## ASP.NET Core specifics

- `WebApplication.CreateBuilder` enables `ValidateScopes` and `ValidateOnBuild` **only in the Development environment**. Production does not validate, so test with validation on.
- **Background work** (`BackgroundService`, `IHostedService`) is a singleton: inject `IServiceScopeFactory` and create a scope per unit of work (this demo's `CorrectCache`).
- **Minimal APIs / controllers** get scoped services injected per request; middleware's `InvokeAsync(HttpContext, IScopedService)` parameters are resolved per request but its *constructor* is singleton.
- Never use `IServiceProvider` as a service locator in business code (hidden dependencies, untestable). It is fine in factories and composition roots.
- `HttpClient`: register through `AddHttpClient` (typed/named clients). It manages handler lifetimes and DNS refresh; a `new HttpClient()` per call exhausts sockets, a single static one never sees DNS changes.
- Constructor over-injection (> 4-5 dependencies) is a design smell: the class does too much.

## Exercises

1. Register `ScopedService` as a dependency of `SingletonService` and run with `ValidateScopes` both ways.
2. Add `ValidateOnBuild = true` to scenario A. Which line now throws, and when?
3. Resolve a transient disposable from the root provider in a loop of 1000 iterations and inspect memory with `dotnet-counters`/the debugger's memory tools.
4. Implement a second decorator (`CachingOrderService`) and chain it: caching -> logging -> real. In which order do you register them?
5. Use `IEnumerable<IPaymentGateway>` to implement a strategy: pick the gateway by currency.

## Connection to this repository

The microservices in `src/` register their repositories, `HttpClient`s and MassTransit consumers through DI. Look at the `Program.cs` of a service and
check each registration's lifetime against what the class does (e.g. a repository that wraps a `DbContext` must be scoped).
