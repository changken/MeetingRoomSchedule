# CLAUDE.md

Behavioral guidelines to reduce common LLM coding mistakes. Merge with project-specific instructions as needed.

**Tradeoff:** These guidelines bias toward caution over speed. For trivial tasks, use judgment.

## 1. Think Before Coding

**Don't assume. Don't hide confusion. Surface tradeoffs.**

Before implementing:
- State your assumptions explicitly. If uncertain, ask.
- If multiple interpretations exist, present them - don't pick silently.
- If a simpler approach exists, say so. Push back when warranted.
- If something is unclear, stop. Name what's confusing. Ask.

## 2. Simplicity First

**Minimum code that solves the problem. Nothing speculative.**

- No features beyond what was asked.
- No abstractions for single-use code.
- No "flexibility" or "configurability" that wasn't requested.
- No error handling for impossible scenarios.
- If you write 200 lines and it could be 50, rewrite it.

Ask yourself: "Would a senior engineer say this is overcomplicated?" If yes, simplify.

## 3. Surgical Changes

**Touch only what you must. Clean up only your own mess.**

When editing existing code:
- Don't "improve" adjacent code, comments, or formatting.
- Don't refactor things that aren't broken.
- Match existing style, even if you'd do it differently.
- If you notice unrelated dead code, mention it - don't delete it.

When your changes create orphans:
- Remove imports/variables/functions that YOUR changes made unused.
- Don't remove pre-existing dead code unless asked.

The test: Every changed line should trace directly to the user's request.

## 4. Goal-Driven Execution

**Define success criteria. Loop until verified.**

Transform tasks into verifiable goals:
- "Add validation" → "Write tests for invalid inputs, then make them pass"
- "Fix the bug" → "Write a test that reproduces it, then make it pass"
- "Refactor X" → "Ensure tests pass before and after"

For multi-step tasks, state a brief plan:
```
1. [Step] → verify: [check]
2. [Step] → verify: [check]
3. [Step] → verify: [check]
```

Strong success criteria let you loop independently. Weak criteria ("make it work") require constant clarification.

---

**These guidelines are working if:** fewer unnecessary changes in diffs, fewer rewrites due to overcomplication, and clarifying questions come before implementation rather than after mistakes.

---
## 5. Response In Chinese, Write Code leave some comment in Chinese if necessary

## 6. This Project is ASP.NET 10 WebAPI + Vertical Slice Architecture Template

---

# 會議室預約系統（MeetingRoomSchedule）

讓內部員工預約單一據點的會議室，系統負責防止時段重疊，並在沒人報到時把會議室釋放出來。作品集專案，MVP 會部署成公開 demo：API 加上 `web/` 的 Vue 前端。前端涵蓋一般 Employee 的流程，以及 Admin 的 Room 和 Equipment 維護；demo 的 Admin 帳號是公開的（ADR 0004 補充）。

## 現況

模板範例和內建的 JWT／refresh 已清除；Walking skeleton、Room Catalog、Booking 的建立、查詢、取消、改期、報到與未報到釋放，以及停用和重新啟用 Room，都已合併進 main。前端見 `web/`，進度在 issue #67。碰到跟模板留下的寫法不一致的地方，以這一節和 ADR 為準。

## 先讀這些

- `GLOSSARY.md`：命名 entity、端點、測試、回應訊息之前先查。程式碼和文件一律用詞彙表的詞，不用它在 _Avoid_ 裡列出的詞
- `docs/domain/examples.md`：規則語意以這份為準。動到 Booking 的任何規則前先讀，每個範例對應一個整合測試
- `docs/domain/erd.md`：改 schema、寫 migration、寫 entity configuration 之前先讀
- `docs/domain/context-map.md`：判斷一段程式碼屬於哪個 context、誰主導
- `docs/adr/`：0001 用 exclusion constraint 防重疊、0002 EF migrations 加 raw SQL、0003 未報到釋放的方式、0004 Supabase Auth、0005 冪等回傳原本那筆、0006 OpenAPI Schema 命名防撞。改變相關做法前先讀對應的 ADR
- `docs/domain/stories.md`：員工和管理員怎麼完成一件事的四個故事，是導覽，不是規則的權威（規則以 `examples.md` 為準）。新功能要先在 grill 階段寫或更新故事，再定規則範例，最後 `/to-spec`
- `web/AGENTS.md`：動到 `web/` 之前先讀，前端專屬的規則在那裡

