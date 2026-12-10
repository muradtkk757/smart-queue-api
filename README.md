# Smart Queue API

A concurrency-safe, PostgreSQL-backed REST API for managing a service center customer queue built with **.NET 10**, **ASP.NET Core**, **Entity Framework Core**, and **PostgreSQL**.

> **Version 2 — Concurrency-Safe Queue Processing & Lifecycle**: Adds pessimistic row-level locking (`SELECT ... FOR UPDATE SKIP LOCKED`) on `POST /api/queue/next`, lifecycle completion (`POST /api/queue/{id}/complete`), status filtering (`GET /api/queue?status=...`), and real PostgreSQL parallel stress tests.

## Tech Stack

- **.NET 10** (`net10.0`) — ASP.NET Core Web API
- **Entity Framework Core 10** + **Npgsql** (PostgreSQL)
- **Microsoft.AspNetCore.OpenApi** + **Scalar.AspNetCore** (`/scalar/v1`)
- **xUnit** + **Microsoft.AspNetCore.Mvc.Testing**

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
├── .env.example
└── .gitignore
```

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

1. **Operator A** begins a transaction and locks row `#3` (`Waiting`), so no other transaction can modify or lock `#3`.
2. **Operator B** arrives concurrently inside its own transaction. Because of **`SKIP LOCKED`**, PostgreSQL immediately skips locked row `#3` without waiting or causing a deadlock, and locks the next unlocked row (`#4 Tural`).
3. Both operators update their respective rows to `Serving` and commit cleanly — **zero duplicate calls** and **zero lock contention**.
4. Similarly, `POST /api/queue/{id}/complete` uses **`SELECT ... FOR UPDATE`** inside a transaction so concurrent completion requests for the same customer produce exactly one `200 OK` and `409 Conflict` for all duplicate requests.

### Strategy Comparison

| Approach | Duplicate Prevention | Throughput Under Load | Deadlock Risk | Why Used / Not Used |
| --- | --- | --- | --- | --- |
| Naive Read-Then-Write | None (race condition) | High | Low | Unsafe: two operators can call the same customer |
| Table / `SERIALIZABLE` Lock | Strong | Low (retries on conflicts) | Medium | Excessive serialization overhead and retry boilerplate |
| Optimistic Concurrency (`xmin` / version) | Strong | Medium (requires retry loop) | Low | Concurrent operators collide on the first row and must retry |
| **Pessimistic Row Lock (`FOR UPDATE SKIP LOCKED`)** | **Guaranteed** | **High (non-blocking)** | **None** | **Selected: each operator immediately claims the next unlocked customer** |

## Getting Started

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/) (or newer compatible SDK)
- [PostgreSQL 16+](https://www.postgresql.org/)

### 1. Configure Database Connection

Edit `src/SmartQueue.Api/appsettings.Development.json` (excluded from Git via `.gitignore`) or set the `ConnectionStrings__DefaultConnection` environment variable (see `.env.example`):

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Host=localhost;Port=5432;Database=smart_queue;Username=postgres;Password=YOUR_PASSWORD"
  }
}
```

### 2. Apply Database Migrations

```bash
dotnet tool restore
dotnet tool run dotnet-ef database update --project src/SmartQueue.Api
```

### 3. Run the API

```bash
dotnet run --project src/SmartQueue.Api
```

Once running, open the interactive API documentation at:
- **Scalar UI:** `http://localhost:5080/scalar/v1`
- **OpenAPI JSON:** `http://localhost:5080/openapi/v1.json`

## API Endpoints

| Method   | Endpoint                   | Description                                                      | Status Codes |
| -------- | -------------------------- | ---------------------------------------------------------------- | ------------ |
| `POST`   | `/api/queue`               | Add a customer to the queue (`Waiting`)                          | `201`, `400` |
| `GET`    | `/api/queue?status=...`    | List entries in FIFO order (`Waiting` default, `Serving`, `Completed`, `All`) | `200`, `400` |
| `GET`    | `/api/queue/{id}`          | Get customer details and waiting position                        | `200`, `404` |
| `POST`   | `/api/queue/next`          | Atomically claim the next waiting customer (`Serving`)           | `200`, `404` |
| `POST`   | `/api/queue/{id}/complete` | Mark a currently `Serving` customer as `Completed`               | `200`, `404`, `409` |
| `DELETE` | `/api/queue/{id}`          | Remove a customer from the queue                                 | `204`, `404` |

### Example Requests

#### Add a customer
```bash
curl -X POST http://localhost:5080/api/queue \
  -H "Content-Type: application/json" \
  -d '{"name": "Murad"}'
```

#### Call the next customer (concurrency-safe)
```bash
curl -X POST http://localhost:5080/api/queue/next
```

```json
{
  "id": 1,
  "name": "Murad",
  "status": "Serving",
  "createdAt": "2026-12-10T19:40:00Z"
}
```

#### Complete service for a customer
```bash
curl -X POST http://localhost:5080/api/queue/1/complete
```

```json
{
  "id": 1,
  "name": "Murad",
  "status": "Completed",
  "createdAt": "2026-12-10T19:40:00Z"
}
```

### Error Handling

All validation, domain, state conflict, and unexpected errors return standard **RFC 7807 `ProblemDetails`** (`application/problem+json`) with `status`, `title`, `detail`, `instance`, and `traceId`.

## Running Tests

Run the full suite (functional API tests + real PostgreSQL concurrency stress tests):

```bash
dotnet test
```

The PostgreSQL concurrency tests in `PostgreSqlConcurrencyTests.cs` automatically connect to a dedicated `smart_queue_test` database using `SMARTQUEUE_TEST_CONNECTION` (or `src/SmartQueue.Api/appsettings.Development.json` when available), verifying scenarios such as 20 concurrent operators calling `/api/queue/next` against 10 waiting customers with **zero duplicate claims**.

To target a specific PostgreSQL test instance explicitly:

```bash
SMARTQUEUE_TEST_CONNECTION="Host=localhost;Port=5432;Database=smart_queue_test;Username=postgres;Password=YOUR_PASSWORD" dotnet test
```
