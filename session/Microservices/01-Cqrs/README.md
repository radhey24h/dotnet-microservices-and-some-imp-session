# CQRS — why the product page and the order write use different models

## Real problem

In a shop, **placing an order** and **listing orders on the UI** need different things:

- Place order: check rules (stock, empty basket), save carefully.
- List orders: show a flat table fast (customer, total, status) — no heavy joins every click.

If both use the same model, either writes become slow/messy or the UI becomes slow. Teams often split them: **commands write**, **queries read**.

## What CQRS means here

| | Write (command) | Read (query) |
|---|---|---|
| Example | `POST /orders` | `GET /orders` |
| Model | `Order` with business rules | `OrderSummary` shaped for the screen |
| After place order | Saved immediately | Updated a moment later (projection) |

Right after place, `GET` can return 404 for ~1.5s. That lag is intentional in this demo so you can see eventual consistency.

## Run

```powershell
cd Session\Microservices\01-Cqrs
dotnet run
# http://localhost:5301 — open requests.http
```

## What to try

1. Place an order → `202` with an id.
2. Immediately `GET /orders/{id}` → often `404` (read side not ready).
3. `GET /debug/write-side/{id}` → order is already there.
4. Wait ~2s, `GET` again → `200`.
5. Cancel twice → second cancel fails with a business error.

## Debug

Break in `ProjectionWorker` and in `PlaceOrderHandler` — watch write store update first, read store later.
