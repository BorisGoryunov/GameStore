# GameStore

Backend core for a digital goods store. The implementation provides order creation, payment webhooks, idempotency, key delivery, provider fallback, retries, reconciliation, and an in-memory development database.

## Run

```bash
dotnet restore
dotnet run --project src/GameStore.Api
```

Swagger is available at `http://localhost:5096/swagger`.

Without a `Default` PostgreSQL connection string, the API uses an in-memory database and seeds a test key pool.

## Dockerized k6 test

The Compose setup runs PostgreSQL, the API, and k6 in containers. Docker Compose is the only local prerequisite; the database uses temporary storage and is reset when the stack is removed.

Run the test from a clean database:

```bash
docker compose down
docker compose run --rm k6
```

The test sends 50 concurrent duplicate payment webhooks for one order, checks the responses, and waits for delivery. The API is also available at `http://localhost:5080/swagger` while the Compose services are running. Stop the services and discard the test database with:

```bash
docker compose down
```

## API

Create an order:

```bash
curl -X POST http://localhost:5096/api/Orders \
  -H 'Content-Type: application/json' \
  -d '{"sku":"STEAM-TOPUP-500","orderNumber":"ord_00123"}'
```

Send a payment webhook:

```bash
curl -X POST http://localhost:5096/api/webhook/payment \
  -H 'Content-Type: application/json' \
  -d '{"event_id":"evt_a1b2c3","order_id":"ord_00123","status":"paid","amount":500,"currency":"RUB","created_at":"2025-01-01T12:00:00Z"}'
```

Run reconciliation:

```bash
curl -X POST http://localhost:5096/api/Orders/reconcile
```

## 50-webhook race test

```bash
curl -X POST http://localhost:5096/api/Orders \
  -H 'Content-Type: application/json' \
  -d '{"sku":"STEAM-TOPUP-500","orderNumber":"ord-race"}'

seq 1 50 | xargs -P50 -I{} curl -s \
  -X POST http://localhost:5096/api/webhook/payment \
  -H 'Content-Type: application/json' \
  -d '{"event_id":"evt-race","order_id":"ord-race","status":"paid","amount":500,"currency":"RUB","created_at":"2025-01-01T12:00:00Z"}'

curl http://localhost:5096/api/Orders/1
```

The result must contain `status: 4`, one `deliveredCode`, and one unique key use.

## Reliability decisions

- Webhook delivery is deduplicated by a unique `(KeyType, KeyValue)` idempotency key and an in-process event lock.
- Delivery uses a deterministic `request_id` for each order, so timeout retries recover the same provider result.
- `out_of_stock` and `delivery_failed` remain recoverable; reconciliation retries them.
- Payment and delivery state is stored with the order version and auditable money operations.