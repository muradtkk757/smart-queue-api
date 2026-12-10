# Smart Queue API

A clean, database-backed REST API for managing a service center customer queue built with **.NET 10**, **ASP.NET Core**, **Entity Framework Core**, and **PostgreSQL**.

> **Version 1 — Core Foundation & CRUD API**: Implements the core data model, PostgreSQL schema and initial migration, global `ProblemDetails` error handling, all 5 core queue endpoints, OpenAPI + Scalar UI, and automated integration tests.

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
├── .env.example
└── .gitignore
```

## Database Schema

Table: `queue_entries`

| Column       | Type           | Constraints |
| ------------ | -------------- | ----------- |
| `id`         | `integer`      | Primary key, auto-generated |
| `name`       | `varchar(100)` | Not null |
| `status`     | `varchar(20)`  | Not null, check constraint `IN ('Waiting', 'Serving', 'Completed')` |
| `created_at` | `timestamp with time zone` | Not null, default `CURRENT_TIMESTAMP` |

Composite index: `ix_queue_entries_status_created_at_id` on `(status, created_at, id)` for fast FIFO ordering and position lookups.

## Getting Started

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/) (or newer compatible SDK)
- [PostgreSQL 16+](https://www.postgresql.org/)

### 1. Configure Database Connection

Copy or edit `src/SmartQueue.Api/appsettings.Development.json` (excluded from Git via `.gitignore`) or set the `ConnectionStrings__DefaultConnection` environment variable (see `.env.example`):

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

| Method   | Endpoint          | Description                                      | Status Codes |
| -------- | ----------------- | ------------------------------------------------ | ------------ |
| `POST`   | `/api/queue`      | Add a customer to the queue (`Waiting`)          | `201`, `400` |
| `GET`    | `/api/queue`      | List waiting customers in FIFO order             | `200`        |
| `GET`    | `/api/queue/{id}` | Get customer details and waiting position        | `200`, `404` |
| `POST`   | `/api/queue/next` | Call the next waiting customer (`Serving`)       | `200`, `404` |
| `DELETE` | `/api/queue/{id}` | Remove a customer from the queue                 | `204`, `404` |

### Example Requests

#### Add a customer
```bash
curl -X POST http://localhost:5080/api/queue \
  -H "Content-Type: application/json" \
  -d '{"name": "Murad"}'
```

#### Call the next customer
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

### Error Handling

All validation, domain, and unexpected errors return standard **RFC 7807 `ProblemDetails`** (`application/problem+json`) with `status`, `title`, `detail`, `instance`, and `traceId`.

## Running Tests

```bash
dotnet test
```
