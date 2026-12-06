# 02 - Event Sourcing

> **One sentence:** store *what happened* (immutable events) instead of *what is*; the current state is a replay of the events.

## The concept

Classic persistence overwrites a row: `Balance = 70`. You lose *why* it is 70. With event sourcing you append
`AccountOpened`, `MoneyDeposited(100)`, `MoneyWithdrawn(30)` and compute the balance by folding the list.

```mermaid
flowchart LR
  CMD[Command: Withdraw 30] --> AGG[Account aggregate<br/>rehydrated from events]
  AGG -- decides --> EVT[MoneyWithdrawn]
  EVT -- append, expectedVersion --> ES[(Event store<br/>append-only)]
  ES -- subscribe / replay --> P1[Projection: balances]
  ES -- subscribe / replay --> P2[Projection: reports]
  ES -- load stream --> AGG
```

| Idea | Where in the demo |
| --- | --- |
| Events are facts in the past tense, immutable | `Domain.cs` (records) |
| `Raise` decides, `Apply` only mutates | `Account.Raise` / `Account.Apply` |
| Rehydration = replay | `Account.Rehydrate` |
| Optimistic concurrency (`expectedVersion`) | `EventStore.Append`, `ConcurrencyException` |
| Snapshots are only a cache | `AccountRepository` |
| Projections can be rebuilt from scratch | scenario 4 |
| Events must evolve -> upcasters | scenario 5 |

## Run it

```bash
dotnet run --project Session/Microservices/02-EventSourcing            # interactive menu
dotnet run --project Session/Microservices/02-EventSourcing -- --all   # everything
dotnet run --project Session/Microservices/02-EventSourcing -- 2       # one scenario
```

## What to observe

1. **basics** - the rejected withdrawal writes no event; the state is not stored anywhere.
2. **concurrency** - Bob's save throws `ConcurrencyException` (expected v2, actual v3). He reloads, and now the *business rule* refuses. No locks were held.
3. **timetravel** - the balance after every version; a correction is a new event.
4. **snapshots** - 5250 events replayed vs 250 with a snapshot, and a report that did not exist before is built from history.
5. **versioning** - old payloads stay as written; an upcaster adapts them on read.

## Debug guide

| File | Breakpoint | Why |
| --- | --- | --- |
| `Domain.cs` | `Account.Rehydrate` -> `account.Apply(stored.Data)` | watch the state being rebuilt event by event |
| `EventStore.cs` | `if (stream.Count != expectedVersion)` | the single line that implements optimistic concurrency |
| `Scenarios.cs` | `repository.Save(bob)` in scenario 2 | step into the failing append and read the exception |

## Try this

- Add `AccountFrozen` / `AccountUnfrozen` events and make `Withdraw` respect them.
- Make a second projection that keeps a running balance per account and subscribe it to `EventStore` live instead of replaying.
- Persist the store as JSON lines in a file and reload it.
- Add a `TransferMoney` operation across two accounts. What breaks? (One stream = one consistency boundary: you need a saga, see demos 04/05.)

## Trade-offs

**Pros:** audit trail for free, time travel, new read models from old data, natural fit with CQRS/outbox, easy to debug "how did we get here".
**Cons:** steep learning curve, event schema evolution, eventual consistency of projections, "delete" (GDPR) is hard, queries need projections, not for plain CRUD.

## Interview questions

- Event sourcing vs a plain audit-log table? (An audit log is a *copy*; here the events are the source of truth.)
- How do you query? (Projections / read models.)
- How do you fix a wrong event? (Compensating event; upcasting for schema changes - never mutate history.)
- When do you take snapshots? (When replay cost matters; they are optional and disposable.)

## In the main solution

Not used. The services store current state (MongoDB, Redis, PostgreSQL, SQL Server). Ordering would be a good candidate to try it on.
