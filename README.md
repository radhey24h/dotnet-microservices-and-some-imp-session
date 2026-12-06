# .NET 10 shopping microservices

Catalog, basket, discount, ordering, an Ocelot gateway, an aggregator and a Next.js UI - with **end-to-end correlation ids and structured logging**, Docker for every service, Terraform for EKS / Docker Hub / GitHub and GitHub Actions pipelines.

```mermaid
flowchart LR
  UI["web-ui<br/>Next.js :3000"] -->|/api/gateway/*| GW["ocelot-gateway :5010"]
  GW --> CAT["catalog-api"] --> MONGO[(MongoDB)]
  GW --> BAS["basket-api"] --> REDIS[(Redis)]
  GW --> DISC["discount-api"] --> PG[(PostgreSQL)]
  GW --> ORD["ordering-api"] --> SQL[(SQL Server)]
  GW --> AGG["shopping-aggregator"]
  AGG --> CAT & BAS & ORD & DISC
  BAS -- gRPC --> DG["discount-grpc"] --> PG
  BAS -- BasketCheckoutEvent --> MQ{{RabbitMQ}} --> ORD
  CAT & BAS & DISC & DG & ORD & AGG & GW -. Serilog .-> ES[(Elasticsearch)] --> KB[Kibana]
```

| Service | Responsibility | Store | Compose port | `dotnet run` port |
| --- | --- | --- | --- | --- |
| `Catalog.API` | products, search by name / category | MongoDB | 8000 | 5000 |
| `Basket.API` | carts, price discount via gRPC, checkout event | Redis, RabbitMQ | 8001 | 5001 |
| `Discount.API` | coupon CRUD (REST) | PostgreSQL | 8002 | 5002 |
| `Discount.Grpc` | coupon lookup used by the basket | PostgreSQL | 8003 (+8013 health) | 5003 (+5004 health) |
| `Ordering.API` | orders, consumes `BasketCheckoutEvent` (Clean Architecture, MediatR) | SQL Server, RabbitMQ | 8004 | 5005 |
| `Shopping.Aggregator` | catalog + basket + orders in one call, service health | - | 8005 | 5006 |
| `OcelotApiGw` | single entry point for everything above | - | **5010** | 5010 |
| `web/shopping-ui` | storefront + admin using every gateway endpoint | - | **3000** | 3000 |

`Discount.API` and `Discount.Grpc` share the `Discount.Core` library (entities, Dapper repository, schema migrator).

## Run everything (Docker)

```bash
cp .env.example .env        # optional: change passwords / ports
docker compose up -d --build
```

| What | URL |
| --- | --- |
| UI | http://localhost:3000 |
| Gateway (Swagger per service in `Development`) | http://localhost:5010/Catalog |
| Kibana (data view *Application logs* is created automatically) | http://localhost:5601 |
| RabbitMQ management | http://localhost:15672 |

Seed data: the catalog is filled on first start, coupons and one order (user `swn`) are created by the migrators.

### Run a single service from the IDE / CLI

Start only the infrastructure (`docker compose up -d catalogdb basketdb discountdb orderdb rabbitmq elasticsearch kibana`), then `dotnet run --project src/Services/Catalog/Catalog.API` etc. Every `appsettings.json` points at `localhost`. The gateway uses `ocelot.local.json` (localhost ports) when started with `Ocelot__Profile=local`, which its `launchSettings.json` already sets.

## Find the cause of an error end to end

Every request has a correlation id (`X-Correlation-ID`). It is created at the first hop that sees the request (the UI creates one per call), is returned in the response header, appears as `CorrelationId` on **every log line** of every service that touched the request, and is carried over HTTP, gRPC and RabbitMQ messages.

