# Request pipeline — what runs before your controller

## Real problem

Every shopping API needs the same things on every request: log timing, stop too many calls, hide internal errors, health for Kubernetes.  
You don’t put that in every controller — you put it in the **pipeline** (middleware). **Order matters.**

## What this demo shows (use `requests.http`)

| Request | Meaning |
|---|---|
| `GET /trace` | Middleware runs top → bottom, then back out |
| `GET /trace` + `X-Block: 1` | Middleware can stop the request (endpoint never runs) |
| `GET /boom` | Unexpected error → clean `500` (secret stays in the log) |
| `GET /boom/domain` | Business error → `400` |
| `GET /limited` ×4 | Rate limit → 4th is `429` |
| `GET /slow?ms=3000` | Timeout → `504` |
| `POST /orders` invalid | Endpoint filter validates body |
| `/health/live` vs `/ready` | Process up vs DB ready (K8s needs both) |

## Run

```powershell
cd Session\DotNetCore\02-MiddlewarePipeline
dotnet run
# http://localhost:5402
```

## Debug

Break on `await next(context)` in `TimingMiddleware` — step over it to watch the rest of the pipeline run.
