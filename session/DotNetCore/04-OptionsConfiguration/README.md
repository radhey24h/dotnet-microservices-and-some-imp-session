# .NET 04 - Configuration and the Options Pattern

> Same binary, different environments: configuration is how a microservice learns *where* its database is, *which* feature is on,
> and *how long* to wait for a dependency. The Options pattern turns raw key/values into **typed, validated, reloadable** objects.

## Configuration: layered key/value providers

Providers are added in order; **the last one wins, key by key**. Default `WebApplication.CreateBuilder` order (lowest -> highest):

1. `appsettings.json`
2. `appsettings.{Environment}.json`
3. User secrets (Development only)
4. Environment variables (`Payment__Url` -> `Payment:Url`; double underscore = section separator)
5. Command line (`--Payment:Url=...`)

Cloud setups usually add Key Vault / AWS Secrets Manager / Azure App Configuration on top.

## Options: three ways to read

| Interface | Lifetime | Value | Reload | Use in |
|---|---|---|---|---|
| `IOptions<T>` | singleton | fixed at first use | never | settings that never change at runtime |
| `IOptionsSnapshot<T>` | **scoped** | computed once per scope (request) | per request | web request code that should see changes, consistently |
| `IOptionsMonitor<T>` | singleton | current value | live + `OnChange` | singletons, `BackgroundService`s, middleware |

## How to run

```powershell
cd Session\DotNetCore\04-OptionsConfiguration
dotnet run                  # menu
dotnet run -- reload        # one scenario
dotnet run -- --all
```

## Scenarios

| Key | What to observe |
|---|---|
| `layering` | `GetDebugView()` shows, for every key, the provider that won. Env var and command line beat the "json" layers |
| `reload` | After a config change: `IOptions` stale; `IOptionsMonitor` and new-request `IOptionsSnapshot` current; an in-flight request keeps its old snapshot |
| `validation` | Same bad config, with and without `ValidateOnStart()`: error at first use vs host refuses to start |
| `named` | `Get("catalog")` / `Get("basket")`; `PostConfigure` normalises values after all `Configure` calls |

## Where to put breakpoints

| File | Place | What you learn |
|---|---|---|
| `Scenarios.cs` | `config.GetDebugView()` | The final merged configuration with provenance |
| `Options.cs` | `ReloadableProvider.Update`, `OnReload()` | Reload is a change token firing; everything downstream reacts to it |
| `Scenarios.cs` | `monitor.OnChange(...)` callback | Fires once **per key** change here (partial state visible!) |
| `Options.cs` | `PaymentOptionsValidator.Validate` | Custom validation, called at start (`ValidateOnStart`) or at first use |
| `Scenarios.cs` | `host.StartAsync()` in `ValidationAtStartup` | Where `OptionsValidationException` is thrown |

## Rules of thumb

1. **Never read `IConfiguration["Some:Key"]` all over your code.** Bind a section to an options class, inject `IOptions*<T>`.
2. **Validate on start** (`ValidateDataAnnotations().ValidateOnStart()`) so bad config fails the deployment, not the 3 a.m. request.
3. **Secrets don't belong in `appsettings.json` or git.** Use user-secrets locally, env vars / secret stores in production, and rotate.
4. Env vars and Kubernetes `ConfigMap`/`Secret` map nicely: `ConnectionStrings__Default`, `Payment__Url`.
5. **Reload is not atomic across keys**: `OnChange` can observe half-updated config (see the demo). Change several related values in one source update, or use a single JSON value.
6. `IOptionsSnapshot` is lazy: the value is fixed on the first access in the scope, not at scope creation.
7. Feature flags that change often deserve a real feature-management library (`Microsoft.FeatureManagement`) rather than raw options.
8. Options classes should be plain POCOs with sensible defaults; keep them close to the feature that uses them.

## Exercises

1. Add `--Payment:ApiKey=cli-key` to the command line in `Layering`. Which provider wins now? What does `GetDebugView` show?
2. In `reload`, register `UsesSnapshot` as a *singleton*. Which exception do you get from `ValidateScopes`, and why?
3. Make `PaymentOptions.TimeoutSeconds` a `TimeSpan` and bind `"00:00:30"`.
4. Add `ValidateOnStart` for `FeatureOptions` with a rule `MaxItems <= 100`, then reload `MaxItems=500`. What does `IOptionsMonitor.CurrentValue` do after an invalid reload: throw, or keep the old value? Find out with a breakpoint and decide whether that is acceptable for your service.
5. Add a real `appsettings.json` with `reloadOnChange: true`, edit it while the app runs and watch `OnChange`.

## Connection to this repository

Every service in `src/` reads ports, connection strings and broker settings from configuration (`appsettings.json` + environment variables in Docker/EKS).
That is the layering shown in `layering`: the same image is configured per environment by env vars from Terraform/Kubernetes manifests.
