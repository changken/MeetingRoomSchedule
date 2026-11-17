# 研究：Demo 部署平台選擇（issue #38）

> **後續（2026-11-17）**：最後沒有採用本文推薦的 Fly.io，也沒有走 Oracle A1 加 Docker Compose 那條路，改為自架 k3s（arm64）加 Argo CD gitops，入口用 Cloudflare Tunnel。
> 讀的時候請注意：
> - 文中關於每日 `/demo/reset` 和 Forgejo Actions 的前提已不適用（PR #52 移除重置端點）；Supabase 專案的活動改由 `NoShowReleaseWorker` 每分鐘對資料庫的操作維持
> - §5 的 Supabase 連線方式（一律用 Session pooler）和 Oracle A1 的補充章節仍然有效
> - §3 提到的開發用 compose 是 `postgres:18-alpine`、與 Supabase 的 17 不一致，至今仍未修改

- 查閱日期：2026-11-06（下表所有「查閱」皆為此日）
- 性質：研究筆記，不改程式碼。放在 `docs/research/`（沿用 `cancel-reschedule-concurrency.md` 的位置）。
- 前提：ASP.NET 10 WebAPI、Docker 部署、API-only 公開 demo、資料庫是 Supabase PostgreSQL。每日 `/demo/reset` 由 Forgejo Actions 呼叫對外 HTTPS 端點，所以各平台都只需要「有公開 HTTPS URL」，不需要平台內建排程。
- 證據等級：只引用官方文件／定價頁／官方 changelog／專案原始碼。抓不到的標「未驗證」，不用記憶補。

## 1. 結論摘要

**推薦：Fly.io（`auto_stop_machines`，建議用 `suspend`，512MB 約 US$3.69/月）；若堅持零成本，退而求其次用 Render Free（代價是閒置後約 1 分鐘冷啟動）。連 Supabase 一律用 Session pooler（IPv4、5432），不要用 direct connection。**

理由：
1. 只有 Render 與 Koyeb（文件互相矛盾，見 §4.6）宣稱仍有免費服務；Fly 新組織沒有免費方案，但最小機器每月約 US$2.19～3.69，且冷啟動官方標示約 2 秒（stop）／數百毫秒（suspend），遠勝 Render Free 的「約一分鐘」，對「面試官點開 demo」的體驗較重要。
2. 連線面：Supabase 的 direct connection 在 Free／Pro 預設是 IPv6-only，而我們**無法用第一手文件確認 Fly／Render／Railway 等平台的對外 IPv6 能力**（多數頁面未說明）。Session pooler 官方標示「IPv4 on every plan」，並完整支援 prepared statements 與連線層級功能，繞過這個不確定性。
3. Postgres 主版本：Supabase 專案實際為 **17**，Testcontainers 用 `postgres:17`，一致。只有開發用 docker-compose 是 `postgres:18-alpine`，不一致（§3）。
4. 風險提醒（與平台無關）：Supabase Free 專案「一週資料庫活動太少會被暫停」。每日 `/demo/reset` 會碰資料庫，通常能維持活動，但官方明說「不保證」（§5.2）。

## 2. 比較表

| 平台 | 免費額度／試用（需信用卡？） | 冷啟動（閒置→喚醒） | .NET 10 容器 | Secrets／環境變數 | 連 Supabase 的相容性 |
|---|---|---|---|---|---|
| **Fly.io** | 新組織**沒有免費方案**；試用 US$1 額度、7 天或用完為止，試用不需卡，之後需綁卡。`shared-cpu-1x` 256MB US$2.19/月、512MB US$3.69/月（iad/ewr，連續 30 天） | `fly launch` 預設 stop、min 0；stop 冷啟「約 2 秒或更久」，suspend 恢復「數百毫秒」。停止的機器只收 rootfs（US$0.15/GB/月） | Dockerfile 部署：未逐頁驗證（以 Docker image 為通用機制，標未驗證） | `fly secrets set`，執行時為環境變數；設定後會重啟 Machine；非機密值放 `fly.toml` `[env]`（`[env]` 本身未在本次查閱頁面驗證） | 對外 IPv6：**未驗證**（私網頁面未說明）→ 用 Session pooler（IPv4）。Pooler 皆可 |
| **Render** | Free web service：每 workspace 每月 750 小時；閒置 15 分鐘後 spin down；**綁卡需求：未驗證**。Free Postgres：30 天到期、1GB、無備份 | 「約一分鐘」喚醒；Free 還會被隨時重啟；Free 不支援持久磁碟 | **支援**：Docker runtime 從 `Dockerfile` 建置，或部署預建映像 | Dashboard「Advanced」設定 env vars 與 secrets（細節頁未查到內容） | 對外 IPv6：**未驗證**（Outbound IP 頁只列 IPv4 範圍，未說明 IPv6）→ 用 Session pooler。Free 層禁止對外 25/465/587 port，不影響 5432／6543 |
| **Railway** | Trial 一次性 US$5、最多 30 天；之後轉 Free plan（每月 US$1 額度、0.5GB RAM、1 vCPU、1 replica）。Trial 未說需卡；經 GitHub 帳號自動驗證，未驗證者為 Limited Trial（對外網路與 port 受限）。Hobby US$5/月（含 US$5 用量） | Serverless 模式：5～10 分鐘無對外封包後睡眠；首次請求可能 502 | 容器工作負載（Dockerfile）：未逐頁驗證 | Variables：未驗證 | 對外 IPv6：**未驗證**。Limited Trial 對外網路受限，可能影響連 Supabase：**未驗證** |
| **Google Cloud Run** | 永久免費額度（request-based billing）：200 萬請求、360,000 GiB-秒、180,000 vCPU-秒／月；北美出站 1GB。新帳號 US$300／90 天。**必須有帳單帳戶與信用卡** | 官方只說冷啟動包含拉映像與等待監聽，請求最多等「平均啟動時間的 3.5 倍（最少 10 秒）」；**未給閒置縮到 0 的時間**。可設 min instances=1 避免 | 容器（Dockerfile／映像）；Cloud Run 為容器平台。.NET 10 專屬頁面：未驗證 | Secret Manager：`--update-secrets=ENV=SECRET:VERSION` 以環境變數注入；一般 env 用 `--set-env-vars`（未在本次頁面驗證） | 對外 IPv6：**未驗證** → 用 Session pooler。免費區域限制：**未驗證**（定價頁抓不到內文） |
| **Azure Container Apps** | Consumption：每訂閱每月前 180,000 vCPU-秒、360,000 GiB-秒、200 萬請求免費；縮到 0 不收費。**訂閱／信用卡需求：未驗證** | 預設 min 0、HTTP 觸發；縮到 0 的冷卻 300 秒；冷啟動秒數**未驗證** | 容器；.NET 官方有部署頁（未逐頁驗證） | `--secrets name=value` 或 Key Vault 參照；環境變數用 `secretref:name` | 對外 IPv6：**未驗證** → 用 Session pooler |
| **Koyeb** | 文件互相矛盾（§4.6）：FAQ 說每組織一個免費 web Service（512MB、0.1 vCPU、Frankfurt/Washington D.C.）＋一個免費 Postgres（5 小時活動時間、1GB）；定價頁**沒有**列免費運算。要求信用卡（US$29 預授權後取消） | 免費 Instance 閒置 1 小時縮到 0，不可關閉；Deep Sleep 冷啟動 1～5 秒 | 容器：未逐頁驗證 | 未驗證 | 對外 IPv6：**未驗證**；免費實例僅歐美區域，離新加坡的 Supabase 較遠 |
| **自架（家中 K3s／Docker）** | 無平台費用 | 不休眠 | 自己控制 | 自己控制 | 見 §4.7 |

