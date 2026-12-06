# 06 - Transactional Outbox and Inbox

> **Problem:** "save to my database *and* tell other services" are two separate systems; you cannot make them atomic.
> **Outbox** makes the *sending* reliable. **Inbox** makes the *receiving* safe against duplicates.

## 1. The dual-write problem

```csharp
db.Orders.Add(order);
await db.SaveChangesAsync();          // (1) committed
await bus.Publish(new OrderPlaced()); // (2) process dies before this line => event LOST
```

Swap the lines and you get the opposite failure: the event is published, then the commit fails => **ghost event**
for something that never happened. Both orders are wrong. (Demo `dual-write` shows both.)

## 2. Transactional outbox (producer side)

```
 BEGIN TRANSACTION
   INSERT INTO Orders ...
   INSERT INTO Outbox (MessageId, Topic, Payload, SentAt = NULL)    <-- same DB, same transaction
 COMMIT                                                              all-or-nothing
                    |
                    v   (separate process/thread: the RELAY)
   SELECT * FROM Outbox WHERE SentAt IS NULL  ->  publish to broker  ->  UPDATE Outbox SET SentAt = now
```

- State change and "intent to publish" are atomic (one local transaction).
- The relay can crash/restart any time; unsent rows are simply picked up again.
- The relay may publish a row and crash *before* marking it sent => **duplicate**. So outbox = **at-least-once**.
- Relay options: polling `BackgroundService` (simple), or change-data-capture on the outbox table (Debezium), or the framework's built-in
  outbox (**MassTransit** `AddEntityFrameworkOutbox`, **NServiceBus**, **CAP**, **Wolverine**).
- Keep the **same MessageId** for every attempt. It is what the consumer deduplicates on.

## 3. Inbox (consumer side)

```
 BEGIN TRANSACTION
   INSERT INTO Inbox (MessageId)     <-- PRIMARY KEY violation => already processed => skip
   ... business effect (INSERT INTO Shipments ...)
 COMMIT
```

- Because the inbox row and the business effect share a transaction: crash before commit => both rolled back => redelivery works;
  commit done => the duplicate hits the primary key and is skipped.
- Let the **database constraint** do the check. "SELECT then INSERT" has a race between two concurrent consumers.
- Clean up old inbox rows with a retention window longer than the broker's maximum redelivery time.

## 4. Outbox + Inbox = effectively exactly-once

```
at-least-once delivery  +  idempotent consumer  =  exactly-once *effect*
```

True exactly-once delivery does not exist over an unreliable network. Do not rely on a broker flag for it.

## How to run

```powershell
cd Session\Microservices\06-OutboxInbox
dotnet run                       # menu
dotnet run -- duplicates         # one scenario
dotnet run -- --all
```

Uses temporary SQLite files (in your OS temp folder, deleted afterwards). Plain ADO.NET, so every `BeginTransaction`/`Commit` is visible.

## Scenarios

| Key | What it proves |
|---|---|
| `dual-write` | commit-then-publish loses events; publish-then-commit creates ghost events |
| `outbox` | state + message commit atomically; rollback removes both; delayed relay still delivers |
| `duplicates` | relay crash after publish -> duplicate message; consumer without inbox ships twice, with inbox once |
| `inbox` | failure before commit rolls back the inbox row too (retry works); same MessageId twice is processed once |
| `end-to-end` | 10 orders, ~50% broker duplicates, relay crash: still exactly 10 shipments |

## Where to put breakpoints

| File | Place | What you learn |
|---|---|---|
| `Services.cs` | `OrderService.PlaceWithOutbox`, `BeginTransaction` line | Two INSERTs, one atomic unit; step to `Commit` |
| `Services.cs` | `OrderService.FlushOutboxAsync` after `PublishAsync` | The gap between "published" and "marked sent" (crash here for duplicates) |
| `Services.cs` | `ShippingService.HandleAsync`, the `catch (SqliteException ...)` | The inbox primary-key violation = duplicate detected |
| `Services.cs` | `FailuresRemaining` throw | Rollback of shipment + inbox row |

Tip: open the temp `.db` file in a SQLite browser while paused at a breakpoint to see the rows (the path is in `Database._path`).

## Pitfalls

1. **Outbox table grows forever** => purge sent rows (or archive) on a schedule.
2. **Ordering**: a relay with several instances can reorder messages. Use a single relay per outbox, or a partition/sequence key.
3. **Poison messages**: after N failures send to a dead-letter queue and alert (the broker in this demo does that).
4. **Inbox retention**: shorter than broker redelivery window => duplicates slip through.
5. **Idempotency is business-level too**: if you cannot use an inbox, make the operation naturally idempotent (upsert, "set status = X" instead of "increment").
6. **Don't publish from inside the DB transaction** "just this once". That is the dual-write again.

## Exercises

1. In `FlushOutboxAsync`, swap the order: mark as sent first, then publish. Run `duplicates`. What failure mode do you get? (Lost messages: at-most-once.)
2. Remove the `PRIMARY KEY` from `Inbox`. Does `inbox` still pass? Why / why not?
3. Make the relay run concurrently from two tasks. What goes wrong? How would `SELECT ... FOR UPDATE SKIP LOCKED` (PostgreSQL/SQL Server `UPDLOCK, READPAST`) help?
4. Add `Attempts` and `LastError` columns to the outbox and stop retrying after 5 failures.

## Connection to this repository

`Basket.API` (`BasketController.Checkout`) publishes `BasketCheckoutEvent` through MassTransit **directly**, then deletes the basket from Redis.
That is a dual write across two systems: if the process dies after `Publish` but before `DeleteBasket`, the order is created while the
basket stays (the customer can check out twice); a broker outage fails the request after nothing was changed, which is the safer side.
Because Redis is not a SQL database, a classic EF outbox does not apply to the basket itself; typical fixes are making the order creation
idempotent (the event already has an `Id`; Ordering could keep an inbox keyed on it) or moving the basket state into a store that can hold an outbox.
