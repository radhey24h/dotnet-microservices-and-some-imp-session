# Idempotency — double-click / retry must not charge twice

## Real problem

User pays. Network is slow. UI shows spinner → user clicks Pay again, or the gateway retries.  
Without protection, **the card is charged twice**.

Same for: checkout API, create-order, any POST that has a side effect.

## What this demo shows

| Endpoint | Idea |
|---|---|
| `POST /payments/naive` | Bug: every call charges |
| `POST /payments` + `Idempotency-Key` | Same key + same body → same response, **one** charge |
| `PUT /orders/{id}/payment` | Client picks the id — second call finds existing payment |

## Run

```powershell
cd Session\Microservices\07-Idempotency
dotnet run
# http://localhost:5307 — use requests.http top to bottom
# finish with GET /payments — see how many charges really happened
```

## Watch for

- Naive twice → 2 charges.  
- Safe twice → 1 charge + header `Idempotent-Replayed: true`.  
- Same key, different body → `422`. Concurrent same key → `409`.

## Debug

Break in `IdempotencyFilter` (`store.Begin`) and `PaymentProcessor.ChargeAsync` (count how often money moves).
