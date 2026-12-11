# Inventory API (.NET 10) on Azure

![CI/CD](https://github.com/PetreCostin/dotnet-inventory-api-azure/actions/workflows/ci-cd.yml/badge.svg)

A stock-management REST API built with **ASP.NET Core 10 Minimal APIs, EF Core and C#**. It's deployed to **Azure App Service** with **Bicep** infrastructure-as-code and a **GitHub Actions** pipeline that logs in to Azure with OIDC (no stored secrets).

## Features

- Products: CRUD, search, pagination, unique SKUs (case-insensitive)
- **Stock movements** (`In`, `Out`, `Adjustment`) with a full audit history. Stock changes only through movements, and never goes negative
- **Optimistic concurrency** two ways: an EF Core concurrency token (two simultaneous movements can't both succeed), and `If-Match` on updates (`412 Precondition Failed` for stale writes)
- Reports: low stock (most urgent first) and total inventory value, using exact `decimal` math
- **RFC 7807 problem details** for every error, with per-field validation messages (DataAnnotations through an endpoint filter)
- OpenAPI document at `/openapi/v1.json`, health check at `/health` (includes the database)
- **Azure Monitor / Application Insights** through OpenTelemetry, enabled automatically on Azure

## Architecture

```
src/InventoryApi/
  Program.cs                 composition root: EF Core, JSON, ProblemDetails, OpenAPI, health, telemetry
  Domain/Product.cs          rich domain model: ApplyMovement() enforces the stock rules
  Data/InventoryDbContext.cs EF Core mapping (unique SKU index, cascade, enum as string)
  Contracts/                 request and response records with validation attributes
  Endpoints/                 Minimal API endpoint groups + ValidationFilter<T>
tests/InventoryApi.Tests/
  ProductApiTests.cs         integration tests: real HTTP pipeline via WebApplicationFactory
  ProductDomainTests.cs      unit tests for the domain rules
infra/main.bicep             App Service plan, Web App, Application Insights, Log Analytics
.github/workflows/ci-cd.yml  build → test → publish → Bicep → deploy → smoke test
```

Each integration test starts the whole application in memory with its own throwaway SQLite database, so tests are isolated and exercise routing, validation, EF Core and serialization together.

## Run locally

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
dotnet run --project src/InventoryApi      # http://localhost:5080
dotnet test InventoryApi.slnx
```

```bash
curl -X POST localhost:5080/api/products -H "Content-Type: application/json" \
  -d '{"sku":"KBD-001","name":"Mechanical keyboard","price":449.90,"reorderLevel":3,"initialQuantity":12}'

curl -X POST localhost:5080/api/products/1/movements -H "Content-Type: application/json" \
  -d '{"type":"Out","quantity":2,"reason":"Order #1001"}'

curl localhost:5080/api/reports/low-stock
```

Or with Docker: `docker build -t inventory-api . && docker run -p 8080:8080 inventory-api`

## API

| Method | Path | Notes |
| --- | --- | --- |
| GET | `/api/products?search=&lowStockOnly=&page=&pageSize=` | Paginated |
| POST | `/api/products` | `201` + `Location` |
| GET / PUT / DELETE | `/api/products/{id}` | `PUT` supports `If-Match` |
| POST | `/api/products/{id}/movements` | `409` if there isn't enough stock |
| GET | `/api/products/{id}/movements` | Newest first |
| GET | `/api/reports/low-stock` | |
| GET | `/api/reports/inventory-value` | |
| GET | `/health`, `/openapi/v1.json` | |

## Deploy to Azure

1. Create a resource group: `az group create -n rg-inventory -l westeurope`
2. Create an Entra ID app registration with a **federated credential** for this GitHub repository (branch `main`), and give it the *Contributor* role on the resource group ([guide](https://learn.microsoft.com/azure/developer/github/connect-from-azure-openid-connect)).
3. Add these repository **variables**: `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `AZURE_RESOURCE_GROUP`.
4. Push to `main`. The pipeline provisions the infrastructure with Bicep, deploys the app and waits until `/health` responds.

Until the variables are set, the pipeline only builds and tests.

## Next steps

- EF Core migrations instead of `EnsureCreated`
- Azure SQL with managed-identity authentication for multi-instance scale-out (SQLite on `/home` suits a single instance)
- Authentication with Microsoft Entra ID (JWT bearer)

## License

MIT
