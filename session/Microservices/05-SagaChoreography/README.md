# 05 - Saga (Choreography)

> Same business problem as demo 04, opposite style: **no coordinator**. Every service reacts to events published by others and
> publishes its own. The saga is the *emergent* result of subscriptions.

## The idea

```
Order --order.placed--> Inventory --inventory.reserved--> Payment --payment.succeeded--> Shipping --shipment.scheduled--> Order (CONFIRMED)
```

Failure path (shipping has no carrier): the compensation travels **backwards through events**:

```
shipment.failed --> Payment (refund) --payment.refunded--> Inventory (release) --inventory.released--> Order (CANCELLED)
```

Each participant:
- knows **only event names** (a contract), not who produces or consumes them,
- owns its data, does a local transaction, then publishes a fact,
- subscribes to failure events of others to run *its own* compensation.

## How to run

```powershell
cd Session\Microservices\05-SagaChoreography
dotnet run                    # menu
dotnet run -- shipping-fails  # one scenario
dotnet run -- --all
```

## Scenarios

| Key | What happens | Look for |
|---|---|---|
| `happy` | 4 events ripple through 4 services | the printed **event trace**: the only place the whole flow is visible |
| `payment-declined` | `payment.failed` | Inventory releases stock because it *subscribes* to the failure |
| `shipping-fails` | `shipment.failed` | compensation walks back: refund, then release, then cancel |
| `duplicates` | broker delivers every message twice | **without** inbox: `charges=4`, stock wrong. **With** inbox: `charges=1` |
| `stuck` | the Payment handler always throws | retries, dead letter, and the order is **PENDING forever** with stock reserved |

## Where to put breakpoints

| File | Place | What you learn |
|---|---|---|
| `Participants.cs` | `Participant.On(...)` lambda, `await handler(...)` | Every reaction to an event; use the call stack/log to follow the chain |
| `Participants.cs` | `Participant.Emit` | Every fact published; note `correlationId = OrderId` |
| `Participants.cs` | `PaymentService.Charge` | Who calls it, how often (duplicates scenario) |
| `Participants.cs` | `_processed.Add(...)` | The inbox; note it is added **after** the handler succeeds |
| `Scenarios.cs` | `world.PrintSummary` | The final state vs what the flow *should* have produced |

Try it: set a breakpoint in `InventoryService.Release`. In `shipping-fails` the call stack shows only the broker loop; the *cause*
is three services away. That is the debugging cost of choreography.

## Orchestration vs choreography

| | Choreography (this demo) | Orchestration (demo 04) |
|---|---|---|
| Flow knowledge | Spread across all subscribers | One orchestrator |
| Coupling | Low runtime coupling, high *logical* coupling (event contracts) | Orchestrator depends on every participant |
| Adding a participant | Subscribe to an event, nobody else changes | Edit the orchestrator |
| Seeing the state of a saga | Hard: must correlate events (tracing) | Easy: read the saga row |
| Failure handling | Every service must handle failure events; cycles are possible | Central, explicit |
| Timeouts / "stuck" detection | Needs an extra watchdog | Natural (orchestrator owns the clock) |
| Best fit | 2-4 steps, simple linear flows, independent teams | Long, branching, business-critical flows |

Rule of thumb: **start with choreography for simple flows; move to orchestration when you can no longer draw the flow from memory.**
Many real systems mix both: choreography between bounded contexts, orchestration inside one.

## Pitfalls shown by this demo

1. **At-least-once delivery -> duplicates.** In a chain, one duplicate becomes many (4 charges!). Every consumer needs an *inbox* / idempotent handlers (demo 06, 07).
2. **Mark-as-processed after success.** If you record the MessageId before the handler succeeds, a retry looks like a duplicate and the message is lost.
3. **Stuck sagas.** No owner means no timeout. Add a watchdog ("orders PENDING for > 5 min"), monitor dead-letter queues, alert.
4. **Event spaghetti / cycles.** Use consistent naming, document the event catalogue, avoid services that react to each other in a loop.
5. **Observability.** Propagate a correlation id on every event (here `OrderId`) and use distributed tracing (demo 08).
6. **Publish atomically.** In this demo "update state, then publish" is two steps; a crash between them loses an event. The fix is the **outbox** (demo 06).

## Exercises

1. Add a `NotificationService` that sends an email on `shipment.scheduled`. Which existing services did you have to change? (None: that is the strength.)
2. Add a requirement "if payment takes more than 1 s, cancel the order". Where does that logic live in choreography? Compare with orchestration.
3. Make `DuplicateRate = 0.5` with a `Seed` for reproducibility. Does the inbox still keep `charges == 1`?
4. Move `_processed.Add` before `await handler(...)` and run `stuck`. What changes in the retries?
5. Draw the event diagram for a flow with 8 steps. Is it still readable?

## Connection to this repository

Basket -> Ordering in `src/` is a one-hop choreography: Basket publishes `BasketCheckoutEvent` (MassTransit/RabbitMQ), Ordering consumes it.
It works as long as the flow stays that short; payment/inventory steps would raise exactly the problems above.
