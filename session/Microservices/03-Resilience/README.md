# Resilience — Basket calls Inventory, Inventory is sick

## Real problem

Checkout calls Inventory for stock. Inventory is overloaded (503 or hangs 30s):

- Every checkout waits → Basket threads fill up → **whole site feels down**.
- Blind retries make Inventory worse (retry storm).

You need: retry blips, **stop calling** when it’s clearly down, timeouts, and sometimes a cached answer.

## What this demo shows

| Scenario | When you’d use it |
|---|---|
| `retry` | Inventory returned 503 twice, then OK — retry with wait + jitter |
| `breaker` | Inventory is down — after a few failures, stop calling for a few seconds |
| `timeout` | Inventory hangs — cut after 500ms, return last known stock |
| `bulkhead` | Too many slow Inventory calls — only 3 at a time so Basket stays alive |

## Run

```powershell
cd Session\Microservices\03-Resilience
dotnet run
dotnet run -- breaker
dotnet run -- --all
```

## Watch for

- `breaker`: only ~4 of 8 calls hit Inventory; the rest fail instantly (`BrokenCircuitException`).
- `timeout`: answer in ~1s with cached stock, not after 3s hang.

## Debug

Break in `FakeDownstream.SendAsync` — count real calls vs business calls. Break on circuit `OnOpened`.

## In your main repo

`Shopping.Aggregator` calls Catalog/Basket/Ordering over HTTP — same place to add timeouts + circuit breaker.
