# .NET 02 - The ASP.NET Core Request Pipeline

> Every request passes through a chain of **middleware**. Each can act *before* the next one, *after* it, or **short-circuit**.
> Cross-cutting concerns (errors, auth, CORS, rate limiting, logging, compression) live here. **The order is the behaviour.**

```
 request  --> [ExceptionHandler] --> [Timing] --> [RateLimiter] --> [Timeouts] --> [Gatekeeper] --> [Inline B] --> endpoint
 response <-- [ExceptionHandler] <-- [Timing] <-- [RateLimiter] <-- [Timeouts] <-- [Gatekeeper] <-- [Inline B] <--+
```

## How to run

```powershell
cd Session\DotNetCore\02-MiddlewarePipeline
dotnet run                  # http://localhost:5402
```

Open `requests.http` and run the numbered requests. Watch the console: it logs both "going in" and "coming back out".

## What each request teaches

| # | Request | Lesson |
|---|---|---|
| 1 | `GET /trace` | Middleware run top-to-bottom in registration order; the log shows them unwinding in reverse. `Server-Timing` header added by `OnStarting` |
| 2 | `GET /trace` + `X-Block: 1` | **Short circuit**: `GatekeeperMiddleware` never calls `next`, so the endpoint and everything after it is skipped |
| 3 | `GET /boom` | Unexpected exception becomes a clean `500` ProblemDetails with a `traceId`. The secret in the message is in the **log only**, never in the response |
| 4 | `GET /boom/domain` | `IExceptionHandler`s run in registration order; the first returning `true` wins. Business errors become 400 |
| 5 | `GET /limited` x4 | Built-in rate limiter (fixed window): 4th call gets `429` + `Retry-After` |
| 6/7 | `GET /slow` | Request timeout policy cancels `HttpContext.RequestAborted`-style token; the middleware answers `504`. Handlers must *use* the `CancellationToken` for this to work |
| 8/9 | `POST /orders` | **Endpoint filter**: per-endpoint validation with access to the bound arguments (lighter than a global middleware) |
| 10-13 | `/health/*` | `live` (process alive, restart on failure) vs `ready` (dependencies OK, stop routing traffic on failure) |

## Where to put breakpoints

| File | Place | What you learn |
|---|---|---|
| `Components.cs` | `TimingMiddleware.InvokeAsync`, line `await next(context)` | Everything *after* this line is the way back; step over it and see the whole rest of the pipeline run |
| `Components.cs` | `GatekeeperMiddleware`, the `return;` | Short circuit: nothing downstream executes |
| `Components.cs` | `DomainExceptionHandler.TryHandleAsync` | Return `false` and the next handler is tried |
| `Program.cs` | the filter lambda of `/orders` | Runs after routing + model binding, before the handler |
| Debugger | Call Stack window inside the endpoint | You literally see each middleware as a stack frame |

## The recommended order (from Microsoft's docs, simplified)

1. `UseExceptionHandler` (first, so it can catch everything below), `UseHsts`, `UseHttpsRedirection`
2. `UseStaticFiles` (cheap, short-circuits before any expensive work)
3. `UseRouting`
4. `UseCors` (before auth: preflight requests carry no credentials)
5. `UseRateLimiter`, `UseRequestTimeouts`
6. `UseAuthentication` then `UseAuthorization` (who are you, then what may you do)
7. your custom middleware, then endpoints

(With minimal APIs / `WebApplication`, routing is added implicitly; call `UseRouting` explicitly only if something must run between routing and the endpoint, e.g. auth.)

## Middleware vs filters vs endpoint filters

| | Middleware | MVC filters | Endpoint filters |
|---|---|---|---|
| Scope | every request | MVC actions only | one minimal-API endpoint/group |
| Knows about model binding/arguments | no | yes | yes |
| Knows route/endpoint metadata | after `UseRouting` | yes | yes |
| Use for | errors, logging, CORS, auth, headers | action logging/validation in controllers | validation, idempotency (demo 07), per-endpoint concerns |

## Pitfalls

1. **Order mistakes**: exception handler not first (errors in earlier middleware escape), auth after the endpoint, CORS after auth.
2. **Writing to the response after it started**: setting headers/status after `next` fails; use `Response.OnStarting`.
3. **Class middleware is a singleton**: don't inject scoped services into the *constructor*; take them as `InvokeAsync` parameters.
4. **Reading the request body** in middleware consumes the stream: call `Request.EnableBuffering()` and rewind it.
5. **Exceptions skip your "after" code** (look: no "coming back out" line after `/boom`). Use `try/finally` for must-run cleanup.
6. **Health endpoints**: keep `live` free of dependency checks, or a database blip makes the orchestrator restart healthy pods.
7. **Don't leak exceptions**: return ProblemDetails with a trace id, log the details.

## Exercises

1. Move `UseMiddleware<TimingMiddleware>` *above* `UseExceptionHandler`. Does `/boom` still get timed? Does the handler still work?
2. Move `UseRateLimiter` below `GatekeeperMiddleware`. Is a blocked request (`X-Block`) still counted against the limit? Why?
3. Wrap `await next(context)` in `try/finally` so the timing line is also logged for `/boom`.
4. Add a `CorrelationIdMiddleware` that reads/creates `X-Correlation-ID`, stores it in `Items` and in a logging scope (compare with `src/BuildingBlocks/Common.Logging`).
5. Add a second rate-limit policy partitioned by client IP (`AddPolicy` with `RateLimitPartition.GetFixedWindowLimiter`).

## Connection to this repository

`src/BuildingBlocks/Common.Logging` contains production versions of the same pieces: `CorrelationIdMiddleware`, `GlobalExceptionHandler`
(ProblemDetails with correlation id) and service defaults that wire them in the right order.
