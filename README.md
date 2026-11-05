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
