# Quick map: problem → pattern

| When you see… | Use… | Demo |
|---|---|---|
| UI list is slow / different from write rules | CQRS (separate read model) | `01-Cqrs` |
| Need full history / audit of money or points | Event sourcing | `02-EventSourcing` |
| Downstream HTTP is slow, 503, or hangs | Retry, timeout, circuit breaker | `03-Resilience` |
| Multi-service checkout needs undo | Saga orchestration | `04-SagaOrchestration` |
| Short event-driven flow, no central boss | Saga choreography | `05-SagaChoreography` |
| Save to DB **and** publish to broker | Outbox + Inbox | `06-OutboxInbox` |
| Client retries / double-click on Pay | Idempotency key | `07-Idempotency` |
| “Something failed” across 5 services | Trace / correlation id | `08-DistributedTracing` |
| Wrong data from shared DbContext | DI lifetimes | DotNet `01` |
| Same cross-cutting logic in every action | Middleware | DotNet `02` |
| Work must not block the HTTP request | Channel + BackgroundService | DotNet `03` |
| Same image, different env settings | Options + ValidateOnStart | DotNet `04` |
| API hangs under load with low CPU | async all the way (no `.Result`) | DotNet `05` |
| Order page hammers SQL / stock wrong | EF Include, concurrency token | DotNet `06` |

## How this ties to `src/`

- Basket checkout **publishes then deletes** the basket → dual-write risk → Outbox/Inbox + Idempotency.
- Aggregator fans out HTTP → Resilience.
- Ordering consumer creates orders from events → Choreography / Inbox.
- Correlation id in `Common.Logging` → Tracing (simpler form).
