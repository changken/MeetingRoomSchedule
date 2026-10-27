# ADR 0002：沿用模板的 EF Core migrations，PostgreSQL 特有的約束寫成 raw SQL

- 狀態：Accepted
- 日期：2026-10

## Context

核心約束用到 EF Core fluent API 表達不了的 PostgreSQL 功能：`tstzrange`、`EXCLUDE USING gist`、partial index、range 上的 `CHECK`。
conference-agenda 為此改用 SQL-first（ADR 0004），當初規劃時也打算用 DbUp。
但這個專案是從 Milan 的 Vertical Slice 模板起步的：模板已經內建 EF Core migrations、啟動時會呼叫 `Database.Migrate()`，`add-entity` skill 也假設用 migration。

## Decision

- 沿用 EF Core migrations，作為 schema 的版本化來源；啟動時和整合測試都透過 `Database.Migrate()` 套用
- EF 能表達的部分（表、欄位、FK、一般 index）用 entity configuration
- EF 表達不了的部分（`CREATE EXTENSION btree_gist`、exclusion constraint、partial index、range `CHECK`），在 migration 的 `Up`／`Down` 裡用 `migrationBuilder.Sql(...)` 寫，並加上中文註解，說明它對應哪一條不變條件
- 資料表放在 `meeting` schema，不放 `public`（見 ADR 0004 的 Data API 說明），`Schemas.Default` 跟著改

## Considered Options

| 方案 | 不採用的原因 |
|---|---|
| SQL-first + DbUp | 約束都集中在 `.sql` 檔，比較好講解；但要拆掉模板的 migrations、`MigrationExtensions` 和 `add-entity` 流程，之後每個 skill 都得改 |

## Consequences

**好處**
- 跟模板和 skill 一致，`dotnet ef migrations add` 照常可用
- 本機、Testcontainers、正式環境都套用同一批 migration

**代價**
- model snapshot 看不到 raw SQL 的約束；之後如果重新產生 migration，或手動改 schema，很容易漏掉。所以整合測試要明確驗證約束存在（例如故意寫入重疊的 Booking，要撞 23P01）
- 有多個實例同時啟動時，會同時跑 migration。MVP 只跑單一實例，可以接受
