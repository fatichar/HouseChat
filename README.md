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
The moderator console is at http://localhost:5224/admin; in Development the sign-in page offers
"sign in as a test moderator", so no Firebase project is needed.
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

GitHub Actions tests the code and starts the production Compose stack on the runner.
Successful `master` builds publish the web and ingest images to GHCR and deploy
their digests over SSH. The GitHub `Prod` environment uses
`VPS_SSH_PRIVATE_KEY` and `VPS_SSH_KNOWN_HOSTS`. Install
`deploy/ssh-deploy.sh` as the root-owned forced command for that key. It fetches
the deployment files for the current `master` commit directly from GitHub.

The VPS stores its mode-600 `.env` under `/opt/housechat`. Each release has a
directory under `/opt/housechat/releases`, and `/opt/housechat/current` points
to the last healthy release. PostgreSQL and the ASP.NET Core key ring use
persistent volumes. The rollout stops the app and writes a database backup under
`/opt/housechat/backups` before applying pending migrations. A failed rollout
after migration requires an operator to review schema compatibility before
restoring an earlier release.

### Sign-in and moderators

Sign-in uses the Firebase project `housechat-c0493`; its web config (public values) is in
`src/HouseChat.Web/appsettings.json`. In the Firebase console, Google must be enabled under
Authentication > Sign-in method, and `housechat.in` listed under Authentication > Settings >
Authorized domains.

Set `MODERATOR_EMAIL_1` (and `_2`) in `/opt/housechat/.env` to the Google accounts allowed into
`/admin`, then redeploy. Never commit them.

Uploaded photos live in the `media` volume, next to `pgdata` and `keys`.

### Real data

Places are entered in the console at `/admin`, or imported there from a JSON file (Import, or
`POST /api/admin/import` with a moderator's cookie). Real data is never committed; the first
collection is in `local-data/` (git-ignored).

Host Nginx proxies to `127.0.0.1:5082` with WebSocket support. The two Nginx
files in `deploy/` cover the Certbot webroot and the TLS proxy for
`housechat.in`, with `www.housechat.in` redirecting to the apex.
