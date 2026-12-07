# Outbox + Inbox — don’t lose (or invent) checkout events

## Real problem

Basket checkout does two things that are **not** in one database:

1. Save / delete basket  
2. Publish `BasketCheckoutEvent` to RabbitMQ  

If you save then crash before publish → **order never created**.  
If you publish then fail to save → **order for something that doesn’t exist**.

That is the **dual-write** problem. Fix:

- **Outbox**: save business data + “message to send” in **one DB transaction**; a relay publishes later.  
- **Inbox**: consumer remembers message ids so duplicates don’t create two shipments/orders.

## What this demo shows

| Scenario | Meaning |
|---|---|
| `dual-write` | Lost event and ghost event |
| `outbox` | Order + outbox row commit together |
| `duplicates` | Relay crash → same message twice; inbox keeps one shipment |
| `inbox` | Handler fails mid-way; retry still ends with one shipment |
| `end-to-end` | 10 orders + duplicates + crash → still 10 shipments |

## Run

```powershell
cd Session\Microservices\06-OutboxInbox
dotnet run
dotnet run -- dual-write
dotnet run -- --all
```

## Debug

Break on `PlaceWithOutbox` (`BeginTransaction`) and on the inbox `PRIMARY KEY` catch (duplicate skipped).

## In your main repo

`BasketController.Checkout` publishes then deletes the basket — classic dual write across broker + Redis. Ordering should treat event `Id` as idempotent (inbox).
