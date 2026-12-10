# Smart Queue API

A concurrency-safe, PostgreSQL-backed REST API for managing a service center customer queue built with **.NET 10**, **ASP.NET Core**, **Entity Framework Core**, and **PostgreSQL**.

Customers join the queue in `Waiting` status, track their live position, and desk operators atomically claim the next waiting customer (`Serving`) and complete service (`Completed`) without ever calling the same customer twice—even under simultaneous requests.

## Architecture

```text
+-------------------+       HTTP / JSON       +--------------------------------------+       SQL / Npgsql       +------------------+
|  Client           | ----------------------> |  Smart Queue API (.NET 10)           | ----------------------> |  PostgreSQL 18   |
|  Postman / UI     |                         |  QueueController -> QueueService     |                         |  queue_entries   |
+-------------------+                         |  [Transaction + FOR UPDATE SKIP      |                         +------------------+
                                              |   LOCKED] + GlobalExceptionMiddleware|
                                              +--------------------------------------+
```

## Tech Stack

- **.NET 10** (`net10.0`) — ASP.NET Core Web API
- **Entity Framework Core 10** + **Npgsql** (PostgreSQL)
- **OpenAPI** (`/openapi/v1.json`) + **Swagger UI** (`/swagger`) + **Scalar UI** (`/scalar/v1`)
- **Docker** & **Docker Compose** (PostgreSQL 18 + API)
- **xUnit** + **Microsoft.AspNetCore.Mvc.Testing**
- **Postman Collection** (`postman/SmartQueue.postman_collection.json`)

## Project Structure

```text
SmartQueue.sln
├── src/SmartQueue.Api/
│   ├── Controllers/QueueController.cs
│   ├── Data/
│   │   ├── AppDbContext.cs
│   │   ├── DesignTimeDbContextFactory.cs
│   │   └── Migrations/
│   ├── DTOs/
│   ├── Exceptions/
│   ├── Middleware/GlobalExceptionMiddleware.cs
│   ├── Models/
│   ├── Services/
│   ├── Program.cs
│   └── appsettings.json
├── tests/SmartQueue.Tests/
│   ├── CustomWebApplicationFactory.cs
│   ├── PostgresWebApplicationFactory.cs
│   ├── QueueApiTests.cs
│   └── PostgreSqlConcurrencyTests.cs
├── postman/
│   └── SmartQueue.postman_collection.json
├── Dockerfile
├── docker-compose.yml
├── .dockerignore
├── .env.example
└── .gitignore
```

## Quick Start

Both Docker and local execution expose the API at **`http://localhost:5080`**.

### Option A: Run with Docker Compose (Recommended)

Starts PostgreSQL 18, waits for database health, automatically runs EF Core migrations (`AUTO_MIGRATE=true`), and starts the API:

```bash
docker compose up --build
```

To stop and remove containers:

```bash
docker compose down
```

### Option B: Run Locally (.NET 10 SDK + PostgreSQL)

1. Configure your database connection in `src/SmartQueue.Api/appsettings.Development.json` (excluded from Git via `.gitignore`) or set `ConnectionStrings__DefaultConnection` (see `.env.example`):

   ```json
   {
     "ConnectionStrings": {
       "DefaultConnection": "Host=localhost;Port=5432;Database=smart_queue;Username=postgres;Password=YOUR_PASSWORD"
     }
   }
   ```

2. Restore tools and apply EF Core migrations:

   ```bash
   dotnet tool restore
   dotnet tool run dotnet-ef database update --project src/SmartQueue.Api
   ```

3. Run the API:

   ```bash
   dotnet run --project src/SmartQueue.Api
   ```

## Interactive Docs & Health Check

Once running on `http://localhost:5080`:

- **Swagger UI:** `http://localhost:5080/swagger`
- **Scalar UI:** `http://localhost:5080/scalar/v1`
- **OpenAPI JSON:** `http://localhost:5080/openapi/v1.json`
- **Health Check:** `http://localhost:5080/health`

## Database Schema & Lifecycle

Table: `queue_entries`

| Column       | Type                       | Constraints |
| ------------ | -------------------------- | ----------- |
| `id`         | `integer`                  | Primary key, auto-generated |
| `name`       | `varchar(100)`             | Not null |
| `status`     | `varchar(20)`              | Not null, check constraint `IN ('Waiting', 'Serving', 'Completed')` |
| `created_at` | `timestamp with time zone` | Not null, default `CURRENT_TIMESTAMP` |

Composite index: `ix_queue_entries_status_created_at_id` on `(status, created_at, id)` for fast FIFO ordering, position calculation, and row lock scans.

State transitions:

```text
Waiting  ──(POST /api/queue/next)──────────▶ Serving  ──(POST /api/queue/{id}/complete)──▶ Completed
```

## API Endpoints

### Core Queue Endpoints

| Method   | Endpoint          | Description                                               | Status Codes |
| -------- | ----------------- | --------------------------------------------------------- | ------------ |
| `POST`   | `/api/queue`      | Add a customer to the queue (`Waiting`)                   | `201`, `400` |
| `GET`    | `/api/queue`      | List waiting customers in FIFO order with 1-based position (`?status=Waiting\|Serving\|Completed\|All`) | `200`, `400` |
| `GET`    | `/api/queue/{id}` | Get customer details and waiting position (`null` if not waiting) | `200`, `404` |
| `POST`   | `/api/queue/next` | Atomically claim the next waiting customer (`Serving`)    | `200`, `404` |
| `DELETE` | `/api/queue/{id}` | Remove a customer from the queue                          | `204`, `404` |

### Additional Lifecycle & Operational Endpoints