## 3. Postgres 版本對齊結果

| 項目 | 值 | 來源 |
|---|---|---|
| 實際 Supabase 專案（`changken's Project`，ref `xevpvjcyfultsegxmrdi`，ap-southeast-1，ACTIVE_HEALTHY） | `postgres_engine: "17"`，完整版本 `17.6.1.155`，release_channel `ga` | Supabase MCP `list_projects`／`get_project`（唯讀），2026-11-06 |
| 整合測試 Testcontainers | `new PostgreSqlBuilder("postgres:17")` | `tests/IntegrationTests/IntegrationTestWebAppFactory.cs:21` |
| 開發用 compose | `postgres:18-alpine` | `docker-compose.yml:13`、`docker-compose.dev.yaml:3` |

**結論**
- Testcontainers（17）與 Supabase（17）**主版本一致**，符合 AGENTS.md「Testcontainers 的 PostgreSQL 主版本要跟 Supabase 一致」。
- **不一致處**：`docker-compose.yml` 與 `docker-compose.dev.yaml` 的 `postgres:18-alpine`（18 ≠ 17）。這只影響本機開發，不影響 CI／整合測試，但依專案慣例建議改成 17（本次不改程式碼，僅記錄）。
- 若改用平台託管 Postgres：Render 新實例可選 13～18、預設 18（需手動選 17）；Koyeb／Fly／Railway／Cloud Run／Azure 的託管 Postgres 版本**未驗證**。本專案資料庫是 Supabase，不需要平台託管 Postgres，此項僅作對照。
- Supabase 版本政策（官方）：Postgres 14 於 2026-07-01 結束支援，未升級的專案會被自動升到最新版（使用已移除擴充套件的專案改為暫停）；升級頁面沒有列出「完整支援版本清單」與 Postgres 15 的 EOL 日期。結論：Supabase 會往前推版，專案日後可能被升到 18，需定期比對 `get_project` 與 Testcontainers 映像。

## 4. 各項細節與來源

### 4.1 Fly.io
- 無免費方案、試用 US$1／7 天、試用不需卡、之後需綁卡；機器價格、停止中機器只收 rootfs：<https://docs.fly.io/about/pricing>（2026-11-06）
- 自動停止／啟動、stop vs suspend、冷啟動時間、`fly launch` 預設值：<https://docs.fly.io/launch/autostop-autostart/>（2026-11-06）
- Secrets：`fly secrets set`，以環境變數提供，設定後重啟 Machine：<https://docs.fly.io/apps/secrets>（2026-11-06）
- 對外 IPv6：<https://docs.fly.io/networking/private-networking> 未說明（未驗證）。

### 4.2 Render
- 免費 web service（750 小時、15 分鐘閒置、約一分鐘喚醒、限制）與免費 Postgres（30 天到期、14 天寬限）：<https://render.com/docs/free>（2026-11-06）
- Docker runtime／預建映像：<https://render.com/docs/web-services>（2026-11-06）
- Postgres 版本 13～18，預設 18：<https://render.com/docs/postgresql-creating-connecting>（2026-11-06）
- Outbound IP 範圍（只列 IPv4 範例）：<https://render.com/docs/outbound-ip-addresses>（2026-11-06）
- 付費方案價格：<https://render.com/pricing> 抓不到內文（未驗證）。

### 4.3 Railway
- Trial／Free／Hobby 與資源上限：<https://docs.railway.com/reference/pricing/plans>（2026-11-06）
- Trial 條件（US$5、30 天、轉 Free plan US$1／月、Limited Trial）：<https://docs.railway.com/reference/pricing/free-trial>（2026-11-06）
- 休眠機制（5～10 分鐘、首次請求可能 502）：<https://docs.railway.com/reference/app-sleeping>（2026-11-06）
- 用量單價：vCPU US$0.000463／分鐘（約 US$20／月）、記憶體 US$0.000231／GB-分鐘（約 US$10／GB／月）、出站 US$0.05／GB，同上 plans 頁。
- 注意：plans 頁含一句「Not anymore as of March 30th, Railway requires the use of a post-paid card.」語境不明，是否影響 Trial 需卡**未驗證**，使用前應到官方確認。

### 4.4 Google Cloud Run
- 永久免費額度、US$300／90 天、須有帳單帳戶與信用卡：<https://docs.cloud.google.com/free/docs/free-cloud-features>（2026-11-06）
- 冷啟動、min instances、request-based／instance-based 計費：<https://docs.cloud.google.com/run/docs/tips/general>（2026-11-06）
- Secret Manager 以環境變數注入：<https://docs.cloud.google.com/run/docs/configuring/services/secrets>（2026-11-06）
- 定價頁 <https://cloud.google.com/run/pricing> 兩次抓取只有標題，免費額度適用區域**未驗證**。

### 4.5 Azure Container Apps
- 免費額度、縮到 0 不收費、idle 費率：<https://learn.microsoft.com/en-us/azure/container-apps/billing>（文件日期 2025-12-09；2026-11-06 查閱）
- 預設 min 0／max 10、冷卻 300 秒、HTTP 觸發：<https://learn.microsoft.com/en-us/azure/container-apps/scale-app>（2026-11-06）
- Secrets（`--secrets`、`secretref:`、Key Vault）：<https://learn.microsoft.com/en-us/azure/container-apps/manage-secrets>（2026-11-06）
- 定價頁（含同樣免費額度）：<https://azure.microsoft.com/en-us/pricing/details/container-apps/>（2026-11-06）；單價抓不到（未驗證）。
- scale-app 頁備註：.NET 應用在 Container Apps 需啟用 data protection（單一 replica 且不依賴 cookie／antiforgery 時影響有限，是否影響本專案**未驗證**）。

### 4.6 Koyeb
- 免費 Service／Postgres、需信用卡（US$29 預授權）：<https://www.koyeb.com/docs/faqs/pricing>（2026-11-06）
- Scale-to-zero（免費 Instance 閒置 1 小時、Deep Sleep 1～5 秒、Light Sleep 200ms；HTTP/2 請求無法喚醒休眠中的 Service）：<https://www.koyeb.com/docs/run-and-scale/scale-to-zero>（2026-11-06）
- 定價頁 <https://www.koyeb.com/pricing> 最低方案為 Pro US$29／月，只列出 Free 5h Postgres，**沒有列免費運算**，與 FAQ 矛盾 → 免費 Service 是否仍可新建**未驗證**，不建議作為首選。

