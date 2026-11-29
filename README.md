# HouseChat

One page for every real-estate project and every home, with a discussion underneath.
See [docs/design.md](docs/design.md) for the product and technical design.

## Layout

| Project | What it is |
|---|---|
| `src/HouseChat.Domain` | Entities, canonical-key rules (one place = one post), thread catalog |
| `src/HouseChat.Data` | EF Core 11 + Npgsql, migrations |
| `src/HouseChat.Ui` | Razor Class Library: all pages and components, shared by web and (later) MAUI |
| `src/HouseChat.Web` | ASP.NET Core host: Blazor Web App, `/healthz`, EF implementations of the UI service interfaces, seed files |
| `src/HouseChat.Ingest` | Worker for the MahaRERA import (stub until M5) |
| `tests/` | Domain tests and database tests that run against real Postgres via Testcontainers |

## Run locally

Requires the .NET 11 SDK and Docker.

```powershell
docker compose up -d postgres
```

```powershell
dotnet run --project src/HouseChat.Web --launch-profile http
```

Open http://localhost:5224. In Development the app applies migrations on startup and loads
`src/HouseChat.Web/seed/sample-pune.json`, a made-up sample set (a banner on every page says so).
Seeding is idempotent; to start over, drop the database volume with `docker compose down -v`.
The container's Postgres listens on **localhost:5433** so it doesn't clash with a local Postgres install
(override with `POSTGRES_HOST_PORT`).

## Test

```powershell
dotnet test
```

The data tests start a throwaway `postgres:17-alpine` container, so Docker must be running.

## Migrations

```powershell
dotnet tool restore
```

```powershell
dotnet ef migrations add <Name> -p src/HouseChat.Data -s src/HouseChat.Data -o Migrations
```

CI fails if the model has changes that no migration covers.

## Deploy to the VPS

1. Install Docker, clone the repo, copy `.env.example` to `.env` and fill it in.
2. Point the domain's DNS at the VPS.
3. Start the stack:

   ```powershell
   docker compose --profile app up -d --build
   ```

   Caddy gets the TLS certificate automatically. The web container applies migrations on start.
4. Schedule `deploy/backup.sh` nightly and copy `deploy/backups/` off the server.