| Method | Endpoint                   | Description                                        | Status Codes |
| ------ | -------------------------- | -------------------------------------------------- | ------------ |
| `POST` | `/api/queue/{id}/complete` | Mark a currently `Serving` customer as `Completed` | `200`, `404`, `409` |
| `GET`  | `/health`                  | Check API and PostgreSQL connectivity              | `200`, `503` |

### Example Requests & Responses

#### Add a customer
```bash
curl -X POST http://localhost:5080/api/queue \
  -H "Content-Type: application/json" \
  -d '{"name": "Murad"}'
```

`201 Created`:
```json
{
  "id": 42,
  "name": "Murad",
  "status": "Waiting",
  "createdAt": "2026-12-10T19:40:00Z",
  "position": 1
}
```

#### Call the next customer (concurrency-safe)
```bash
curl -X POST http://localhost:5080/api/queue/next
```

`200 OK`:
```json
{
  "id": 42,
  "name": "Murad",
  "status": "Serving",
  "createdAt": "2026-12-10T19:40:00Z"
}
```

#### Complete service for a customer
```bash
curl -X POST http://localhost:5080/api/queue/42/complete
```

`200 OK`:
```json
{
  "id": 42,
  "name": "Murad",
  "status": "Completed",
  "createdAt": "2026-12-10T19:40:00Z"
}
```

### HTTP Status Codes & Error Handling

| Status Code | Meaning |
| ----------- | ------- |
| `200 OK` | Request succeeded |
| `201 Created` | Customer added to queue (`Location` header included) |
| `204 No Content` | Customer removed from queue |
| `400 Bad Request` | Validation error (empty/oversized name, invalid `?status=`) |
| `404 Not Found` | Customer ID does not exist or no waiting customers available |
| `409 Conflict` | Invalid state transition (e.g., completing a `Waiting` or already `Completed` customer) |
| `500 Internal Server Error` | Unhandled server error (details hidden outside Development) |
| `503 Service Unavailable` | Database unreachable on `/health` |

All error responses follow **RFC 7807 `ProblemDetails`** (`application/problem+json`):

```json
{
  "title": "Resource Not Found",
  "status": 404,
  "detail": "No waiting customers in the queue.",
  "instance": "/api/queue/next",
  "traceId": "00-..."
}
```

## Concurrency Solution (`POST /api/queue/next`)

### The Race Condition Problem

If two desk operators press **"Next"** (`POST /api/queue/next`) at the exact same millisecond, a naive `SELECT ... LIMIT 1` followed by `UPDATE` allows both requests to read the same `Waiting` customer (e.g., `#3 Leyla`) before either transaction commits, calling the same customer to two desks simultaneously.

### How Smart Queue API Solves It

`QueueService.CallNextAsync` wraps the dequeue operation in an explicit **`READ COMMITTED` PostgreSQL transaction** and claims the next customer atomically using **`FOR UPDATE SKIP LOCKED`**:

```sql
SELECT id, name, status, created_at
FROM queue_entries
WHERE status = 'Waiting'
ORDER BY created_at ASC, id ASC
FOR UPDATE SKIP LOCKED
LIMIT 1;
```

1. **Operator A** begins a transaction and locks row `#3` (`Waiting`), preventing any other transaction from modifying or locking `#3`.
2. **Operator B** arrives concurrently in a separate transaction. Because of **`SKIP LOCKED`**, PostgreSQL immediately skips locked row `#3` without waiting or deadlocking, and locks the next unlocked waiting row (`#4 Tural`).
3. Both operators update their respective rows to `Serving` and commit cleanly—guaranteeing **zero duplicate calls** and **zero lock contention**.
4. Similarly, `POST /api/queue/{id}/complete` uses **`SELECT ... FOR UPDATE`** inside a transaction so concurrent completion requests for the same customer yield exactly one `200 OK` and `409 Conflict` for duplicate attempts.

### Strategy Comparison

| Approach | Duplicate Prevention | Throughput Under Load | Deadlock Risk | Why Used / Not Used |
| --- | --- | --- | --- | --- |
| Naive Read-Then-Write | None (race condition) | High | Low | Unsafe: two operators can call the same customer |
| Table / `SERIALIZABLE` Lock | Strong | Low (retries on conflicts) | Medium | Excessive serialization overhead and retry boilerplate |
| Optimistic Concurrency (`xmin` / version) | Strong | Medium (requires retry loop) | Low | Concurrent operators collide on the first row and must retry |
| **Pessimistic Row Lock (`FOR UPDATE SKIP LOCKED`)** | **Guaranteed** | **High (non-blocking)** | **None** | **Selected: each operator immediately claims the next unlocked customer** |

## Postman Collection

Import [`postman/SmartQueue.postman_collection.json`](postman/SmartQueue.postman_collection.json) into Postman. It uses `{{baseUrl}} = http://localhost:5080`, automatically captures `customerId` on enqueue, and includes test assertions for the full workflow and error scenarios (`400`, `404`, `409`).

## Running Tests

Run the entire suite (functional API tests + real PostgreSQL concurrency stress tests):

```bash
dotnet test
```

The PostgreSQL concurrency tests in `PostgreSqlConcurrencyTests.cs` automatically target a separate `smart_queue_test` database using `SMARTQUEUE_TEST_CONNECTION` (or `src/SmartQueue.Api/appsettings.Development.json` when available), verifying scenarios including **20 concurrent operators calling `POST /api/queue/next` against 10 waiting customers with zero duplicate claims**.

To specify a custom PostgreSQL test connection string explicitly:

```bash
SMARTQUEUE_TEST_CONNECTION="Host=localhost;Port=5432;Database=smart_queue_test;Username=postgres;Password=YOUR_PASSWORD" dotnet test
```