### 4.7 自架（家中 K3s／Docker）
只列前提與限制：
- 需要穩定對外 HTTPS（Cloudflare Tunnel／反向代理／固定 IP 等，**未於本次研究查證**），且 Forgejo Actions runner 要能打到該 URL。
- 家用網路的上行頻寬、停電、IP 變動、ISP 是否封鎖入站，均需自行確認。
- 家中網路若有 IPv6，可直連 Supabase direct connection；若只有 IPv4 則須用 Session pooler。
- 作品集公開 demo 的可用性取決於家中環境，履歷連結失效的風險較高。

## 5. Supabase 連線相關

### 5.1 連線方式與 IPv4／IPv6
來源：<https://supabase.com/docs/guides/database/connecting-to-postgres>（2026-11-06）

| 模式 | Host | Port | IP |
|---|---|---|---|
| Direct | `db.[PROJECT-REF].supabase.co` | 5432 | Free 與 Pro 為 **IPv6**；有 IPv4 add-on 才有 IPv4（Pro 以上，且會把 IPv6 記錄取代，非 dual-stack） |
| Shared pooler，Session | `aws-[INDEX]-[REGION].pooler.supabase.com` | 5432 | **IPv4**（所有方案） |
| Shared pooler，Transaction | 同上 | 6543 | **IPv4**（所有方案） |

- 使用者名稱：direct 為 `postgres`，pooler 為 `postgres.[PROJECT-REF]`。pooler host 請從 Dashboard Connect 複製，不要自行用 region 拼。
- 官方建議：direct 用於 VM、長時間運作的容器；session mode 是「僅有 IPv4 網路時 direct 的替代」；transaction mode 用於 serverless／edge 的大量短連線。
- 本專案：容器可能只有 IPv4 出口（未驗證），故預設用 **Session pooler**。專案 region 為 ap-southeast-1，pooler host 要用對應的 `aws-N-ap-southeast-1.pooler.supabase.com`。

### 5.2 Free 專案暫停
來源：<https://supabase.com/kb/faqs/platform/free-project-pausing>（2026-11-06）
- 「If a Free project gets too little database activity over a week, Supabase pauses it.」Pro／Team／Enterprise 不會。
- 開 Dashboard 或 app 真實請求都算活動；一天幾個請求通常夠，但「不保證」；暫停前約一週與暫停時各寄一封 email。
- 本專案每日 `/demo/reset` 會寫 DB，應可維持活動；另需確保 reset 失敗時有通知。

### 5.3 Transaction pooler 與本專案（FOR SHARE／FOR UPDATE、交易）
來源：<https://supabase.com/docs/guides/database/connecting-to-postgres>（`#shared-pooler` 段，2026-11-06）
- 官方原文重點：Transaction mode 在每個交易結束後把連線還給 pool；**shared pooler 在 transaction mode 不支援 prepared statements**；`SET`／`RESET`、session-level advisory lock、`LISTEN/NOTIFY`、temp table 不會跨交易保留；不支援 query pipelining。Direct 與 session mode 全部支援。
- 推論（非官方明言）：`FOR SHARE`／`FOR UPDATE` 與 exclusion constraint 都在**單一交易內**完成，交易期間使用同一條後端連線，理論上在 transaction mode 可行；但本專案是否用到 session 層級功能（`SET`、advisory lock）、以及 Npgsql／EF 是否發出 prepared statements，**未驗證**。官方文件**沒有**明確說「列鎖在 transaction mode 可用」。
- 結論：安全選擇是 Session pooler（5432）。若要用 transaction pooler，需實測整合測試中的併發案例（重疊、報到／取消／釋放互斥）。

### 5.4 Npgsql 搭配 pooler
來源：<https://www.npgsql.org/doc/compatibility.html>、<https://www.npgsql.org/doc/connection-string-parameters.html>（2026-11-06）
- Npgsql 文件只談 PgBouncer（沒提 Supavisor／Supabase pooler）：與 PgBouncer 可用，有若干注意事項。
- 若保留 Npgsql 內建連線池並使用 transaction／statement mode pooler，須設 `No Reset On Close=true`（因為歸還時的 `DISCARD ALL` 重置在此模式無意義）；或設 `Pooling=false` 關閉內建池。
- `Max Auto Prepare` 預設 0（不自動 prepare），與 transaction mode 的限制相符；不要開啟它。
- `Maximum Pool Size` 預設 100：連 Supabase Free 的 pooler 時需留意連線上限（**Supabase 方案連線數上限本次未查**，未驗證）。
- Session pooler 行為接近 direct，不需上述特殊設定。

## 6. 後續建議（供 issue #38 參考，非決策）
1. 先在選定平台的免費／試用額度內部署一次，用 Session pooler 連線字串實測 `/demo/reset` 與一組併發整合案例。
2. 將 `docker-compose*.yml` 的 `postgres:18-alpine` 改為 17（需另開變更，本研究未改）。
3. 在 Forgejo Actions 的每日 reset 後加上簡單健康檢查，同時作為保持 Supabase 專案活躍的訊號。

## 7. 未驗證清單
- Fly.io：Dockerfile／.NET 部署頁、`[env]` 設定頁、對外 IPv6 能力、Managed Postgres 版本。
- Render：是否需綁卡才能建立 Free web service、付費方案單價、secrets 設定細節頁、對外 IPv6。
- Railway：Variables 設定方式、Trial 是否需卡（頁面有一句語境不明的「post-paid card」）、Limited Trial 對外網路限制對連 Supabase 的實際影響、對外 IPv6、Postgres 版本。
- Cloud Run：免費額度適用區域（定價頁抓不到）、閒置縮到 0 的時間、一般 env var 設定頁、對外 IPv6。
- Azure Container Apps：免費訂閱需求與信用卡、冷啟動實際秒數、單價、對外 IPv6、.NET data protection 對本專案的影響。
- Koyeb：免費 Service 是否仍可新建（FAQ 與定價頁矛盾）、Dockerfile／secrets 文件、對外 IPv6。
- 各平台託管 Postgres 的版本（除 Render 外）。
- Supabase：Postgres 15 EOL 日期、完整支援版本清單、各方案連線數上限、transaction pooler 對 `FOR SHARE`／`FOR UPDATE` 的明確保證。
- 自架：對外 HTTPS 方案與家用網路條件。

---

# 補充：使用者既有帳號候選

