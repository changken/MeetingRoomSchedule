# 研究：前端 E2E 與 LLM browser agent 冒煙測試（issue #62）

- 查閱日期：2026-11-24
- 性質：研究筆記，不改程式碼。放在 `docs/research/`。
- 範圍：#62（三條全部 mock 的 Playwright E2E）是否維持；以及「LLM browser agent 對真實部署做冒煙測試並留截圖」該用什麼形式、要不要進 CI。
- 證據規則：結論只依官方文件、官方 repo／原始碼。查不到標「查不到」。**事實**與**（判斷）**分開標。Slack 那篇是公司自己發表的實驗報告，只當「有人這樣做」的證據。部落格與搜尋結果只當線索，不當依據。

## 結論先看

1. **#62 維持全部 mock。** 它驗的是畫面怎麼呈現後端的回應，規則由後端整合測試保證，mock 不需要帳號、CI 穩定。
2. **browser agent 做成獨立的「部署後冒煙」流程，不是 #62 的替代品。** 用 `claude -p` 加 Playwright MCP（`--headless --isolated`），手動或排程觸發，產出截圖與 JSON 結果。
3. **不當必過檢查。** 官方沒有把 agent 放進 CI 擋合併的做法；Slack 的實驗顯示每次 US$15–30、失敗率 0–48%（見 §5）。先當「會通知、不擋合併」的檢查。
4. **有一處文件矛盾要處理**：`docs/agents/web-testing.md` 第二層寫「Playwright，對真實後端」，#62 寫「全部 mock」。維持 mock 的話，那張表要改成「mock 的主流程 E2E」，另加一層「部署後冒煙」（本文不改該檔）。

---

## 1. mock 與真實 Supabase 帳號的 E2E

### 1.1 本專案前端現況（repo 內）

- `web/src/lib/supabase.ts` 用 `VITE_SUPABASE_URL`、`VITE_SUPABASE_ANON_KEY` 建 client。
- 程式只用 `supabase.auth.getSession()`（`web/src/api/client.ts:20`、`web/src/stores/session.ts:42`），沒有搜到 `getUser()`。

### 1.2 supabase-js 的 session 存哪

事實：

- 預設存在 `localStorage`。auth-js 在 `supportsLocalStorage()` 為真時用 `globalThis.localStorage`，否則退回記憶體。<https://raw.githubusercontent.com/supabase/supabase-js/master/packages/core/auth-js/src/GoTrueClient.ts>
- key 是 `sb-<supabase URL hostname 的第一段>-auth-token`，原始碼：`` `sb-${baseUrl.hostname.split('.')[0]}-auth-token` ``，可用 `auth.storageKey` 覆寫。<https://raw.githubusercontent.com/supabase/supabase-js/master/packages/core/supabase-js/src/SupabaseClient.ts>
- 內容是 JSON，含 `access_token`、`refresh_token`、`expires_at`、`expires_in`、`token_type`、`user`。讀取時至少要有 `access_token`、`refresh_token`、`expires_at` 才算有效。GoTrueClient.ts（同上）
- 過期判斷用 `expires_at * 1000 - Date.now() < EXPIRY_MARGIN_MS`，邊界是 90 秒（3 個 tick，每個 30 秒）。<https://raw.githubusercontent.com/supabase/supabase-js/master/packages/core/auth-js/src/lib/constants.ts>
- Supabase 的 sessions 文件**沒有**寫預設儲存位置與 key，只說可覆寫 `storage`。<https://supabase.com/docs/guides/auth/sessions>

（判斷）偽造 session 要穩，三件事：
1. 把 `VITE_SUPABASE_URL` 設成固定假網址（例如 `https://e2e.supabase.co`），key 就固定是 `sb-e2e-auth-token`；不要寫死專案 ref。若設成 `127.0.0.1`，第一段會變成 `127`。
2. `expires_at` 設遠未來（現在加數小時），避開 90 秒邊界，否則會觸發 refresh 請求。
3. 用 `context.addInitScript` 在頁面腳本之前寫入 localStorage。Playwright 保證該腳本在 document 建立後、頁面腳本執行前執行。<https://playwright.dev/docs/api/class-browsercontext>