## 分工

- **人主導**：Booking 的寫入路徑，也就是建立、取消、改期、報到、未報到釋放（`Features/Bookings/`）。AI 在這裡只寫測試骨架、列邊界案例、找反例、做 review；只有任務明確要求時才寫實作
- **AI 產生**：Booking 的查詢（找空房、Room Schedule、我的預約）、Room Catalog CRUD、Identity 整合、Demo Operations、seed、文件草稿、整個 `web/`（包含呼叫 Booking 寫入端點的畫面）
- 前端不含規則邏輯：規則參數和報到時窗由後端提供。規則相關的呈現方式（例如 409 要顯示什麼）由人決定，並由人實際操作驗證
- 前端的畫面語言、時間顯示和其他前端專屬規則見 `web/AGENTS.md`
- 規則語意不確定時，停下來問，不要猜

## Core 不變條件

- 同一間 Room 的 Active Booking 不能重疊，這只靠 DB 的 exclusion constraint 保證；捕捉 23P01，再查一次衝突的 Booking，回 409 並附上它（ADR 0001）
- Period 一律是半開區間 `[start, end)`；DB 用 `tstzrange`／`timestamptz` 存 UTC；開放時間用 Asia/Taipei 判斷；「現在」一律來自 `IDateTimeProvider`
- 建立和改期時，在同一個交易裡依序：用 `FOR SHARE` 鎖住 Room 並確認它是啟用的、釋放該 Room 已逾時的 Booking、寫入；停用 Room 和調整容量時用 `FOR UPDATE`，停用 Room 時一樣先釋放該 Room 已逾時的 Booking，再判斷有沒有 Active Booking 擋著（ADR 0003、context-map）
- 報到、取消和釋放都是 `WHERE status = 'confirmed'` 的條件式 UPDATE，三者用同一個截止點（開始後 15 分鐘）互斥：報到和取消要在截止前，釋放要在截止後；取消時先執行釋放，過了截止點就回 409「預約已被釋放」
- 改期是對同一筆 Booking 的一次 UPDATE，保留同一個 Id
- 建立 Booking 的冪等存在 DB，跟建立寫在同一個交易，重試時回傳原本那一筆（ADR 0005）。這個端點不套用模板的 `IdempotencyFilter`
- token 驗證通過、但 `employees` 裡找不到的 Account，一律回 403；Admin 權限透過 `PermissionProvider` 從 `employees.role` 取得

## 偏離模板的地方

- 資料表放在 `meeting` schema（`Schemas.Default`），Supabase 的 Data API 要關閉
- 身分驗證用 Supabase Auth，模板的 Register、Login、Refresh、`TokenProvider`、`PasswordHasher` 已移除（ADR 0004）
- EF 表達不了的約束，寫在 migration 的 `migrationBuilder.Sql()`，並用中文註解標出對應的不變條件（ADR 0002）
- `ErrorType` 已補上 Forbidden（403）和 Unprocessable（422）：403 是不是員工、不是本人或不是管理員；422 是違反依賴現有資料的規則，例如超過容量、Room 已停用

## 測試

- WSL 跑測試的指令與注意事項見 `docs/agents/testing.md`
- 單元測試用 EF InMemory，不會執行 exclusion constraint 和列鎖。所以重疊、併發、狀態轉換互斥的規則，一律寫成整合測試（Testcontainers）
- 整合測試自己簽 JWT、覆寫 JwtBearer 的驗證設定，不連 Supabase；Testcontainers 用的 PostgreSQL 主版本要跟 Supabase 專案一致
- 測試方法名稱用中文描述行為，例如 `時段相接不算重疊`
- 新功能先寫一個會失敗的整合測試，再寫實作；完成的標準是 `dotnet build` 沒有警告、`dotnet test` 全部通過

## Agent skills

### Issue tracker

Issue 和 spec 放在 GitHub（changken/MeetingRoomSchedule）的 Issues，用 `gh` CLI 操作。見 `docs/agents/issue-tracker.md`。PR 的 base 一律是 `main`，CI 的 `pr-base` 會擋其他 base。

### Triage labels

使用預設的五個標籤：needs-triage、needs-info、ready-for-agent、ready-for-human、wontfix。見 `docs/agents/triage-labels.md`。

### Domain docs

單一 context：根目錄的 `GLOSSARY.md` 加上 `docs/adr/`。見 `docs/agents/domain.md`。
