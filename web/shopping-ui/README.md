# ShopMicro UI

Next.js (App Router, React 19, Tailwind 4, TanStack Query) front end for the .NET microservices. It uses **every** gateway endpoint:

| Page | Gateway endpoints |
| --- | --- |
| `/` Dashboard | `GET /health/services`, `GET /Shopping/{userName}`, `GET /Catalog` |
| `/products` | `GET/POST/PUT /Catalog`, `GET/DELETE /Catalog/{id}`, `GET /Catalog/GetProductByName/{name}`, `GET /Catalog/GetProductByCategory/{category}` |
| `/products/[id]` | `GET /Catalog/{id}`, `GET /Discount/{productName}`, `GET/POST /Basket` |
| `/basket` | `GET/POST /Basket`, `GET/DELETE /Basket/{userName}`, `POST /Basket/Checkout` |
| `/orders` | `GET /Order/{userName}`, `POST/PUT /Order`, `DELETE /Order/{id}` |
| `/discounts` | `GET/DELETE /Discount/{productName}`, `POST/PUT /Discount` |
| `/trace` | local log of every call + Kibana deep links |

## How it talks to the backend

The browser only calls its own origin: `app/api/gateway/[...path]/route.ts` proxies to the Ocelot gateway
(`GATEWAY_URL`). No CORS, and the gateway address is a runtime setting.

## Correlation ids

`lib/api.ts` creates an `X-Correlation-ID` for every request. The proxy forwards it, the gateway and all services put it
on every log line (`CorrelationId`), and any failed call is shown with that id and a **Trace in Kibana** link
(`KIBANA_PUBLIC_URL`). The **Trace** page lists all calls of this browser.

## Settings (runtime)

| Variable | Default | Purpose |
| --- | --- | --- |
| `GATEWAY_URL` | `http://localhost:5010` | Ocelot gateway, server side only |
| `KIBANA_PUBLIC_URL` | _empty_ | Browser-reachable Kibana, enables the trace links |

## Run

```bash
npm install
npm run dev        # http://localhost:3000, gateway on :5010 (docker compose up -d from the repo root)
npm run lint
npm run build      # standalone output used by the Dockerfile
```