### 1.3 三種做法比較

| 做法 | 做什麼 | 優點 | 缺點／前提 |
|---|---|---|---|
| 網路層攔截 `page.route` | 攔截 `/auth/v1/token` 與 API 請求，回固定資料 | 不需帳號與後端；登入流程也能測 | 要維護假回應；需與 OpenAPI 契約對齊（判斷） |
| 直接注入 session | `addInitScript` 寫 localStorage | 跳過登入畫面，快 | **只在 API 也被攔截時成立**：真實後端會驗 Supabase 簽章（<https://supabase.com/docs/guides/auth/jwts>），假 token 過不了。整合測試能自簽 JWT 是因為覆寫了伺服器端驗證設定，對已部署環境用不上 |
| `storageState`（真帳號） | 登入一次存檔，其他測試載入 | 驗到真實 Supabase | 見下 |

`storageState` 事實：

- 涵蓋 cookies、localStorage；IndexedDB 要另外開。存檔含可進帳號的憑證，要放 `.gitignore`。可用 `APIRequestContext` 走 API 登入再存。多角色可各存一份。<https://playwright.dev/docs/auth>
- Playwright 不支援持久化 sessionStorage。同上。
- 真帳號的風險：refresh token 只能用一次，只有 10 秒重用寬限，超過會終止整個 session。<https://supabase.com/docs/guides/auth/sessions>（判斷）多個 worker 共用同一份 state 又各自 refresh，可能把 session 打掉。Playwright 的 CI 文件本來就建議 `workers: 1`。<https://playwright.dev/docs/ci>
- Playwright 的 context 層級 `route` 不攔截 Service Worker 處理的請求，文件建議設 `serviceWorkers: 'block'`；`page.route` 優先於 context 的 route。<https://playwright.dev/docs/api/class-browsercontext>
- `route.fulfill` 回固定資料、`route.fetch` 取真實回應再改、HAR 重播要求 URL 與方法嚴格相符。<https://playwright.dev/docs/mock>

## 2. LLM 驅動瀏覽器做部署後冒煙的常見形式

事實（官方文件能確認的形式）：

- **CLI 非互動**：`claude -p`，可用 `--mcp-config` 掛 MCP、`--output-format json`（含 `total_cost_usd`）、`--json-schema` 取結構化結果；exit code 0 成功、非 0 失敗，但這只代表**那次執行本身**，agent 認定流程失敗時 exit code 仍可能是 0。`structured_output` 欄位在沒產出有效結構時會缺席。<https://code.claude.com/docs/en/headless>
- **GitHub Action**：`anthropics/claude-code-action`，給 `prompt` 即自動模式，可用 `schedule` 觸發。<https://code.claude.com/docs/en/github-actions>
- **SDK 式**：Stagehand 的 `act`／`extract`／`observe`／`agent`，本機 Chrome 或 Browserbase 雲端。<https://docs.stagehand.dev/v3/first-steps/introduction>
- **Test Agents**：planner 產 Markdown 計畫、generator 產 Playwright 測試、healer 修失敗的測試。<https://playwright.dev/docs/test-agents>

（判斷）常見的收斂形式是「agent 探索一次，產出確定性腳本，之後腳本跑 CI」；agent 直接當每次的 pass／fail 判官較少見，也最貴（見 §5）。

## 3. 工具取捨

