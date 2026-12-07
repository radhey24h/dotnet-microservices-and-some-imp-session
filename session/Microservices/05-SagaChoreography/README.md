# Saga (choreography) — same checkout, no boss service

## Real problem

Same checkout as demo 04, but **no orchestrator**. Each service listens to events:

- Order publishes `order.placed`
- Inventory listens → publishes `inventory.reserved`
- Payment listens → publishes `payment.succeeded`
- Shipping listens → publishes `shipment.scheduled`

If shipping fails, failure events walk **backwards** (refund, release stock). Easy to add a new listener; hard to see the whole flow in one place.

## What this demo shows

| Scenario | What happens |
|---|---|
| `happy` | events ripple Order → Inventory → Payment → Shipping |
| `payment-declined` | `payment.failed` → Inventory releases stock |
| `shipping-fails` | refund then release via events |
| `duplicates` | broker delivers twice → without inbox customer charged many times |
| `stuck` | Payment crashes → order stays PENDING, stock stuck reserved |

## Run

```powershell
cd Session\Microservices\05-SagaChoreography
dotnet run
dotnet run -- duplicates
dotnet run -- --all
```

## When to use which

| Orchestration (04) | Choreography (this) |
|---|---|
| Long / branching flows | Short simple flows |
| Easy to debug (one state) | Looser coupling |
| One service knows the flow | Flow lives in subscriptions |

## Debug

Break in `InventoryService.Release` during `shipping-fails` — call stack won’t show who started the saga (that’s the hard part).
