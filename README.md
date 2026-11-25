# MeetingRoomSchedule — 會議室預約系統

單據點內部會議室預約系統，由系統保證**同一間會議室時段不重疊**，並在**未報到逾時後自動釋放**。

本專案以 **ASP.NET Core 10 + Vertical Slice Architecture + 務實 DDD** 建構後端，搭配 **Vue 3 + TypeScript（OpenAPI 契約驅動）** 前端與 **Testcontainers 真實 PostgreSQL 整合測試**，展示從領域建模、資料一致性設計到雲端部署與工程護欄（Guardrails）的完整實踐。

後端以 Milan Jovanović 的 [Vertical Slice Architecture Template](https://milanjovanovic.tech/templates/vertical-slice-architecture) 為起點，模板範例與內建的 JWT／refresh 已移除，改用 Supabase Auth（授權範圍見 [License](#license)）。

- 🔗 **Live Demo（前端）**：[https://meeting-room-web.pp24513.workers.dev](https://meeting-room-web.pp24513.workers.dev)
  - 登入頁提供 **Employee** 與 **Admin** 的 Demo 一鍵登入，可直接體驗預約、時段衝突（409）、改期、取消、報到與會議室／設備維護。
  - *註：後端為節省成本開啟 Scale-to-Zero，首次喚醒 API 約需 3–8 秒。*
  - *註：正式環境依最小暴露原則預設關閉 OpenAPI／Scalar 端點；本機執行 `dotnet run` 即可開啟 `/scalar` 互動檢視完整規格。*

---

## 系統架構

### 正式環境（Managed Services）

```mermaid
flowchart LR
    User["使用者瀏覽器"] --> CF["Cloudflare Workers<br/>(Vue 3 + TypeScript SPA)"]
    CF -->|"HTTPS + Bearer JWT<br/>(CORS 白名單)"| ACA["Azure Container Apps<br/>(ASP.NET Core 10 VSA API)"]
    CF -->|"登入取得 JWT"| SupaAuth["Supabase Auth<br/>(OIDC / JWKS)"]
    ACA -->|"OIDC 公鑰驗證"| SupaAuth
    ACA -->|"EF Core 10 + Raw SQL 約束<br/>(meeting schema)"| SupaDB[("Supabase PostgreSQL 17<br/>(Data API 已關閉)")]
```

### 自託管架構（k3s + GitOps）

開發初期先建了自託管 Kubernetes（k3s）搭配 GitOps 的部署鏈路。跑通後評估單人維護公開 Demo 的維運成本太高，正式 Demo 改走上述 Managed Services；k3s 這條鏈路仍保留，CI 在 `main` 更新時會同步更新 gitops repo 的 image tag：

```mermaid
flowchart LR
    User["使用者"] --> CFTunnel["Cloudflare Tunnel<br/>(cloudflared)"]
    CFTunnel -->|"直連 Service"| Pod["k3s Cluster<br/>(API Pod)"]
    ArgoCD["Argo CD (GitOps)"] -.->|"Sync Manifests"| Pod
    GHCR["GitHub Container Registry"] -.->|"Pull Image"| Pod
    Pod --> DB[("PostgreSQL 17")]
```

---

## 核心技術亮點

### 1. 資料庫層級防重疊與併發控制
- 不依賴應用層記憶體鎖或分散式鎖，直接以 PostgreSQL `EXCLUDE USING gist`（`tstzrange` 半開區間 `[start, end)`）保證同一會議室 Active Booking 絕不重疊；捕捉 `23P01` 後回查衝突預約並回傳 `409 Conflict` 附帶衝突資訊（見 [ADR-0001](docs/adr/0001-exclusion-constraint-for-booking-overlap.md)）。
- 寫入交易內依序對 Room 加列鎖（`FOR SHARE`／`FOR UPDATE`）→ 釋放該 Room 已逾時的未報到預約 → 寫入，消除「建立／改期」與「停用 Room／逾時釋放」的競態條件（見 [ADR-0003](docs/adr/0003-no-show-release-sweeper-plus-release-before-write.md)）。

### 2. Vertical Slice Architecture + 交易內冪等重播
- 每個 Use Case 獨立單檔（Command/Query、Handler、FluentValidation、Minimal API Endpoint），高內聚且互不耦合。
- 建立預約的冪等鍵存在資料庫並與建立寫入同一個交易，重試直接重播原始結果（見 [ADR-0005](docs/adr/0005-idempotency-replay-for-create-booking.md)）。

### 3. 用真實 PostgreSQL 跑整合測試
- 併發重疊、列鎖互斥、未報到釋放等不變條件全部在 **Testcontainers 真實 PostgreSQL 容器**中驗證（不用無法執行約束與列鎖的 InMemory DB）。
- 業務規則範例與整合測試一對一對應，詳見 [examples.md](docs/domain/examples.md)。

### 4. 確定性工程護欄（Guardrails）
- **型別契約一致**：後端以自訂 OpenAPI Schema ID（[ADR-0006](docs/adr/0006-openapi-schema-reference-ids-for-nested-slices.md)）輸出規格，前端用 `openapi-typescript` + `openapi-fetch` 生成強型別客戶端。
- **靜態防呆與 CI 門禁**：ESLint 禁止前端直接讀系統時鐘（統一經 `clock.ts`）、禁止裸寫 `fetch`、禁止 `as` 強轉；NuGet 啟用 `--locked-mode`；pnpm 固定版本與套件冷卻期；CI 強制所有 PR 的 base 分支必為 `main`。

---

## 踩坑與工程取捨（Lessons Learned）

| 主題 | 踩到的坑 / 痛點 | 最後的收斂與護欄 |
|---|---|---|
| **OpenAPI 契約落差** | VSA 嵌套 DTO（如 `CreateRoom.Endpoint.Request`）導致多個 slice 在 OpenAPI Schema 撞名；端點未明確宣告回應型別也造成前端處理 `204 No Content` 踩雷 | 實作自訂 `CreateSchemaReferenceId`（[ADR-0006](docs/adr/0006-openapi-schema-reference-ids-for-nested-slices.md)），有回應內容的端點明確宣告 `.Produces<T>()`，讓前端生成的型別成為單一事實來源 |
| **基建過度擴張** | 初期自建 k3s + Argo CD GitOps，結果花太多時間在叢集與網路排錯，偏離專案核心 | 凍結新基建，正式 Demo 改走 `CF Workers + Azure Container Apps + Supabase`，並將經驗整理為架構取捨 |
| **AI Agentic SDLC 的邊界** | 用過 Spec 與 Code 混在同個 context 的工具容易塞爆視窗；改用可自由調度的 SDLC Skill 並將 Spec／Ticket 放進 GitHub Issues 後流暢許多，但發現 Skill 只能顧流程，顧不了軟體架構分層與 Infra 選型 | 建立鐵律：**不在 Feature Spec／Ticket 實作中途穿插改架構或擴張基建**；人主導核心寫入規則與架構決策，AI 在明確護欄內產出周邊功能與前端 |
| **Git Workflow 與 PR 粒度** | 多個 Session／Subagent 並行或使用 Stacked PR 時，容易發生 PR 誤合併到非 `main` 分支或單一 PR 過大難以 review | 統一採單一可部署 `main` 的 GitHub Flow、一份 spec 一個 PR（PR 內多個 commit），並在 CI 加入 `pr-base` 檢查直接擋掉非 `main` base |
| **前後端架構與測試策略差異** | 後端 VSA（純 I/O 契約）適合 Testcontainers TDD；但前端偏向 UI/UX 互動與跨頁狀態，硬套 FSD 或逐畫面 TDD 反而改動過多檔案；另評估過以 LLM Browser Agent 做部署後冒煙 | 前端採 Vue 3 標準分層且嚴格**不含業務規則**（規則全由後端整合測試保證）；前端測試分層為 Vitest 單元／元件保底、Playwright E2E 保留核心主流程（v0.2），Browser Agent 因成本、flakiness 與 prompt injection 風險（[e2e-and-browser-agent.md](docs/research/e2e-and-browser-agent.md)）定位為探索／冒煙輔助，不進必過 CI |

---

## 核心 API 端點總覽

除了 `POST /auth/login`，所有端點都須攜帶 Supabase JWT（`Authorization: Bearer <token>`），未在 `employees` 表中登錄的帳號一律回傳 `403 Forbidden`。

| 分類 | Method & Path | 說明 |
|---|---|---|
| **Auth / Rules** | `POST /auth/login` | Demo 登入代理，換取 Supabase `accessToken`（套用嚴格限流） |
| | `GET /me` | 取得目前登入員工資訊與角色 |
| | `GET /booking-rules` | 取得系統預約規則參數（開放時間、報到時窗等） |
| **Bookings** | `POST /bookings` | 建立預約（需帶 `Idempotency-Key`，衝突回 `409`） |
| | `GET /bookings/mine` | 查詢我的預約 |
| | `POST /bookings/{id}/reschedule` | 改期（保留原 Id，交易內重新檢查重疊） |
| | `POST /bookings/{id}/cancel` | 取消預約（逾報到截止回 `409`） |
| | `POST /bookings/{id}/check-in` | 報到（限報到時窗內） |
| **Rooms** | `GET /rooms` / `GET /rooms/{id}` | 查詢會議室清單與明細 |
| | `GET /rooms/available` | 依時段、人數、設備搜尋可用會議室 |
| | `GET /rooms/{id}/schedule` | 查詢單一會議室時程表 |
| | `POST /rooms` / `PUT /rooms/{id}` | （Admin）建立／更新會議室 |
| | `PUT /rooms/{id}/equipment` | （Admin）設定會議室配備 |
| | `POST /rooms/{id}/deactivate` / `activate` | （Admin）停用／重新啟用會議室 |
| **Equipment** | `GET /equipment` | 查詢設備主檔 |
| | `POST /equipment` / `PUT /equipment/{id}` / `DELETE /equipment/{id}` | （Admin）維護設備主檔 |

---

## 技術棧

| 層級 | 技術選型 |
|---|---|
| **Backend** | ASP.NET Core 10 Minimal API、Vertical Slice Architecture、EF Core 10、FluentValidation |
| **Frontend** | Vue 3、TypeScript、Pinia、Vue Router、Bootstrap 5、`openapi-typescript` + `openapi-fetch` |
| **Database & Auth** | PostgreSQL 17（Supabase，獨立 `meeting` schema）、Supabase Auth（OIDC JWT） |
| **Testing** | xUnit、Testcontainers（PostgreSQL）、Shouldly、Vitest、Vue Test Utils |
| **Deploy & CI** | Cloudflare Workers、Azure Container Apps、GitHub Actions（build / test / lint / pr-base） |

---

## 本機快速開始

### 後端（API + 整合測試）

```bash
# 啟動本機 PostgreSQL 與 Seq（不含 web-api，否則會跟 dotnet run 搶 5000 埠）
docker compose up -d postgres seq

# 啟動 API（Development 環境會自動開啟 /scalar 與套用 migration）
dotnet run --project src/MeetingRoomSchedule.Api

# 執行全部測試（單元 + 架構 + Testcontainers 整合測試；需要 Docker，不需要 compose）
dotnet test MeetingRoomSchedule.slnx
```

### 前端（Vue 3）

```bash
cd web
cp .env.example .env.local   # 填入 VITE_SUPABASE_URL、VITE_SUPABASE_ANON_KEY、VITE_API_BASE_URL
pnpm install
pnpm dev
```

完整前端環境變數、OpenAPI 型別產生與 Cloudflare Workers 部署步驟見 [web/README.md](web/README.md)。

---

## Roadmap（v0.2 規劃）

第一版聚焦於核心預約不變條件、前後端 MVP 閉環與基礎工程護欄；後續預計推進：

- **前端 E2E 與部署後冒煙**：導入核心主流程的 Playwright Mock E2E，並評估受控權限下的 Browser Agent 冒煙流程（見 Issue #93）。
- **進階資安加固**：細部 CSP／Security Headers 調校、CI 依賴漏洞掃描與自動化安全檢測。
- **MCP Server 延伸**：於既有 REST API 外層封裝 Model Context Protocol（MCP），支援以 AI 助手查詢空房與操作預約。

---

## 文件導覽

- **領域建模**：[GLOSSARY.md](GLOSSARY.md) · [業務規則範例](docs/domain/examples.md) · [使用者故事](docs/domain/stories.md) · [Context Map](docs/domain/context-map.md) · [ERD](docs/domain/erd.md)
- **架構決策（ADRs）**：[docs/adr/](docs/adr/)（0001 Exclusion Constraint ～ 0006 OpenAPI Schema ID）
- **技術研究**（調研底稿；已定案的部分收斂至上方取捨表與 ADR，E2E 那份仍有待決定的問題）：[取消／改期併發分析](docs/research/cancel-reschedule-concurrency.md) · [部署平台比較](docs/research/deployment-platforms.md) · [E2E 與 Browser Agent 評估](docs/research/e2e-and-browser-agent.md)

---

## License

本專案自己撰寫的部分以 [MIT License](LICENSE) 授權。

專案的起始骨架取自 Milan Jovanović 的 [Vertical Slice Architecture Template](https://milanjovanovic.tech/templates/vertical-slice-architecture)（官網免費索取，以 email 寄送，未附授權條款）。由該模板衍生、仍保留原樣的程式碼與文件，著作權歸原作者所有，不在 MIT 授權範圍內。
