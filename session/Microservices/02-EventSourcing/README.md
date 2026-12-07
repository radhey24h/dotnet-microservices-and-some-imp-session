# Event sourcing — keep “what happened”, not only the final balance

## Real problem

A wallet (or loyalty points) shows `Balance = 70`. Support asks: *why* 70? With a normal row update you only see the number. You lost “opened, deposited 100, withdrew 30”.

Banks, ledgers, and audit-heavy domains store **events** (`MoneyDeposited`, `MoneyWithdrawn`) and rebuild the balance by replaying them.

## What this demo shows

| Scenario | Real meaning |
|---|---|
| `basics` | Deposit / withdraw; rejected withdraw writes **no** event |
| `concurrency` | Two tabs withdraw at once — only one wins (version check) |
| `timetravel` | Rebuild balance as it was after event #2 |
| `snapshots` | Don’t replay 5000 events every time — keep a checkpoint |
| `versioning` | Old event shape still loads (upcast) |

## Run

```powershell
cd Session\Microservices\02-EventSourcing
dotnet run
dotnet run -- basics
dotnet run -- --all
```

## Debug

Break in `Account.Apply` (each event changes state) and `EventStore.Append` (version conflict = two writers).