| 工具 | 誰在迴圈裡 | headless | 進 CI | 成本與備註 |
|---|---|---|---|---|
| **Playwright MCP** | LLM（由 `claude -p` 等 client 驅動） | 有 `--headless`，預設有頭；Docker 只支援 headless Chromium；`--isolated` 把 profile 放記憶體；`--storage-state` 可預載 | README 沒提 CI，但上面三項讓它可行（判斷） | 預設讀 accessibility tree 不用視覺模型；tool schema 與快照吃 context，README 建議 CLI 加 skills 以省 token。截圖用 `browser_take_screenshot`，沒給檔名時存到 `--output-dir`。README 自述「不是安全邊界」。<https://github.com/microsoft/playwright-mcp> |
| **Playwright Test Agents** | LLM 只在產生／修復時；產物是一般測試 | 官方頁沒寫 | **官方頁沒寫能否在 CI 跑，查不到**。（判斷）產出的 `tests/*.spec.ts` 跑起來不需要 LLM，可照一般方式進 CI | 需重新產生定義檔（Playwright 升級後）；healer 可能選擇跳過測試而不是修。<https://playwright.dev/docs/test-agents> |
| **Claude in Chrome** | LLM，用你自己的 Chrome | 否：官方寫「visible Chrome window」，共用你的登入狀態 | **進不了 CI**：用 API key 或 `setup-token` 認證時，Chrome 整合保持關閉；不支援 WSL；需 Pro／Max／Ultra／Team／Enterprise 直連方案 | 適合本機互動驗證，不適合排程。<https://code.claude.com/docs/en/chrome> |
| **Stagehand** | 混合：`act`／`agent` 用 LLM，可快取重播 | 本機需 Chrome；雲端用 Browserbase | 可。`cacheDir` 命中時「no LLM calls, no token cost」，文件建議把快取目錄 commit 進版控給 CI 用。本機快取失敗時的自癒行為文件沒寫 | MIT 授權；要另外的模型 API key，雲端另需 Browserbase key。<https://github.com/browserbase/stagehand>、<https://docs.stagehand.dev/v3/best-practices/caching> |

## 4. 共用公開 demo 的資料隔離與清理

事實（repo 內）：

- 重置端點已在 PR #52 移除；ADR 0004 補充寫明 demo 資料被弄亂「由人手動清理，不做自動重置」，且 demo 帳號含 Admin、密碼公開。`docs/adr/0004*.md`
- 未報到的 Booking 會在開始後 15 分鐘被自動釋放（ADR 0003、`AGENTS.md`）。
- Booking 有 Subject 欄位（`GLOSSARY.md:73`）。

事實（Playwright）：每個 test 獨立 context，但資料庫與後端是共享的，要自己避免衝突；建議用 `testInfo` 衍生唯一識別碼、每個 worker 用自己的帳號。<https://playwright.dev/docs/test-parallel>

（判斷）做法，由重要到次要：
1. **同一次執行自己建、自己取消。** Booking 只做取消，不碰 Admin 的破壞性操作（停用 Room、刪除 Equipment）。
2. **Subject 加固定前綴**加執行編號（例如 `[smoke] <run id>`），人工清理時好辨識。
3. **時段固定明天 10:00–11:00**（照 `docs/agents/web-testing.md`），先用找空房挑沒被訪客占用的 Room。
4. 中途失敗留下的 Active Booking，在開始後 15 分鐘會被未報到釋放自動收掉（請對照 ADR 0003 確認）。因為預約的是明天，這代表**會留到明天 10:15**，這段時間可能占住該 Room。這點要由人決定可不可接受。
5. 登入不需要 secret：登入頁有 demo 帳號的一鍵登入按鈕，agent 點按鈕即可。CI 唯一的 secret 是 LLM API key。本文不收錄任何帳密。

## 5. 有人把 browser agent 放進 CI 嗎

事實：

- Slack Engineering 發表的實驗：跑了 200 多次 agent E2E，用 Playwright MCP、Playwright CLI、agent 產生的測試三種方式，全部在非正式資料的測試 workspace。結果：每次約 US$15–30、MCP 約 5–8 分鐘；失敗率 MCP 0–12%、CLI 12–20%、產生的測試 8–48%；只有約 20% 的執行走相同動作序列。結論是 agent 補充而非取代確定性測試，確定性測試才是 CI 基礎；文中沒有把 agent 當必過檢查。<https://slack.engineering/agentic-testing-where-agents-fit-in-the-e2e-testing-stack/>
- 成本控制的官方手段：`claude -p` 的 `--max-budget-usd`、`--max-turns`（Action 的 `claude_args`）、workflow 層級 timeout 與 concurrency；JSON 輸出有 `total_cost_usd`（客戶端估算，可能與帳單不同）。<https://code.claude.com/docs/en/headless>、<https://code.claude.com/docs/en/github-actions>
- API key：存成 repository secret（`ANTHROPIC_API_KEY`），不 commit。fork 觸發的 workflow 拿不到 secret（`GITHUB_TOKEN` 例外，且是唯讀）。<https://docs.github.com/en/actions/security-for-github-actions/security-guides/using-secrets-in-github-actions>。Action 文件也說公開 repo 的 fork PR 不會有 secret。
- 排程限制：`schedule` 只跑預設分支、高負載時可能延遲或被丟棄、公開 repo 60 天無活動會被停用。<https://docs.github.com/en/actions/writing-workflows/choosing-when-your-workflow-runs/events-that-trigger-workflows>
- 「部署後觸發」的標準模式是 `deployment_status` 加 `PLAYWRIGHT_TEST_BASE_URL`（Playwright 文件舉 Vercel 為例）。<https://playwright.dev/docs/ci> 同頁建議 CI 設 `globalTimeout`。
- 搜尋找到的 qaskills、dev.to、sitepoint 等文章主張「90% 通過率門檻」「確定性預設加 agent 後備」，是二手說法，本文不採用為依據。「沒找到獨立的 flakiness 量測」。