- 查閱日期：2026-11-06
- 範圍：使用者已有 Azure、Hetzner、Vultr、DigitalOcean 帳號；目標是放 `src/MeetingRoomSchedule.Api/Dockerfile`（.NET 10、API-only 公開 demo、連 Supabase Session pooler、需對外 HTTPS）。
- 證據規則同上：只引官方文件／定價頁／官方 API。取不到內文或只在搜尋摘要看到的，標「未驗證」。**單價一律取自官方 API／頁面，不是記憶。**
- 預算前提：使用者提供約 NT$2800 ≒ US$90（約 31 TWD/USD，**是使用者給的數字**）。台幣匯率**未驗證**：ECB 參考匯率不含 TWD，臺灣銀行頁面本次抓不到。歐元換算用 ECB 2026-11-05 的 EUR 1 = USD 1.1224（<https://www.ecb.europa.eu/stats/policy_and_exchange_rates/euro_reference_exchange_rates/html/eurofxref-graph-usd.en.html>，由搜尋結果摘要取得，頁面本身未直接抓取）。
- 月數估算一律以 30 天（2,592,000 秒）／730 小時計，不含稅、不含出站流量、不含 Log／Registry 費用。

## S1. 結論摘要

1. **Azure Container Apps（Consumption）最划算且最貼近「0.25 vCPU／0.5 GB」**：min replicas 0 時，只要每月「有跑起來的時間」不超過約 200 小時，就落在每訂閱免費額度內，月費約 US$0；min replicas 1 且大多閒置約 US$5.6／月（US$90 約撐 16 個月）；若全程視為 active 約 US$19.7／月（約 4.6 個月）。冷啟動秒數**官方沒有給數字**。
2. **Azure App Service 最小付費 SKU 是 B1（1 vCPU／1.75 GB）**，約 US$13.14／月（約 6.8 個月），沒有 0.25 vCPU 等級，也沒有 scale-to-zero；不建議，除非要「固定不冷啟動」且不在意多花錢。
3. **自管 VPS 最便宜的是 DigitalOcean Droplet US$4（512 MiB）**、Vultr US$5（1 GB，1 TB）、Hetzner CPX02 €6.49（≒US$7.28，不含 VAT；便宜的 CX／CAX 目前頁面標「unavailable」）。512 MiB 跑 .NET 10 偏緊，是我的判斷，未實測。
4. **IPv6 出口都沒有可靠的第一手保證**：Azure Container Apps 官方文件明說容器不支援 IPv6；其他平台文件未明說對外 IPv6 連線 → 一律用 Session pooler（IPv4）。
5. **Supabase 在 ap-southeast-1**；候選中離它最近的是 Hetzner SIN1／Vultr sgp／DO SGP1（皆在新加坡）；放歐美每個 DB 往返都跨洋，建立預約的交易有多次往返，延遲會被放大。

## S2. Supabase 專案區域（唯讀查詢）

來源：Supabase MCP `get_project`（唯讀，未寫入），2026-11-06。

| 項目 | 值 |
|---|---|
| 專案 | `changken's Project`，ref `xevpvjcyfultsegxmrdi` |
| region | `ap-southeast-1`（狀態 ACTIVE_HEALTHY） |
| Postgres | engine 17，`17.6.1.155` |

- `ap-southeast-1` 對應新加坡是 AWS 區域命名慣例；本次未查 Supabase 文件對照，標**未驗證（慣例）**。
- 延遲方向（不給數字）：
  - 新加坡機房（Hetzner SIN1、Vultr `sgp`、DigitalOcean SGP1）與 Supabase 同城或同區域，DB 往返最短。
  - 歐洲（Hetzner FSN1／NBG1／HEL1、Vultr `fra`／`ams`、DO FRA1／AMS3）與美國（Hetzner HIL1／ASH1、Vultr `sea`／`ewr`、DO NYC／SFO）都要跨洋；亞洲到歐美方向的 RTT 遠大於同區域。
  - 本專案建立／改期在**同一交易內**有多次 SQL（`FOR SHARE` 鎖 Room、釋放逾時 Booking、寫入），每次都是一次往返，跨洋延遲會乘上往返次數；使用者從台灣呼叫 API 時，也是「使用者→API→Supabase」兩段。**API 放新加坡通常整體最短**，實際請部署後自行量測。
  - Azure 的對應區域（例如 Southeast Asia）是否在新加坡，本次未查官方文件，**未驗證**。

## S3. Azure

### S3.1 Container Apps（Consumption）

**單價**（Azure Retail Prices API，USD，`serviceName eq 'Azure Container Apps'`；southeastasia 與 westeurope 的 vCPU／記憶體單價相同，請求單價不同）：
<https://prices.azure.com/api/retail/prices?currencyCode='USD'&$filter=serviceName eq 'Azure Container Apps' and armRegionName eq 'southeastasia'>（2026-11-06）

| 計費項 | southeastasia | westeurope |
|---|---|---|
| Standard vCPU Active | 0.000034 USD／秒 | 0.000034 |
| Standard vCPU Idle | 0.000004 USD／秒 | 0.000004 |
| Standard Memory Active | 0.000004 USD／GiB-秒 | 0.000004 |
| Standard Memory Idle | 0.000004 USD／GiB-秒 | 0.000004 |
| Standard Requests | 0.40 USD／百萬 | 0.56 |

- 官方定價頁（<https://azure.microsoft.com/en-us/pricing/details/container-apps/>）所有價格顯示為 `$-` 佔位符，只能確認免費額度；故單價改取 Retail Prices API。API 數字只到小數第 6 位，實際單價是否有更多位數**未驗證**。
- 免費額度與計費規則（每訂閱、每曆月）：前 180,000 vCPU-秒、360,000 GiB-秒、200 萬請求免費；縮到 0 不收資源費；idle 費率只在「min replicas > 0 且縮在最小值、無 HTTP 請求、CPU < 0.01 core、網路 < 1,000 bytes/秒」時適用；健康探測請求不計費。<https://learn.microsoft.com/en-us/azure/container-apps/billing>（文件 `ms.date` 2025-12-09，2026-11-06 查閱）
- API 清單另有 `Environment Management Hour` 0.1 USD／小時；billing 文件只說 Dedicated Plan Management 費用適用於私有端點、planned maintenance 等，**是否套用在純 Consumption 環境未驗證**。

**0.25 vCPU／0.5 GiB 月費估算**（30 天；以上表單價與免費額度由我計算）：

| 情境 | 計算 | 月費 | US$90 可撐 |
|---|---|---|---|
| min replicas 1，24×7 全程 **active** | vCPU：(648,000−180,000)×0.000034＝15.91；記憶體：(1,296,000−360,000)×0.000004＝3.74 | **≈US$19.7** | **≈4.6 個月** |
| min replicas 1，24×7 全程 **idle**（實際會有 active 時段，介於兩者之間） | vCPU：468,000×0.000004＝1.87；記憶體：3.74 | **≈US$5.6** | **≈16 個月** |
| min replicas 0（scale-to-zero），每月 active ≤ 約 200 小時 | 0.25 vCPU×720,000 秒＝180,000；0.5 GiB×720,000 秒＝360,000，剛好用完免費額度 | **≈US$0** | 不消耗額度 |
| min replicas 0，超出免費額度部分 | active 約 (0.25×0.000034＋0.5×0.000004)×3600＝US$0.0378／小時 | 約 US$0.04／超出小時 | — |

