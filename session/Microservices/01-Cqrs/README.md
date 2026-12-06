# 01 - CQRS (Command Query Responsibility Segregation)

> **One sentence:** use a different model for *changing* state (commands) than for *reading* it (queries).

## The concept

| | Command | Query |
| --- | --- | --- |
| Meaning | "Do this" - an intent that may be rejected | "Tell me this" - a question |
| Changes state | yes | **never** |
| Returns | an id / version, not data | data |
| Model | **write model**: normalised aggregate that protects invariants | **read model**: denormalised, shaped exactly like the screen |
| Typical store | relational DB | whatever is fastest to read (cache, Elasticsearch, a flat table) |

```mermaid
flowchart LR
  C[Client] -- POST /orders --> CH[PlaceOrderHandler]
  CH --> AGG[Order aggregate<br/>invariants] --> WS[(Write store)]
  CH -- OrderPlaced --> BUS{{Event bus}}
  BUS --> PRJ[ProjectionWorker<br/>~1.5 s lag] --> RS[(Read store<br/>OrderSummary)]
  C -- GET /orders --> QH[ListOrdersHandler] --> RS
```

Key consequence: the read model is **eventually consistent**. Right after a command the query may still answer "not found".
That is not a bug, it is the price of the pattern - and the thing to explain in an interview.

CQRS is **not** the same as Event Sourcing (see demo 02) and does **not** require two databases. The minimum CQRS is two
different classes (a command handler and a query handler); separate stores and messaging are optional steps.

## Run it

```bash
dotnet run --project Session/Microservices/01-Cqrs        # http://localhost:5301
```

Open `requests.http` (VS Code REST Client / Visual Studio / Rider) and send the requests top to bottom, or use curl.

## What to observe

1. `POST /orders` answers **202 Accepted** with an id. Nothing was returned from the read model.
2. `GET /orders/{id}` immediately after -> **404** with `pendingEvents: 1`. `GET /debug/write-side/{id}` shows the order is already there.
3. After ~1.5 s the same query returns **200** - the projection applied the event.
4. `POST .../cancel` twice: the second call is rejected by the **aggregate** (400) - the rule lives in the domain, not in the controller.
5. Change `Projection:LagMs` in `appsettings.json` to `0` or `8000` (it is an `IOptionsMonitor`, no restart needed) and repeat.

## Debug guide (set these breakpoints)

| File | Line to break on | What you see |
| --- | --- | --- |
| `Infrastructure/Cqrs.cs` | `var task = (Task<TResult>)handlerType.GetMethod(...)` | how a command finds its handler (no magic: a DI lookup by closed generic type) |
| `Domain/Order.cs` | `Order.Place` | invariants are checked before anything is stored |
| `Application/Handlers.cs` | `bus.Publish(placed)` | the write side is *finished* here; nothing about reading |
| `Storage/Stores.cs` | `ProjectionWorker.Apply` | the read model is built later, on another thread |

## Try this

- Add a `GetOrdersByCustomerQuery` and a handler. Notice you touched **no** write-side code.
- Add a second projection (e.g. `CustomerSpend`: total per customer) fed by the same events.
- Add a `MarkShippedCommand` + `OrderShipped` event and update the projection.
- Make the read store a different technology (e.g. `ConcurrentDictionary` -> SQLite) without touching a handler.
- Add a pipeline behaviour in `Dispatcher` (validation / transaction / audit) - this is what MediatR "behaviours" are.

## When to use / when not to

Use it when reads and writes are very different (shape, load, scaling), when many screens need different views of the same data,
or when you already publish events. Avoid it for simple CRUD: you pay with eventual consistency, more code and more moving parts.

## Interview questions

- CQRS vs Event Sourcing - are they linked? (No; ES is often combined with CQRS because events feed the projections.)
- How do you handle "read your own write" in the UI? (return the id + version; poll; optimistic UI; wait for version >= N.)
- What happens if the projector crashes? (events are replayed; projections must be idempotent / rebuildable.)
- Where do you put validation? (input shape in the API layer, business rules in the aggregate.)

## In the main solution

`src/Services/Ordering` uses MediatR commands/queries (`CheckoutOrderCommand`, `GetOrdersListQuery`) with validation and logging
behaviours - the same split, but with one database for both sides (the "minimal CQRS" level).
