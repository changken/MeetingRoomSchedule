# Vertical Slice Architecture Template

A pragmatic Vertical Slice Architecture starter for **.NET 10**. A single Web API project, organized by feature instead of by layer. Batteries included, opinionated where it matters, and easy to extend.

## What's included in the template?

A single `src/Web.Api` project (root namespace `Web.Api`) with everything organized around features:

- **Features** (`Features/{Entity}/`) — each use case is **one file**: a `public static class {UseCase}` with a nested command/query, validator, handler, and endpoint.
- **CQRS, MediatR-free** — lightweight custom `ICommand`/`IQuery` + `ICommandHandler`/`IQueryHandler` abstractions (`Common/Messaging/`), discovered by Scrutor assembly scanning.
- **Cross-cutting concerns** — logging and validation implemented as decorators (`Common/Behaviors/`); `Result`/`Error` domain primitives and `IEndpoint` conventions in `Common/`.
- **Persistence** (`Database/`) — EF Core + PostgreSQL (snake_case naming, migrations), `ApplicationDbContext` injected directly into handlers (no repository/`IApplicationDbContext` abstraction), entity configurations, and a domain-events dispatcher.
- **Authentication** (`Authentication/`) — JWT authentication with **refresh tokens** (with token rotation).
- **Authorization** (`Authorization/`) — permission-based authorization.
- **HybridCache** for fast, unified caching with cache invalidation.
- **Web API concerns** — Minimal API endpoints (auto-discovered), **rate limiting** (configurable global + authentication policies), **OpenTelemetry** tracing and metrics (ASP.NET Core, HTTP, Npgsql, runtime), global exception handling and `ProblemDetails`, Serilog structured logging, and Scalar API reference (OpenAPI) with JWT support.
- **Seq** for searching and analyzing structured logs
  - Seq is available at http://localhost:8081 by default
- **Testing** projects
  - Unit testing (`Web.Api.UnitTests`)
  - Integration testing with **Testcontainers** (`IntegrationTests`)

## Demo 帳號與登入

Demo 訪客可以直接在 Scalar 呼叫 `POST /auth/login`，body 帶 `email` 與 `password`，回傳 `accessToken` 與 `expiresIn`（秒）。
再把 `accessToken` 填進 Scalar 的 Bearer 授權即可操作其他端點。不提供 refresh，token 過期就重新登入；登入有速率限制（authentication policy）。

| 帳號 | Email | 角色 |
|---|---|---|
| Alice | `alice@<部署時設定的網域>` | Employee |
| Bob | `bob@<部署時設定的網域>` | Employee |
| Carol | `carol@<部署時設定的網域>` | Employee |
| Dave | `dave@<部署時設定的網域>` | Admin（可管理 Room） |

Email 的網域由設定 `DemoSeed:EmailDomain`（環境變數 `DemoSeed__EmailDomain`，預設 `demo.example.com`）決定，必須和 Supabase 上建立的 Demo 帳號一致，第一次登入時才會連結到對應的 Employee。
實際的 Email 與密碼由部署者在 Supabase 建立帳號時決定，不放進版控；請向部署者索取，或看 demo 站公布的資訊。

部署需要提供的設定（環境變數用 `__` 取代 `:`）：

- `Supabase:Url`：Supabase 專案網址
- `Supabase:AnonKey`：Supabase 專案的 anon key（登入代理呼叫 Supabase Auth 用）

## 部署

Demo 放在一台 Linux 主機（Oracle A1 或家中 N100）上，用 Docker Compose 跑 API 與 cloudflared；資料庫和登入用 Supabase。

```bash
cp .env.example .env        # 填入 Supabase 連線、anon key、Email 網域、tunnel token
docker compose -f docker-compose.prod.yml up -d --build
```

第一次設定可以跑 `bash scripts/setup-deploy.sh`：它會依序帶你到 Supabase、Cloudflare 取值、產生 `.env`、傳到主機並啟動。這個腳本要開瀏覽器，請在自己的電腦上跑，不是在主機上。

- **環境**：部署成 `Testing`，因為 Scalar 與啟動時的 migration、seed 只在 Development／Testing 開放
- **資料庫連線**：連 Supabase 一律用 Session pooler（5432，IPv4）
- **對外**：API 容器不開放埠，只透過 Cloudflare Tunnel 對外；tunnel 的 public hostname 指向 `http://api:8080`。rate limit 依 `X-Forwarded-For` 區分訪客，所以不能讓人繞過 tunnel 直接連到容器
- **ARM**：Dockerfile 沒有寫死架構，在 Oracle A1（arm64）上直接建置即可
- **Supabase 保持活動**：應用程式在跑時，`NoShowReleaseWorker` 每分鐘會操作資料庫，Free 專案因此不會因閒置被暫停
- **更新**：`git pull` 後重跑上面的 `docker compose ... up -d --build`
- **清理資料**：不再有每日重置，訪客留下的資料需要時手動清理

## Getting started

```bash
docker compose up -d        # PostgreSQL + Seq
dotnet run --project src/Web.Api
```

Run the full test suite (the integration tests spin up a throwaway PostgreSQL container, so
Docker must be running):

```bash
dotnet test
```

To target .NET 8 or .NET 9 instead of .NET 10, see the notes in `Directory.Build.props`.

I'm open to hearing your feedback about the template and what you'd like to see in future iterations.

If you're ready to learn more, check out [**Pragmatic Clean Architecture**](https://www.milanjovanovic.tech/pragmatic-clean-architecture?utm_source=ca-template):

- Domain-Driven Design
- Role-based authorization
- Permission-based authorization
- Distributed caching with Redis
- OpenTelemetry
- Outbox pattern
- API Versioning
- Unit testing
- Functional testing
- Integration testing

Stay awesome!
