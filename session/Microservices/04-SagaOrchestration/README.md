# Saga (orchestration) — checkout across Inventory, Payment, Shipping

## Real problem

Checkout needs three services (each with its own DB):

1. Reserve stock  
2. Charge card  
3. Book delivery  

There is **no shared transaction**. If shipping fails after the card was charged, you must **refund** and **release stock**. That multi-step “do / undo” flow is a **saga**. Here one **orchestrator** runs the script.

## What this demo shows

| Scenario | What happens |
|---|---|
| `happy` | reserve → charge → ship |
| `payment-declined` | charge fails → release stock |
| `shipping-fails` | ship fails → refund, then release (reverse order) |
| `crash` | app dies after charge; restart continues without double-charging |

## Run

```powershell
cd Session\Microservices\04-SagaOrchestration
dotnet run
dotnet run -- shipping-fails
dotnet run -- --all
```

## Watch for

- Failure → compensations run **backwards**.
- `crash`: payment is charged once even though the step runs twice (idempotent).

## Debug

Break in `OrderSagaOrchestrator.ContinueAsync` and `CompensateAsync`.

## vs your main repo

Basket publishes checkout and deletes the basket; Ordering creates the order. There is **no refund/release path** yet — a saga is what you’d add when payment/inventory join the flow.