（判斷）處理不確定性的做法：讓 agent 只做「走過流程並截圖」，pass／fail 由確定性檢查決定：
- 用 `--output-format json --json-schema` 要求固定結構（例如 `{ passed, bookingId, screenshots }`），腳本用 jq 讀 `structured_output`；欄位缺席（headless 頁明講可能發生）一律當失敗。
- 腳本再呼叫 API 確認該 Booking 存在，然後取消它。
- 或由人看截圖。agent 自己的結論不當唯一依據。

（判斷）API key 不能只存成 secret，還要限制 agent 能做什麼。依據：ADR 0004 的威脅模型寫明任何訪客都有 Admin，可以改 Room 名稱、Equipment、Booking 的 Subject，agent 透過 accessibility tree 會讀到這些不可信的文字（prompt injection 的入口）；Playwright MCP README 自述「不是安全邊界」。而這個 job 手上有 API key。最小權限跑法（旗標都在 headless 頁）：
- `--bare`，只用 `--mcp-config` 掛 Playwright MCP。
- `--allowedTools` 只列瀏覽器工具，`--permission-mode dontAsk`，不給 Bash 與 Edit。
- 該 workflow 的 `permissions` 只給 `contents: read`，不放其他 secret，API key 只用於這個 job。
- 注意 Playwright MCP 的 `browser_run_code_unsafe` 被 README 標為 RCE 等價，不要放進允許清單。

## 6. 對本專案的建議

| 問題 | 推薦 | 理由 |
|---|---|---|
| #62 維持全部 mock？ | **維持。** 三條流程（建立成功、409 顯示擋住的 Booking 且表單保留、重試帶同一把 `Idempotency-Key`）都是「畫面呈現後端回應」 | 驗收條件就要求不需帳號與後端；規則由後端整合測試保證；mock 在 CI 穩定、免費。同時修正 `web-testing.md` 的矛盾 |
| browser agent 的形式與工具 | **`claude -p` 加 Playwright MCP（`--headless --isolated --output-dir`）**，prompt 指定「明天 10:00–11:00、點一鍵登入、建立後取消」，輸出 JSON 加截圖 | 唯一同時滿足 headless、能放 CI、能存截圖、官方文件齊全的組合。Claude in Chrome 因認證方式與有頭視窗進不了 CI。Test Agents 與 Stagehand 是「產生確定性腳本」的路線，目標不同 |
| 要不要進 CI | **進，但只用 `workflow_dispatch` 加每週 `schedule`，不當必過檢查；以最小權限跑（`--bare`、只允許瀏覽器工具、`dontAsk`、job 只有 `contents: read`），結果以 JSON 結構加 API 確認判定，不看 exit code** | 每次 US$15–30 級別（Slack 的數字，本專案流程較短，實際成本未量測）、失敗率不為零；擋合併會拖慢且誤報。fork PR 拿不到 secret，本來就不該在 PR 上跑 |
| 資料清理 | **同一次執行自己建、自己取消；Subject 加 `[smoke]` 前綴；不做 Admin 破壞性操作** | 沒有重置端點，ADR 0004 規定人工清理，所以要把留下的量壓到最小 |