- 前提：免費額度是「每訂閱」，若同訂閱還有其他 Container Apps 會被共用。每日 `/demo/reset` 加上偶爾瀏覽，active 時數應遠低於 200 小時，**scale-to-zero 預估 US$0**；但每次喚醒後，官方預設冷卻 300 秒才縮回 0（<https://learn.microsoft.com/en-us/azure/container-apps/scale-app>，2026-11-06），每次喚醒至少算約 5 分鐘 active。
- 請求費：免費 200 萬請求，demo 流量遠低於此。
- 未計入：Container Registry（ACR 價格**未驗證**；可改用公開 registry 如 GHCR／Docker Hub，需自行確認）、Log Analytics 費用（**未驗證**）。

**冷啟動**
- 官方只說：縮到 0 後下一個請求會觸發冷啟動，含「拉映像、配置資源、啟動應用程式」，「冷啟動時間依應用程式而異」；**沒有給秒數**。建議縮小映像、讓應用早點監聽 port、必要時排程提前喚醒。<https://learn.microsoft.com/en-us/azure/container-apps/cold-start>（`ms.date` 2025-05-06，2026-11-06 查閱）
- 因此 .NET 10 的冷啟動秒數**未驗證**，須實測；min replicas 1 可避開。

**免費額度內容**：見上。Azure 免費帳戶：官方頁說 12 個月的「每月免費額度」、試用須在 30 天內升級為 pay-as-you-go 才保有；頁面**未列**標準帳戶的試用金額，也未點名 Container Apps／App Service。<https://azure.microsoft.com/en-us/pricing/free-services/>（2026-11-06）。使用者實際額度（NT$2800）以其帳戶為準。

### S3.2 App Service（Linux 容器）

- **最小付費 SKU：B1**（1 vCPU、1.75 GB RAM、10 GB 儲存；頁面同列 B2／B3、Premium v3 P0v3 = 1 vCPU／4 GB）。<https://azure.microsoft.com/en-us/pricing/details/app-service/linux/>（頁面價格為 `$-` 佔位，僅取規格，2026-11-06）
- **價格**（Retail Prices API，`Azure App Service Basic Plan - Linux`，southeastasia 與 westeurope 相同）：B1 **0.018 USD／小時**、B2 0.036、B3 0.071。<https://prices.azure.com/api/retail/prices?currencyCode='USD'&$filter=serviceName eq 'Azure App Service' and armRegionName eq 'southeastasia' and contains(productName,'Basic Plan - Linux') and priceType eq 'Consumption'>
  - 計算：0.018×730＝**≈US$13.14／月**；US$90 ≒ **6.8 個月**。
  - 沒有 0.25 vCPU／0.5 GB 等級可選；Basic 是常駐計費，沒有 scale-to-zero，所以「24×7」與「scale-to-zero」兩種情境在 Basic 上是同一個價。
- **Free F1**：Retail API 有 `Azure App Service Free Plan - Linux` F1，價格 0；定價頁說 F1 為共用運算、每日 60 CPU 分鐘、1 GB RAM／1 GB 儲存、無 SLA、不支援生產環境。**F1 Linux 能否跑自訂容器、Always On 是否可用、閒置冷啟動秒數：皆未驗證**。
- 容器：官方「Configure a Custom Container」頁確認 Linux 支援自訂映像、私有 registry、容器只能對 HTTP 暴露一個 port、預設假設 port 80，需設 `WEBSITES_PORT`（需與 Dockerfile 的 port 對齊）；App Service 在前端終止 TLS。<https://learn.microsoft.com/en-us/azure/app-service/configure-custom-container>（`ms.date` 2026-10-08，2026-11-06）
- 冷啟動：付費 SKU 常駐，官方文件沒有給冷啟動秒數，**未驗證**。

## S4. Hetzner／Vultr／DigitalOcean

### S4.1 比較表（能跑 Docker 的最低月費）

| 平台／方案 | 價格 | 規格 | 流量額度 | IPv4／IPv6 | 地區 |
|---|---|---|---|---|---|
| **Hetzner CPX02**（Regular Performance，最低可用） | **€6.49／月**（EU，不含 VAT，≒US$7.28）；Singapore €7.99 | 1 vCPU、1 GB、20 GB NVMe | EU 20 TB；Singapore **0.5 TB** | 頁面標「Price incl. IPv4」；Primary IPv6 免費 | EU（FSN1／NBG1／HEL1）、SIN1 |
| Hetzner CX23／CAX11（Cost-Optimized，€5.99／€6.49） | 2 vCPU、4 GB | 20 TB | 同上 | 頁面對所有方案標「currently unavailable」，**目前不可訂** | NBG1、HEL1 |
| **Vultr `vc2-1c-1gb`** | **US$5／月** | 1 vCPU、1 GB、25 GB | 1,024 GB | IPv4 是否含：**未驗證**（API 無此欄位；另有 `-v6` 的 IPv6-only 方案，推測此為 IPv4 方案） | 31 個地點含 `sgp`、`fra`、`ams`、`nrt` |
| Vultr `vc2-1c-0.5gb` | US$3.5 | 0.5 GB、10 GB | 512 GB | 同上 | 僅 `ewr` |
| Vultr `vc2-1c-0.5gb-v6` | US$2.5，**IPv6 only** | 0.5 GB | 512 GB | 只有 IPv6，外部 IPv4 客戶端無法連入，不適合公開 API | `ewr`、`atl` |
| Vultr `vc2-1c-0.5gb-free` | US$0 | 0.5 GB、10 GB | API 顯示 0 | 資格與條件**未驗證**（2023 年官方部落格稱 early access、需申請，規格與 API 不一致） | `sea`、`fra`、`mia` |
| **DigitalOcean Droplet（Basic）** | **US$4／月** | 1 vCPU、512 MiB、10 GiB | 500 GiB（出站；入站免費） | 預設含公開 IPv4；IPv6 需自行啟用（每台 16 個位址） | 16 個資料中心含 SGP1、FRA1、AMS3、LON1、NYC、SFO |
| DigitalOcean Droplet US$6 | US$6 | 1 vCPU、1 GiB、25 GiB | 1,000 GiB | 同上 | 同上 |
| **DigitalOcean App Platform** | **US$5／月**（`apps-s-1vcpu-0.5gb`） | 1 shared vCPU、512 MiB | 50 GiB，超出 US$0.02／GiB | PaaS，自帶 HTTPS；IPv6 **未驗證** | 13 個區域含 SGP、FRA、AMS |