1. A failing call in the UI shows an error box with the correlation id and a **Trace in Kibana** link (also on the *Trace* page, which lists all calls of the browser). From curl: `curl -i http://localhost:5010/Catalog/000000000000000000000000` - the id is in the response headers and in the `problem+json` body (`correlationId`).
2. In Kibana (*Discover*, data view *Application logs*) search `CorrelationId : "<id>"` and sort by `@timestamp`. You see the gateway, the aggregator, the services, the gRPC hop and - after a checkout - the `Ordering.API` consumer, in order.
3. Unhandled exceptions are logged once with the full exception and answered as RFC 7807 `ProblemDetails` that include `traceId` and `correlationId`; validation errors (`400`) list the failing fields.

What is logged (all services, via `Common.Logging`): request start/end with status and duration, outgoing HTTP calls (`LoggingDelegatingHandler`), MediatR requests (`LoggingBehaviour`), message publish/consume, startup/migration steps. Properties: `CorrelationId`, `Application`, `Environment`, `RequestPath`, `TraceId`. Index pattern `applogs-<app>-<env>-<yyyy.MM.dd>`.

Health: `GET /hc` (readiness, JSON with every dependency) and `GET /live` (liveness) on every service; the gateway exposes the aggregated report as `GET /health/services`.

Settings: `ElasticConfiguration:Uri` (empty disables the Elasticsearch sink), `LoggingOptions:JsonConsole=true` (one JSON line per event on stdout - used on Kubernetes).

## Build and test

```bash
dotnet build src/dotnetcore-microservices.sln
dotnet test  src/dotnetcore-microservices.sln     # correlation propagation (HTTP + RabbitMQ), problem details, validation
cd web/shopping-ui && npm ci && npm run lint && npm run build
```

SDK 10 is pinned by `src/Directory.Build.props`; package versions are centralised in `src/Directory.Packages.props` (NuGet audit is on: vulnerable packages fail the build).

## Docker images

Every service has its own multi-stage `Dockerfile` (non-root, port 8080, build context `src`; the UI one has context `web/shopping-ui`). Image names: `shopping-catalog-api`, `shopping-basket-api`, `shopping-discount-api`, `shopping-discount-grpc`, `shopping-ordering-api`, `shopping-aggregator`, `shopping-gateway`, `shopping-web-ui`.

## Deploy to AWS (EKS) with Terraform and GitHub Actions

```
infra/terraform/
  bootstrap/   S3 state bucket, GitHub OIDC role, Docker Hub repos + tokens, GitHub secrets/variables/environment   (run once, locally)
  eks/         VPC, EKS, add-ons (CoreDNS, VPC-CNI, EBS CSI, metrics-server), gp3 storage class, AWS Load Balancer Controller
  workloads/   namespace, data stores, Kibana, the 8 services (HPA, PDB, probes), ALB ingress for UI (and optional Kibana)
  modules/     microservice (Deployment/Service/HPA/PDB) and backing-service (StatefulSet/Service)
.github/workflows/
  ci.yml         build + test + UI lint/build + terraform fmt/validate + docker build, on every PR
  cd.yml         on main / v* tag: push 8 images to Docker Hub, then deploy them to EKS
  terraform.yml  plan / apply / destroy of `eks` or `workloads` by hand (also called by cd.yml)
```

Step by step instructions, required variables and cost notes: [`infra/terraform/README.md`](infra/terraform/README.md).

## Things to know

- **Card data**: Ordering stores card number / CVV exactly as received (inherited from the original sample). The UI masks the card number, but a real shop must tokenise payments (PCI DSS) instead of storing them.
- **Basket prices**: `POST /Basket` expects the *catalog list price* per item and subtracts the current coupon itself. The UI always re-reads list prices before saving, otherwise discounts would be applied twice.
- **Licences**: AutoMapper and MediatR are commercial for larger organisations; check their licence terms before production use.
- **Data stores in Kubernetes** run as single-instance StatefulSets to mirror compose. For production prefer managed services (DocumentDB, ElastiCache, RDS, Amazon MQ, OpenSearch) and change only the connection strings in `infra/terraform/workloads/main.tf`.
- The Visual Studio Docker-Compose project (`.dcproj`) was removed in favour of the root `docker-compose.yml`.
