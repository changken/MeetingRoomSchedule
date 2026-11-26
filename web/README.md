# web：會議室預約系統前端

Vue 3、Vite、TypeScript、Vue Router、Pinia、supabase-js；套件管理用 pnpm。

## 指令

```text
pnpm install
pnpm dev        # http://localhost:5173
pnpm lint       # ESLint
pnpm test       # Vitest
pnpm build
pnpm gen:api    # 從本機 API（http://localhost:5000/openapi/v1.json）重新產生 src/api/schema.d.ts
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