- 來源（皆 2026-11-06 查閱）：
  - Hetzner 價格與規格：<https://www.hetzner.com/cloud/regular-performance>、<https://www.hetzner.com/cloud/cost-optimized>、<https://www.hetzner.com/cloud/>（「from」價格，不含 VAT；台灣客戶的 VAT 處理**未驗證**）。
  - Hetzner IPv4／IPv6 價格：<https://docs.hetzner.com/general/infrastructure-and-availability/ipv4-pricing/>（Primary IPv4 €0.50／月、Primary IPv6 免費）。方案頁說「Price incl. IPv4」，IP 定價頁另列 €0.50；**€6.49 是否已含 IPv4 以結帳頁為準，未驗證**。
  - Hetzner Primary IP：<https://docs.hetzner.com/cloud/servers/primary-ips/overview/>。
  - Vultr：<https://api.vultr.com/v2/plans?type=vc2&per_page=5>、<https://api.vultr.com/v2/regions?per_page=100>（官方公開 API；`www.vultr.com/pricing/` 回 403，**與定價頁一致性未驗證**）；舊免費方案部落格 <https://blogs.vultr.com/new-free-tier-plan>（2023-02-28）。
  - DigitalOcean Droplet：<https://www.digitalocean.com/pricing/droplets>；App Platform：<https://docs.digitalocean.com/products/app-platform/details/pricing/>、<https://www.digitalocean.com/pricing/app-platform>；區域：<https://docs.digitalocean.com/platform/regional-availability/>。
- App Platform 價格頁**沒有提到 scale-to-zero**（只說 jobs 按執行計費、共享 CPU 方案不支援自動擴縮）→ 視為常駐 US$5。
- 預算（不含稅、不含超量流量）：Hetzner CPX02 EU ≒US$7.28／月 → US$90 約 **12 個月**；Singapore €7.99 ≒US$8.97 → 約 **10 個月**；Vultr US$5 → **18 個月**；DO Droplet US$4 → **22 個月**；DO App Platform US$5 → **18 個月**。
- 流量超量單價：除 App Platform 外，Hetzner、Vultr、DO Droplet 本次**未查，未驗證**。Hetzner Singapore 僅 0.5 TB，demo 流量遠低於此，但要留意。

### S4.2 自管 VPS（Hetzner／Vultr／DO Droplet）要自己處理的事

以下是通用待辦清單，**本次未查證 Docker／Caddy／Linux 官方文件**，細節與指令皆未驗證：
- 安裝 Docker，拉映像執行（`docker run` 或 `docker compose`），設定重啟策略讓重開機後自動啟動。
- **對外 HTTPS**：需要網域與 DNS 指到伺服器 IP，再用反向代理（Caddy 為常見選擇，可自動申請／續期憑證）終止 TLS 並轉發到容器 port；需開放 80／443，容器 port 不對外。
- **防火牆**：用雲端防火牆或 `ufw` 只開 22／80／443；SSH 改金鑰登入、停用密碼。
- **部署方式**：Forgejo Actions 建置映像 → 推到 registry → VPS 上 pull 並重啟（SSH 部署腳本或 webhook）；registry 若用自架 Forgejo，VPS 必須連得到該 registry。
- **機敏設定**：連線字串、Supabase JWT 設定放 VPS 的 `.env`（權限限縮）或 compose secrets，不進映像。
- **OS 維護**：安全更新、磁碟與記憶體監控。本專案資料在 Supabase，VPS 可棄置重建，備份壓力小。
- 512 MiB 的 Droplet 對 .NET 10 偏緊，可能需要 swap（推論，未實測）；建議至少 1 GB（DO US$6／Vultr US$5／Hetzner CPX02）。
- 與 PaaS（Container Apps、App Platform）相比，VPS 要自己維運 OS、憑證與重啟；換來固定月費與不冷啟動。

## S5. 各平台對外 IPv6 出口（影響能否直連 Supabase direct connection）

Supabase direct connection 在 Free／Pro 預設為 IPv6-only（見 §5.1）；Session pooler 為 IPv4。

| 平台 | 對外 IPv6 出口 | 依據 |
|---|---|---|
| Azure Container Apps | **官方明說不支援**（"Azure Container Instances and Azure Container Apps don't support IPv6 communication for containers"）；此頁 `ms.date` 2024-10-16、`updated_at` 2026-07-27，之後是否改變**未驗證** | <https://learn.microsoft.com/en-us/azure/virtual-network/ip-services/ipv6-overview> |
| Azure App Service | **Outbound IPv6 為 public preview**，適用所有 SKU（Windows／Linux）；啟用方式在官方部落格，本次未讀 → 不押 preview，視為**未驗證可用** | <https://learn.microsoft.com/en-us/azure/app-service/overview-inbound-outbound-ips>（`ms.date` 2026-09-17）。同頁的 inbound IPv6 與出口無關 |
| Hetzner Cloud | Primary IPv6 免費；伺服器取得 /64 網段（來源為搜尋摘要，docs 頁面本次無法直接確認）。**對外連線是否可用：未驗證**（一般預期可，官方頁面未明說） | <https://docs.hetzner.com/general/infrastructure-and-availability/ipv4-pricing/>、<https://docs.hetzner.com/cloud/servers/primary-ips/overview/> |
| Vultr | 可為實例啟用 IPv6（Settings → IPv6，需從 Console 重啟）；**對外連線文件未明說，未驗證**（只在搜尋摘要看到） | <https://docs.vultr.com/products/compute/cloud-compute/networking/ipv6>（頁面未直接抓取） |
| DigitalOcean Droplet | IPv6 需手動啟用（預設只有 IPv4），啟用後每台 16 個位址；**對外連線文件未明說，未驗證** | <https://docs.digitalocean.com/products/networking/ipv6/> |
| DigitalOcean App Platform | **未驗證**（價格／文件頁未提） | — |

**結論**：沒有任何候選能以第一手文件確認「容器對外 IPv6 可連 Supabase direct」。本專案請用 **Session pooler（IPv4、5432）**。若選自管 VPS，可在機器上用 `curl -6` 實測 IPv6 出口再決定是否改走 direct；這是實測項目，不是文件保證。

## S6. 候選總表（非決策）

| 候選 | 預估月費 | US$90 可撐 | 冷啟動 | 維運負擔 | 離 Supabase |
|---|---|---|---|---|---|
| Azure Container Apps，min 0 | ≈US$0（active ≤ 約 200 小時／月） | 不消耗 | 有；秒數官方未給 | 低（PaaS，自帶 HTTPS） | 看區域（Southeast Asia 是否在新加坡未驗證） |
| Azure Container Apps，min 1 | ≈US$5.6（閒置）～19.7（全程 active） | 16 ～ 4.6 個月 | 無 | 低 | 同上 |
| Azure App Service B1 | ≈US$13.14 | ≈6.8 個月 | 常駐，無縮零 | 低 | 同上 |
| Hetzner CPX02 SIN1／EU | €7.99／€6.49 | ≈10／12 個月 | 無 | 高（自管） | SIN1 同區域；EU 跨洋 |
| Vultr `vc2-1c-1gb` sgp | US$5 | 18 個月 | 無 | 高 | sgp 同區域 |
| DO Droplet $6 SGP1 | US$6 | 15 個月 | 無 | 高 | SGP1 同區域 |
| DO App Platform SGP | US$5 | 18 個月 | 無縮零（頁面未提） | 低 | SGP 同區域 |

