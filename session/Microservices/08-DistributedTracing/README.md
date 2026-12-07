# Distributed tracing — “checkout failed” — which service?

## Real problem

User clicks Checkout. Gateway → Basket → Catalog → Ordering. Something fails. Logs say “error” in five places.  
You need **one id** that ties the whole journey: a **trace id**.

Each hop creates a **span** (HTTP call, SQL). Spans form a tree. Jaeger/Aspire/App Insights show that tree; this demo prints it in the console.

## What this demo shows

| Scenario | Meaning |
|---|---|
| `trace` | One checkout = one trace across services |
| `no-propagation` | Forgot `traceparent` header → 5 unrelated traces (common bug) |
| `failure` | SQL timeout in Ordering — tree shows where `ERR` started |
| `baggage` | `tenant` set at gateway readable in Catalog |
| `messaging` | Trace id travels with a message (parent vs link) |

## Run

```powershell
cd Session\Microservices\08-DistributedTracing
dotnet run
dotnet run -- failure
dotnet run -- --all
```

## Watch for

- Same `trace=........` in every log line of one checkout.  
- `failure`: error bubbles from `INSERT orders` up to `POST /checkout`.

## Debug

Break in `Propagation.Inject` — see the `traceparent` header. Watch `Activity.Current`.

## In your main repo

`Common.Logging` already passes `X-Correlation-ID` on HTTP and MassTransit — same idea, simpler. OpenTelemetry would add the full span tree.