### 需要使用者決定

1. 冒煙的 pass／fail 由誰判：人看截圖，還是加一個確定性檢查（呼叫 API 確認）？
2. 觸發點：正式 Demo 的 API 由 CI 的 `deploy-azure` job 部署到 Azure Container Apps，前端在 Cloudflare Workers Builds，GitHub 不會自動收到 `deployment_status`。可選 `workflow_dispatch`、`schedule`，或接在 `deploy-azure` 之後跑（但前端由 Workers Builds 另外部署，兩邊不保證同時到位）。（撰寫時假設正式環境是 Argo CD gitops，這點已過時。）
3. 中途失敗留下的預約會占著明天的 Room 到 10:15，可不可接受；或改成從「現在後的空檔」選時段（但 `web-testing.md` 要求不吃預設值）。
4. 用 API key 還是 `CLAUDE_CODE_OAUTH_TOKEN`：Action 文件說後者綁個人訂閱；每月預算上限多少。
5. 時區：GitHub runner 是 UTC，開放時間用 Asia/Taipei 判斷；UTC 16:00 到 24:00 之間「明天」在兩邊不是同一天。headless 瀏覽器要不要設 `timezoneId`、Playwright MCP 能不能設，**本次未查**。prompt 最好直接給日期字串。
6. 是否同時要「把 agent 走過的流程固化成確定性測試」（Test Agents 或 Stagehand 快取），這是另一個 issue 的範圍。

## 7. 來源清單（2026-11-24 擷取）

- Playwright：<https://playwright.dev/docs/auth>、<https://playwright.dev/docs/mock>、<https://playwright.dev/docs/test-agents>、<https://playwright.dev/docs/test-parallel>、<https://playwright.dev/docs/ci>、<https://playwright.dev/docs/api/class-browsercontext>
- Playwright MCP：<https://github.com/microsoft/playwright-mcp>（README）
- Supabase：<https://supabase.com/docs/guides/auth/sessions>、<https://supabase.com/docs/guides/auth/jwts>、auth-js 與 supabase-js 原始碼（`GoTrueClient.ts`、`lib/constants.ts`、`SupabaseClient.ts`，皆在 `supabase/supabase-js` master）
- Claude Code：<https://code.claude.com/docs/en/headless>、<https://code.claude.com/docs/en/github-actions>、<https://code.claude.com/docs/en/chrome>
- Stagehand：<https://github.com/browserbase/stagehand>、<https://docs.stagehand.dev/v3/first-steps/introduction>、<https://docs.stagehand.dev/v3/best-practices/caching>
- GitHub：<https://docs.github.com/en/actions/security-for-github-actions/security-guides/using-secrets-in-github-actions>、<https://docs.github.com/en/actions/writing-workflows/choosing-when-your-workflow-runs/events-that-trigger-workflows>
- Slack Engineering（公司自述的實驗報告）：<https://slack.engineering/agentic-testing-where-agents-fit-in-the-e2e-testing-stack/>
- 專案內：issue #62、`docs/agents/web-testing.md`、`web/AGENTS.md`、`docs/adr/0004*.md`、`web/src/lib/supabase.ts`、`web/src/api/client.ts`、`GLOSSARY.md`

## 8. 查不到或未驗證

- Playwright Test Agents 能否在 CI 跑（官方頁沒寫）、是否支援 headless。
- Playwright MCP 在 CI 的官方範例（README 沒提）；`--storage-state` 與 Supabase session 的搭配未實測。
- Stagehand 本機快取失敗時的自癒行為（文件沒寫）；Browserbase 的價格未查。
- `claude -p` 加 Playwright MCP 的實際單次成本與穩定度：未實測，Slack 的數字不等於本專案。
- Claude Code GitHub Action 的 fork PR 不給 secret：依 GitHub 通則與 Action 文件的 fork 說明，未讀 `docs/security.md`。
- Argo CD 觸發 `repository_dispatch` 的做法。
- 是否有第三方公開案例把 browser agent 當必過檢查：沒找到第一手來源。
- ADR 0003 的「釋放時間點」細節本文引用 `AGENTS.md` 的摘要，未重讀 ADR 全文。
