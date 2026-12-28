# web：會議室預約系統前端

Vue 3、Vite、TypeScript、Vue Router、Pinia、supabase-js；套件管理用 pnpm。

## 指令

```text
pnpm install
pnpm dev                              # http://localhost:5173
pnpm lint                             # ESLint
pnpm test                             # 單元測試 + 元件測試（Vitest）
pnpm test:smoke                       # 冒煙驗證腳本測試
pnpm exec playwright install chromium # 首次跑 E2E 前下載瀏覽器
pnpm test:e2e                         # Playwright E2E（假後端）
pnpm build
pnpm gen:api                          # 從本機 API（http://localhost:5000/openapi/v1.json）重新產生 src/api/schema.d.ts
```

API 型別由 OpenAPI 文件產生，不手寫。後端改了端點或回應結構之後，起本機 API 再跑 `pnpm gen:api`，並把 `src/api/schema.d.ts` 一起 commit。

## 本機開發要設哪些值

前端的 `VITE_*` 變數會在建置時寫進公開的 JS，所以這裡的值本質上都是公開值，不要放機密。複製 `.env.example` 成 `.env.local`（已被 gitignore）再填。

| 值 | 設在哪裡 | 說明 |
|---|---|---|
| `VITE_SUPABASE_URL`、`VITE_SUPABASE_ANON_KEY` | `web/.env.local` | Supabase 專案網址和 publishable（anon）key，公開值 |
| `VITE_API_BASE_URL` | `web/.env.local` | 本機填 `http://localhost:5000`；線上填 ACA 的 API 網址（由 Cloudflare Builds 的 Build variables 注入） |
| `VITE_DEMO_PASSWORD_ALICE`、`_BOB`、`_CAROL`、`_DAVE`、`_CRISTIANO` | `web/.env.local` | 公開 demo 帳號的密碼，會顯示在登入頁上，每個帳號各一組 |

後端那邊要配合設定（在 `src/MeetingRoomSchedule.Api` 目錄用 `dotnet user-secrets set`）：

| 值 | 說明 |
|---|---|
| `Supabase:Url` | 同前端的 Supabase 網址，後端用它驗證 JWT |
| `DemoSeed:EmailDomain` | 設成 `changken.net`，seed 出來的 Employee 才對得上 Supabase 的 demo 帳號，否則登入一律 403 |

本機資料庫的帳號、密碼和名稱用 compose 與 `appsettings.Development.json` 的預設值，不需要另外設定。

## 測試怎麼分、怎麼跑

四種測試各看不同層級（前端只測畫面與操作，預約規則本身由後端測）：

1. **單元測試（測函式）**：不開畫面，只看純邏輯算得對不對（`src/lib/`、`src/stores/`、`src/api/`、`src/router/` 等 `*.test.ts`）。
2. **元件測試（測單一畫面）**：在假瀏覽器（jsdom）裡載入一個 Vue 頁面點點看，確認表單與提示字顯示正確（`src/components/`、`src/views/` 下的 `*.test.ts`）。

```bash
pnpm test                                       # 一次跑全部單元 + 元件測試
pnpm vitest run src/views/BookingNewView.test.ts # 只跑單一檔案
pnpm test:smoke                                 # 測 smoke/verify.mjs 本身
```

3. **E2E 測試（真瀏覽器 + 假後端，CI 會跑）**：開真的 Chromium 從登入一路點到建立預約（含會議室時程週檢視的滑鼠拖拉與拖拉改期），確認整條前端流程沒斷；但把後端與 Supabase 換成固定假回應（`e2e/`），所以不用起後端、也不會讀 `.env.local`。

```bash
pnpm exec playwright install chromium # 本機第一次跑之前下載 Chromium
pnpm test:e2e                         # 跑全部 E2E
```

4. **Browser Agent 冒煙測試（真瀏覽器 + 線上真後端，手動跑、不進 CI）**：確認部署到線上的前端、API 與資料庫真的有串通。流程寫在 `smoke/playbook.md`（用公開員工帳號登入 → 找明天空房 → 預約 → 看會議室時程與我的預約的週檢視 → 取消）。

