# Background work — email / outbox / projections without blocking checkout

## Real problem

Checkout must answer fast. Sending email, updating read models, or publishing outbox messages should happen **in the background**.  
If you use an unbounded in-memory queue and producers are faster than consumers → memory grows and the pod dies.  
If you kill the process mid-job → work is lost unless it was durable.

## What this demo shows

| Scenario | Meaning |
|---|---|
| `backpressure` | Unbounded queue piles up; bounded queue slows the producer |
| `consumers` | More workers on one queue = faster for I/O work |
| `shutdown` | Deploy/SIGTERM: finish current job, don’t start new ones |
| `crash` | One bad job must not kill the whole API host |
| `periodic` | Prefer `PeriodicTimer` so ticks don’t overlap |

## Run

```powershell
cd Session\DotNetCore\03-BackgroundChannels
dotnet run
dotnet run -- shutdown
```

## Debug

Break on `WriteAsync` in the bounded channel — producer waits when full. Break in `JobWorker` during shutdown.
