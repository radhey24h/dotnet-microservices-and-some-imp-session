# 04 - Saga (Orchestration)

> A **saga** replaces a distributed transaction with a **sequence of local transactions**, each with a **compensating action**.
> In **orchestration**, one coordinator (the *orchestrator*) tells every participant what to do and decides what to undo on failure.

## The problem

"Place order" touches three services, each with its own database:

```
Inventory (reserve stock)  ->  Payment (charge card)  ->  Shipping (schedule delivery)
```

There is no single transaction across three databases (2PC/MSDTC does not scale, and message brokers/NoSQL don't support it).
What if shipping fails after the card was charged? You need a **defined way to get back to a consistent state**.

## The idea

```
              +---------------------+
              |   Order Orchestrator |   persisted SagaState: step, status, completed steps
              +---------------------+
   command |         | command         | command
           v         v                 v
      Inventory    Payment           Shipping
      reserve      charge            schedule         <- forward actions
      release      refund            cancel           <- compensations (run in REVERSE order)
```

- Each step = local transaction + a **compensation** (a *semantic undo*, not a DB rollback: the refund is a new, visible fact).
- The orchestrator stores its progress after every step -> it can **resume after a crash**.
- Failure in step *N* -> run the compensations of steps *N-1 ... 1* in reverse order.

## How to run

```powershell
cd Session\Microservices\04-SagaOrchestration
dotnet run                    # menu
dotnet run -- crash           # one scenario
dotnet run -- --all
```

## Scenarios

| Key | What happens | Look for |
|---|---|---|
| `happy` | reserve -> charge -> ship | the orchestrator log reads like a script |
| `payment-declined` | step 2 fails | only step 1 is compensated (stock released) |
| `shipping-fails` | step 3 fails | refund first, then release: **reverse order** |
| `crash` | process dies after charging, before saving | the DB says step 2 is not done, but money WAS taken; after restart the replay is harmless because payment is **idempotent** |
| `compensation` | refund fails twice, then works / never works | retries with back-off, then `NeedsManualIntervention` |

## Where to put breakpoints

| File | Place | What you learn |
|---|---|---|
| `Saga.cs` | `ContinueAsync`, `await step.ExecuteAsync(...)` | The command being sent; step through the loop |
| `Saga.cs` | `SagaStore.Save` | The state after each step (inspect `state.CompletedSteps`, `NextStep`, `Status`) |
| `Saga.cs` | `CrashIf(...)` | The dangerous window: effect done, progress not yet saved |
| `Saga.cs` | `CompensateAsync` | Reverse iteration + retry logic |
| `Services.cs` | `PaymentService.ChargeAsync` (second call in `crash`) | How idempotency prevents double charge |

## Key design points

1. **Compensation is not rollback.** The customer sees "charged" and later "refunded". Design compensations as real business operations (and think: what if it cannot be undone? e.g. an email already sent. Order steps so the hard-to-undo ones come last: *pivot transaction*).
2. **At-least-once execution => idempotent participants.** After a crash the orchestrator cannot know whether the last command was applied; it sends it again.
3. **Persist before moving on.** Saga state in a durable store (DB table, or a framework like MassTransit state machines, Temporal, Durable Functions, NServiceBus).
4. **Compensations must eventually succeed**: retry; if impossible, alert a human. Never silently swallow.
5. **Isolation is weak.** Between steps, other transactions see intermediate states (stock reserved but order not confirmed). Mitigate with *semantic locks* ("PENDING" status), commutative updates, re-reads.
6. **Timeouts**: a saga waiting for a reply needs a deadline, otherwise it hangs forever.

## Orchestration vs choreography (see demo 05)

| | Orchestration (this demo) | Choreography (demo 05) |
|---|---|---|
| Who knows the flow | One orchestrator | Nobody; it emerges from events |
| Coupling | Orchestrator knows all participants; participants know only their own API | Participants know the events of others |
| Visibility / debugging | Easy: one place, one state | Harder: trace across services |
| Changing the flow | Edit one class | Touch several services |
| Risk | Orchestrator can become a "god service" (keep it free of business rules) | Cyclic dependencies, "event spaghetti" |
| Good for | Long/complex flows, many steps, branching | Few steps, simple flows, loose coupling |

## What this demo simplifies

- Participants are called directly (in-process). In production they are commands over HTTP or messages through a broker, with timeouts, retries and an **outbox** (demo 06) so state change and message are atomic.
- The saga store is an in-memory JSON map standing in for a database table.
- One saga type, steps run sequentially (no parallel branches, no timeouts).

## Exercises

1. Add a fourth step `SendConfirmationEmail`. It has no real compensation. Where should it go in the order and why?
2. Make `ReserveInventory` the failing step (`OUT-OF-STOCK` sku). What gets compensated? (Nothing! Why is that correct?)
3. Crash at `after:ReserveInventory` and at `after:ChargePayment`. Does the resume behave correctly each time?
4. Break idempotency in `PaymentService.ChargeAsync` (remove the `ContainsKey` check) and rerun `crash`. What happens to the customer?
5. Add a deadline: if a step takes longer than 2 s, treat it as failed and compensate. What if the step actually succeeded later? (Hint: why compensations must also be idempotent and tolerant to "nothing to undo".)

## Connection to this repository

Basket checkout in `src/` publishes a `BasketCheckoutEvent` and Ordering consumes it, so there is **no saga and no compensation** yet:
if ordering fails after the basket was cleared, nothing brings the basket back. A natural evolution is an order saga like this one.