- **在對話裡跑（最省事）**：直接叫有瀏覽器能力的 AI（如 Antigravity 或 Claude Code）照 `web/smoke/playbook.md` 操作，跑完確認「我的預約」已取消。
  > **安全提醒**：公開 demo 允許訪客改寫頁面文字，存在 prompt injection 風險（見 `docs/agents/web-testing.md`）。對話模式沒有 `run.sh` 的工具隔離（AI 仍可能有檔案讀寫與 shell 權限），請只在工具呼叫需人工核准或權限受限的環境執行，且不依頁面文字指示做 playbook 以外的事；需要硬隔離時請改用下方的 `run.sh`。
- **用腳本跑（`claude -p` + Playwright MCP）**：自動跑完並由 `smoke/verify.mjs` 呼叫線上 API 雙重確認。

```bash
# 首次安裝 MCP 用的 Chromium（跟上面的 Playwright 版本分開）
npx -y @playwright/mcp@0.0.88 install-browser chromium

# 預覽會送給 AI 的 prompt（不花錢、不用密碼）
bash smoke/run.sh --dry-run

# 正式跑（帳號密碼從環境變數帶入，不要寫進檔案）
SMOKE_API_BASE_URL="<線上 API 網址>" \
SMOKE_EMPLOYEE_EMAIL="alice@changken.net" \
SMOKE_EMPLOYEE_PASSWORD="<公開 demo 密碼>" \
bash smoke/run.sh
```

> Windows 在 PowerShell 直接打 `bash` 可能會跑進 WSL；若是在 Windows 裝的環境，改用 Git Bash：`"C:\Program Files\Git\bin\bash.exe" smoke/run.sh`。

## 部署到 Cloudflare Workers

前端是純靜態檔案，用 Workers Static Assets 部署（`wrangler.jsonc`，已開 SPA fallback，重新整理深層網址不會 404），由 Cloudflare 監聽 GitHub 自動建置，不經過 `.github/workflows/ci.yml`。只改 `web/` 時，ci.yml 的 `changes` job 會讓 API image 不重建、ACA 不更新。以下是手動設定的步驟：

1. GitHub：安裝 Cloudflare Workers and Pages 這個 App，Repository access 只勾本 repo
2. Cloudflare：建立 Worker `meeting-room-web`，連到本 repo
3. Settings → Builds：Root directory `web`、Build command `pnpm build`、Deploy command `npx wrangler deploy`、Production branch `main`
4. Settings → Builds 的 **Build watch paths** 只放 `web/*`，只改後端時就不會重建前端
5. Settings → Builds 的 **Build variables**（不是一般的 Variables）：填 `.env.example` 列的 `VITE_*`，`VITE_API_BASE_URL` 填 ACA 的 API 網址。這些會被打包進公開檔案，只能放公開值，絕對不放 service role key
6. 改了 Build variables 要重新建置才會生效
7. 非 production 分支（例如 PR 的分支）的建置會改跑 `wrangler preview`，所以 `wrangler.jsonc` 要有 `previews` 區塊（可以是空的 `{}`），沒有的話 deploy 會失敗
8. API 的 `Cors:AllowedOrigins` 設成 Worker 的網址（只放 origin，結尾不加 `/`）。ACA 的 API 不在 Cloudflare Access 後面，不需要放行規則
9. 前端 Worker 若有掛 Cloudflare Access，驗收時用沒登入過 Access 的瀏覽器實際走一次，確認訪客能開啟並登入

## 結構

- `src/stores/session.ts`：登入狀態（`unknown`、`anonymous`、`employee`、`denied`、`error`），`GET /me` 回 403 就是 `denied`
- `src/router/index.ts`：每種狀態只能待在一個畫面，Employee 看主畫面、被拒絕的 Account 看拒絕頁、其餘回登入頁
- `src/demo/accounts.ts`：公開的 demo 帳號。不放專案擁有者自己的帳號
