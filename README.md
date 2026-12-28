# MeetingRoomSchedule — 會議室預約系統

單據點內部會議室預約系統，由系統保證**同一間會議室時段不重疊**，並在**未報到逾時後自動釋放**。

本專案以 **ASP.NET Core 10 + Vertical Slice Architecture + 務實 DDD** 建構後端，搭配 **Vue 3 + TypeScript（OpenAPI 契約驅動）** 前端與 **Testcontainers 真實 PostgreSQL 整合測試**，展示從領域建模、資料一致性設計到雲端部署與工程護欄（Guardrails）的完整實踐。

後端以 Milan Jovanović 的 [Vertical Slice Architecture Template](https://milanjovanovic.tech/templates/vertical-slice-architecture) 為起點，模板範例與內建的 JWT／refresh 已移除，改用 Supabase Auth（授權範圍見 [License](#license)）。

- 🔗 **Live Demo（前端）**：[https://meeting-room-web.pp24513.workers.dev](https://meeting-room-web.pp24513.workers.dev)
  - 登入頁提供 **Employee** 與 **Admin** 的 Demo 一鍵登入，可直接體驗預約、時段衝突（409）、改期、取消、報到與會議室／設備維護。
  - *註：後端常駐 1 個 replica，讓未報到釋放每分鐘執行，也讓 Supabase 免費方案不會因閒置而暫停。*
  - *註：正式環境依最小暴露原則預設關閉 OpenAPI／Scalar 端點；本機執行 `dotnet run` 即可開啟 `/scalar` 互動檢視完整規格。*

---

## 系統架構

### 正式環境（Managed Services）

```mermaid
flowchart LR
    Visitor["使用者瀏覽器"] --> CF["Cloudflare Workers<br/>(Vue 3 + TypeScript SPA)"]
    CF -->|"HTTPS + Bearer JWT<br/>(CORS 白名單)"| ACA["Azure Container Apps<br/>(ASP.NET Core 10 VSA API)"]
    CF -->|"登入取得 JWT"| SupaAuth["Supabase Auth<br/>(OIDC / JWKS)"]
    ACA -->|"OIDC 公鑰驗證"| SupaAuth
    ACA -->|"EF Core 10 + Raw SQL 約束<br/>(meeting schema)"| SupaDB[("Supabase PostgreSQL 17<br/>(Data API 已關閉)")]
```

### 自託管架構（k3s + GitOps）

開發初期先建了自託管 Kubernetes（k3s）搭配 GitOps 的部署鏈路。跑通後評估單人維護公開 Demo 的維運成本太高，正式 Demo 改走上述 Managed Services；k3s 這條鏈路仍保留，CI 在 `main` 更新時會同步更新 gitops repo 的 image tag：

```mermaid
flowchart LR
    Visitor["使用者"] --> CFTunnel["Cloudflare Tunnel<br/>(cloudflared)"]
    CFTunnel -->|"直連 Service"| Pod["k3s Cluster<br/>(API Pod)"]
    ArgoCD["Argo CD (GitOps)"] -.->|"Sync Manifests"| Pod
    GHCR["GitHub Container Registry"] -.->|"Pull Image"| Pod
    Pod --> DB[("PostgreSQL 17")]
```

---

## 核心技術亮點

### 1. 資料庫層級防重疊與併發控制
- 不依賴應用層記憶體鎖或分散式鎖，直接以 PostgreSQL `EXCLUDE USING gist`（`tstzrange` 半開區間 `[start, end)`）保證同一會議室 Active Booking 絕不重疊；捕捉 `23P01` 後回查衝突預約並回傳 `409 Conflict` 附帶衝突資訊（見 [ADR-0001](docs/adr/0001-exclusion-constraint-for-booking-overlap.md)）。
- 寫入交易內依序對 Room 加列鎖（`FOR NO KEY UPDATE`／`FOR UPDATE`）→ 釋放該 Room 已逾時的未報到預約 → 寫入，消除「建立／改期」與「停用 Room／逾時釋放」的競態條件（見 [ADR-0003](docs/adr/0003-no-show-release-sweeper-plus-release-before-write.md)）。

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

完整的心得與程式碼踩雷，包括每個雷的證據（commit、ADR）和現在用什麼擋住它，見 **[docs/lessons-learned.md](docs/lessons-learned.md)**。重點：

- **力氣花在 core domain**：Booking 的寫入路徑由人主導，Room Catalog 的 CRUD 交給 AI，身分驗證直接用 Supabase Auth
- **Spec 是鷹架，用 TDD 推進**：PR 粒度從「一個 PR 包兩份 spec」收斂到「一份 spec 一個 PR」
- **不過度擴張基礎設施**：從自建 k3s 加 GitOps 收斂到 Managed Services；spec 實作到一半不改架構、不擴張基建
- **能寫成確定性檢查的，就不只寫成文件**：架構測試、ESLint、CI 的 `pr-base`
- **前端做到夠用就好**：重心在後端和 AI agent 協作；前端不含業務規則，測試以單元和元件互動為主，E2E 和 browser agent 冒煙還在規劃

---

## 核心 API 端點總覽

除了 `POST /auth/login`，所有端點都須攜帶 Supabase JWT（`Authorization: Bearer <token>`），未在 `employees` 表中登錄的帳號一律回傳 `403 Forbidden`。

| 分類 | Method & Path | 說明 |
|---|---|---|
| **Auth / Rules** | `POST /auth/login` | Demo 登入代理，換取 Supabase `accessToken`（套用嚴格限流） |
| | `GET /me` | 取得目前登入員工資訊與角色 |
| | `GET /booking-rules` | 取得系統預約規則參數（開放時間、報到時窗等） |
| **Bookings** | `POST /bookings` | 建立預約（需帶 `Idempotency-Key`，衝突回 `409`） |
| | `GET /bookings/mine` | 查詢我的預約（可選 `from`、`to` 依台北日期篩選） |
| | `POST /bookings/{id}/reschedule` | 改期（保留原 Id，交易內重新檢查重疊） |
| | `POST /bookings/{id}/cancel` | 取消預約（逾報到截止回 `409`） |
| | `POST /bookings/{id}/check-in` | 報到（限報到時窗內） |
| **Rooms** | `GET /rooms` / `GET /rooms/{id}` | 查詢會議室清單與明細 |
| | `GET /rooms/available` | 依時段、人數、設備搜尋可用會議室 |
| | `GET /rooms/{id}/schedule` | 查詢單一會議室時程表（`from`、`to` 台北日期，半開區間，最長 31 天） |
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

- **可觀測性（Observability）**：後端已完成健康檢查端點（`/health/live`、`/health`）、ACA probe 與結構化日誌；後續於前端顯示請求追蹤識別碼（`X-Request-Id`／`traceId`）（見 Issue #99）。
- **前端 E2E 與部署後冒煙**：導入核心主流程的 Playwright Mock E2E，並評估受控權限下的 Browser Agent 冒煙流程（見 Issue #93）。
- **進階資安加固**：細部 CSP／Security Headers 調校、CI 依賴漏洞掃描與自動化安全檢測。
- **MCP Server 延伸**：於既有 REST API 外層封裝 Model Context Protocol（MCP），支援以 AI 助手查詢空房與操作預約。

---

## 文件導覽

- **領域建模**：[GLOSSARY.md](GLOSSARY.md) · [業務規則範例](docs/domain/examples.md) · [領域故事](docs/domain/stories.md) · [Context Map](docs/domain/context-map.md) · [ERD](docs/domain/erd.md)
- **踩雷與心得**：[docs/lessons-learned.md](docs/lessons-learned.md)
- **架構決策（ADRs）**：[docs/adr/](docs/adr/)（0001 Exclusion Constraint ～ 0006 OpenAPI Schema ID）
- **技術研究**（調研底稿；已定案的部分收斂至[踩雷與心得](docs/lessons-learned.md)與 ADR，E2E 那份仍有待決定的問題）：[取消／改期併發分析](docs/research/cancel-reschedule-concurrency.md) · [部署平台比較](docs/research/deployment-platforms.md) · [E2E 與 Browser Agent 評估](docs/research/e2e-and-browser-agent.md)

---

## License

本專案自己撰寫的部分以 [MIT License](LICENSE) 授權。

專案的起始骨架取自 Milan Jovanović 的 [Vertical Slice Architecture Template](https://milanjovanovic.tech/templates/vertical-slice-architecture)（官網免費索取，以 email 寄送，未附授權條款）。由該模板衍生、仍保留原樣的程式碼與文件，著作權歸原作者所有，不在 MIT 授權範圍內。

部分檔案由 [mattpocock/skills](https://github.com/mattpocock/skills) 的 skill 範本產生，依其 MIT 授權使用，版權歸 Matt Pocock；檔案清單見 [LICENSE](LICENSE)。