- 想用既有 Azure 額度又要低維運：Container Apps，先 min 0 實測 .NET 10 冷啟動，不夠好再改 min 1（月費仍遠低於 App Service B1）。
- 要固定不冷啟動且離 Supabase 近：DigitalOcean App Platform SGP（US$5，PaaS、自帶 HTTPS）比自管 VPS 省事；要最低價才選 VPS。
- 容器 port、Session pooler 連線字串，要與 Dockerfile 及平台設定（`WEBSITES_PORT`／Container Apps ingress target port）對齊。

## S7. 本補充章節的未驗證清單

- 台幣匯率（TWD/USD）：ECB 無 TWD、臺灣銀行頁面抓不到；NT$2800 ≒ US$90 為使用者給的數字。EUR/USD 1.1224 取自搜尋摘要，未直接抓頁面。
- Azure Container Apps：冷啟動秒數（官方未給）、Retail API 單價是否有第 7 位以後小數、`Environment Management Hour` 是否適用純 Consumption、ACR 與 Log Analytics 費用、Southeast Asia 是否即新加坡、標準免費帳戶的試用金額與期限（頁面未列）。
- Azure App Service：Free F1 Linux 能否跑自訂容器與 Always On／冷啟動、Basic 是否可啟用 Always On、冷啟動秒數、outbound IPv6 preview 的啟用細節與限制。
- Hetzner：€6.49 是否已含 IPv4、VAT 對台灣客戶、超量流量單價、對外 IPv6 連線是否可用、CX／CAX 何時恢復供貨。
- Vultr：官方定價頁抓不到（403）、$5 方案是否含 IPv4、免費方案資格與規格（API 與 2023 部落格不一致）、超量流量單價、對外 IPv6 連線。
- DigitalOcean：Droplet 超量流量單價、對外 IPv6 連線、App Platform 是否支援 IPv6、512 MiB 能否穩定跑 .NET 10（未實測）。
- 自管 VPS 的 Docker／Caddy／防火牆／部署指令：只列待辦，未查官方文件。
- Supabase region `ap-southeast-1` 對應新加坡的官方說明（採 AWS 命名慣例）。

---

# 補充：Oracle Always Free A1

- 查閱日期：2026-11-06
- 範圍：使用者已取得 Always Free 的 Ampere A1（1 OCPU／6 GB，ARM64）實例，打算跑 .NET 10 Docker 容器（API-only 公開 demo、連 Supabase Session pooler 5432），對外用 Cloudflare Tunnel（cloudflared，ARM64）。
- 證據規則同上：只引 docs.oracle.com／oracle.com 第一手頁面；.NET 映像架構改引 Microsoft 官方 `dotnet/dotnet-docker` 倉庫（使用者指定查 Microsoft 官方來源）。抓不到或只在搜尋摘要看到的標「未驗證」。**`oracle.com/cloud/free/faq/` 與 Oracle 部落格三次抓取皆回 403，故 FAQ 內容一律未驗證。**社群論壇（community.oracle.com）為使用者貼文，不當作證據。

## O1. 閒置回收（Idle Reclamation）

來源：<https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier_topic-Always_Free_Resources.htm>（「Idle Compute Instances」段，2026-11-06）

官方原文：「Idle Always Free compute instances may be reclaimed by Oracle. Oracle will deem virtual machine and bare metal compute instances as idle if, during a 7-day period, the following are true:」

| 指標 | 條件（需**同時**成立才算閒置） | 備註 |
|---|---|---|
| CPU | 95th percentile < 20% | 官方原文 |
| 網路 | utilization < 20% | 百分位未標示（只有 CPU 標 95th）→ 百分位**未驗證** |
| 記憶體 | utilization < 20% | 原文標註「applies to A1 shapes only」 |

- 觀察期間：7 天。
- 是否只適用 A1：**不是**。條件針對「VM 與 bare metal 的 Always Free 實例」；只有**記憶體**這一項只適用 A1。
- 對本專案的意義（我的推論，非官方說法）：三項需同時 < 20% 才算閒置，A1 1 OCPU／6 GB 的 .NET 容器記憶體用量通常遠低於 1.2 GB（20%），且 demo 流量低，**很可能被判定為閒置**。
- 升級 Pay As You Go 後是否仍適用：Always Free 資源頁**沒有**說明；同頁只說「Oracle doesn't charge for Always Free resources after you upgrade, and will only charge you for resource usage above the Always Free limits」，以及升級後「You will continue to have access to all of your cloud resources」（<https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier.htm>）。**升級後閒置回收是否仍適用：未驗證**（社群有說法，但 FAQ 抓不到，不採信）。
- 被回收前是否通知、通知期間：官方頁**未說明**，**未驗證**。
- 如何避免：官方頁**未列**避免方法，僅能從判定條件推論「讓三項指標任一項在 7 天內高於門檻」。具體做法（例如排程負載）官方沒有建議，**未驗證**；是否違反使用條款也**未驗證**，不建議自行製造假負載。

## O2. Always Free A1 資源上限

來源：同上 Always Free Resources 頁（2026-11-06）；試用結束行為：<https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier.htm>

| 項目 | 官方內容 |
|---|---|
| A1 配額 | 「first 1,500 OCPU hours and 9,000 GB hours per month for free」，Always Free 租戶等同 **2 OCPU、12 GB**，可彈性分配；可建 1 或 2 台 A1（共 2 OCPU）。使用者的 1 OCPU／6 GB 在額度內（6 GB／OCPU 是用 9,000÷1,500 推算） |
| 開機磁碟 | 每台**最小 47 GB**；同頁 Block Volume 段另寫預設 50 GB（頁面兩個數字不一致，以建立畫面為準） |
| 儲存總量 | Boot＋Block volume 合計 **200 GB**（home region）；備份共 5 份 |
| 每月對外流量 | **10 TB／月** outbound |
| 地區限制 | 可建於任何 AD，**除 South Korea North (Chuncheon)** |
| 容量不足 | 「out of host capacity」表示 home region 暫時缺 Always Free shape |

- 試用結束後：官方原文「After your trial ends, your account remains active. There is no interruption to the availability of the Always Free Resources you have provisioned.」前提：A1 總量不超過 2 OCPU／12 GB，否則「all existing OCI Ampere A1 Compute instances are disabled and then deleted after 30 days, unless you upgrade」。
- **帳號長期不活動**時 Always Free 資源是否保留：官方頁**未說明**，**未驗證**。（此頁唯一相關規則是 O1 的閒置回收。）

## O3. 預設網路

- **公開 IPv4**：官方說「You do not have to assign a public IPv4 address to every compute instance」；建立時於公開子網可勾選「Automatically assign public IPv4 address」或取消，「A VNIC considers a public IPv4 address optional」（<https://docs.oracle.com/en-us/iaas/Content/Compute/Tasks/launchinginstance.htm>）。**預設是否勾選：頁面未說明，未驗證**；請在 Console 實例的 VNIC 頁確認有無 Public IP。
- **IPv6**：可啟用。VCN 可建立時啟用，或對既有 IPv4-only VCN 啟用；子網也要啟用；啟用後**不能停用**。需公開子網＋GUA 位址；路由表需加 `::/0` → Internet Gateway；安全清單的 IPv6 規則要另外加。建立實例時要選已有 IPv6 prefix 的 VCN／子網才能在啟動時指派 IPv6（<https://docs.oracle.com/en-us/iaas/Content/Network/Concepts/ipv6.htm>）。
- **預設安全清單（VCN 層）**（<https://docs.oracle.com/en-us/iaas/Content/Network/Concepts/securitylists.htm>）：
  - 出站：「Stateful egress: Allow all traffic」→ 對 Supabase pooler 5432 **無 VCN 層限制**。
  - 入站：僅 TCP 22、ICMP type 3 code 4、ICMP type 3（VCN 內）；預設不允許 ping。
  - IPv6 預設清單：入站 TCP 22 與 ICMPv6 type 2；出站「allowing all IPv6 traffic is an option」（非必然預設）。
- **Cloudflare Tunnel 與入站**：cloudflared 為主動對外連線，不需開入站埠（此點為 Cloudflare 機制，**本次未查 Cloudflare 文件，未驗證**）。預設安全清單入站只有 22，與此做法不衝突。
- **作業系統層 iptables**：Oracle 官方文件抓到的頁面**沒有**說明 Oracle Linux／Ubuntu 映像預設 iptables／出站規則；Oracle 部落格（Ubuntu 網路說明）抓取 403，搜尋摘要稱 Ubuntu 映像主機層預設只放行 SSH 入站，**為二手摘要，未驗證**；出站是否受限**未驗證**。
- **連 Supabase Session pooler（5432）是否需額外設定**：VCN 層不需要（出站全開，且 pooler 為 IPv4，見 §5.1）；前提是實例有公開 IPv4，或子網有 NAT Gateway（NAT Gateway 的官方說明本次**未查，未驗證**）。OS 層出站規則**未驗證**，請部署後以 `nc -vz <pooler host> 5432` 實測。

## O4. Docker／容器在 Oracle Linux／Ubuntu ARM 上的官方建議

- **Oracle Linux**：官方 Podman 文件稱 Podman 可由 Oracle yum server／ULN 取得，需最新 UEK 或 RHCK 核心；OL8 用 `sudo dnf module install container-tools:ol8`，OL9／10 用 `sudo dnf install container-tools`；可裝 `podman-docker` 讓 `docker` 指令轉成 `podman`（<https://docs.oracle.com/en/operating-systems/oracle-linux/podman/install.html>，來源為搜尋摘要，頁面本身**未直接抓取**）。
- Oracle 的 Docker 使用者指南（Oracle Container Runtime for Docker）只涵蓋 **Oracle Linux 7（x86_64）**，並建議改用 Podman（<https://docs.oracle.com/en/operating-systems/oracle-linux/docker/OL-DOCKER.pdf>，同為搜尋摘要，**未直接抓取**）。**OL 8/9/10 ARM 上裝 Docker Engine 的官方做法：未驗證**（Oracle 文件找不到）。
- **Ubuntu ARM**：Oracle 文件**沒有**安裝 Docker 的建議，**未驗證**（Docker 官方安裝文件不在本次範圍）。
- Oracle 的多平台映像文件存在：<https://docs.oracle.com/en/learn/ol-build-multi-platform-images/>（僅確認標題，內容**未驗證**）。

## O5. .NET 10 映像是否有 linux/arm64

來源：Microsoft 官方 `dotnet/dotnet-docker` 倉庫 README（2026-11-06）：
<https://raw.githubusercontent.com/dotnet/dotnet-docker/main/README.aspnet.md>、<https://raw.githubusercontent.com/dotnet/dotnet-docker/main/README.sdk.md>

- `mcr.microsoft.com/dotnet/aspnet:10.0`：Linux arm64 清單中有 `10.0-noble-arm64v8`（Ubuntu 24.04，且 `10.0`、`10.0-noble`、`latest` 等多架構 tag 同列於此行）、`10.0-resolute-arm64v8`（Ubuntu 26.04）、`10.0-alpine3.24-arm64v8`；當時 patch 版為 10.0.14。
- `mcr.microsoft.com/dotnet/sdk:10.0`：Linux arm64 有 `10.0-noble-arm64v8`（10.0.403）、`10.0-resolute-arm64v8`、`10.0-alpine3.24-arm64v8`、`10.0-azurelinux3.0-arm64v8`，以及各自的 `-aot` 變體。
- 結論：兩者都提供 **linux/arm64**（tag 後綴為 `arm64v8`，不是 `arm64`）。`10.0` 作為多架構 tag 在 manifest 層是否自動選到 arm64：README 將 `10.0` 與 arm64v8 列在同一列，**manifest 實測未驗證**；MCR 標籤頁抓不到內文（未驗證）。實際用 `docker buildx imagetools inspect mcr.microsoft.com/dotnet/aspnet:10.0` 確認即可。
- 建置提醒：若在 x86 的 Forgejo runner 上建置要給 A1，需 `buildx --platform linux/arm64`（QEMU）或在 A1 上直接建置；此為通用 Docker 知識，**未於官方頁面驗證**。cloudflared 的 ARM64 映像／套件**未查，未驗證**。

## O6. 本補充章節的未驗證清單

- Oracle FAQ（403）：升級 Pay As You Go 後閒置回收是否仍適用、回收前是否通知與通知天數、避免方法、帳號長期不活動時 Always Free 資源是否保留。
- 閒置判定的網路與記憶體指標是否也是 95th percentile（官方只標 CPU）。
- 實例預設是否自動指派公開 IPv4（頁面只說可選）；NAT Gateway 的細節。
- 預設 IPv6 出站規則是否預設開啟（官方只說「是選項」）。
- Oracle Linux／Ubuntu 映像的 OS 層 iptables 預設（入站與出站）；Ubuntu 部落格抓取 403，僅有搜尋摘要。
- Docker Engine 在 OL 8/9/10 與 Ubuntu ARM 的官方安裝建議；Podman 兩頁只見搜尋摘要。
- `mcr.microsoft.com/dotnet/aspnet:10.0` manifest 實際是否含 arm64（README 列同一列，未實測）；MCR 標籤頁。
- Cloudflare Tunnel 的出站／入站需求與 cloudflared ARM64 支援（未查 Cloudflare 文件）。
- 47 GB 與 50 GB 開機磁碟預設值的差異（官方頁面自相不一致）。
