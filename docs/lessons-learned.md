# 踩雷與心得

這份記錄做這個專案時學到的事，分成兩部分：前半是做法，也就是一開始就該決定的事；後半是程式碼層級踩到的雷，以及現在用什麼擋住它們。

規則本身以 `AGENTS.md`、`docs/domain/examples.md` 和 ADR 為準，這裡只講來龍去脈。

## 做法

### 1. 先分清楚 core、support、generic domain，力氣花在 core 上

不是每塊程式都值得花一樣多的心力。

| 分類 | 這個專案 | 怎麼做 |
|---|---|---|
| Core | Booking 的寫入路徑：建立、取消、改期、報到、未報到釋放 | 人主導。AI 只寫測試骨架、列邊界案例、做 review |
| Support | Room Catalog 的 CRUD、查詢、seed、前端畫面 | 規則訂好之後交給 AI 寫 |
| Generic | 身分驗證 | 直接用 Supabase Auth，不自己做（[ADR 0004](adr/0004-supabase-auth-with-own-employees-table.md)） |

後面幾條，都是從「力氣要花在 core 上」推出來的。

### 2. 先選好軟體架構，不要讓 AI 從空地開始

AI 會模仿 codebase 現有的寫法。起點是空的，它就會每次用不同的方式寫；起點有明確的結構，它就會照著那個結構寫。

這個專案從 Vertical Slice Architecture 模板起步，一個 use case 一個檔，偏離模板的地方用 ADR 記錄。我用的是 Matt Pocock 的 agent skill（見參考資料），它能管好開發流程（grill、spec、ticket、TDD），但管不了架構分層；架構要自己先定。

起點也要維護。模板附的 agent skill 一直沒更新，裡面還是模板的命名和路徑，agent 照著做就會寫錯，後來整批刪掉。過時的指引比沒有指引更糟。

### 3. 第一個 PR 就把骨架跑通

第一份 spec 是 Walking skeleton：Supabase 身分、`employees` 表、`meeting` schema、整合測試基礎設施。第一個 PR 合併時，CI、Testcontainers 和部署就都跑通了，之後每個功能都在這條路上加東西。

骨架要早，但要最小：先跑通一條最簡單的路，不要一開始就把平台蓋完整（見第 5 條）。

### 4. Spec 是鷹架，用 TDD 推進，鷹架用完就拆

流程是：`stories.md` 寫使用情境 → `examples.md` 定規則範例 → spec → 先寫會失敗的整合測試 → 實作。

`stories.md` 是看了 Domain Storytelling（領域故事化）之後才開始試的：定規則之前，先把員工和管理員怎麼完成一件事講成故事，規則範例再從故事裡找出來。

- Spec 太大會塞爆 context，要拆小。一開始用的工具把 spec 和程式碼放在同一個 context，很快就塞爆；後來把 spec 和 ticket 放進 GitHub Issues，用 skill 在需要時才讀進來，順暢很多。
- Spec 用完就封存。「Spec 是鷹架」這個說法來自陳宜昌的分享（見參考資料）。規則的權威來源是 `examples.md` 和對應的整合測試，不是 spec：每個規則範例都有一個整合測試，實作改了，測試會說話；spec 不會。

粒度是試過兩個極端才收斂的。這個專案到目前為止有 11 份 spec、46 張 ticket、33 個合併的 PR：

| 時期 | 一個 PR 包含 | commit | 大小 | 結果 |
|---|---|---|---|---|
| 後端 | 2 份 spec、5～10 張 ticket（例如 #43 涵蓋 spec #3＋#4） | squash 成 1 個 | 1.5k～3.6k 行 | 太大，review 只能看整體，看不到每張 ticket 的取捨；squash 後也看不出過程 |
| 前端 | 1～3 張 ticket，同一份 spec 拆成好幾個 PR | 1～19 個 | 0.8k～3.9k 行 | 中間穿插了基礎設施和 CI/CD 的建置，前端的 PR 一直被卡住；拆成好幾個 PR 又容易疊在一起（見下面的程式碼踩雷） |

現在的做法：

| 層級 | 對應 | 判斷標準 |
|---|---|---|
| Spec | 1 份 spec ＝ 1 個 PR | 合併後是一個能部署、能 demo 的完整功能 |
| Ticket | 每份 spec 2～7 張，一張做一件事，彼此不重疊 | 能單獨驗收，最好對應 `examples.md` 的一組規則範例 |
| Commit | 一張 ticket 1～幾個 commit | 每個 commit 都能 build、測試會過。合併方式是取捨：要保留過程就用 merge commit，PR 小就 squash |

Ticket 不要拆太細：拆太細，agent 會把 token 花在更新 issue、改標籤這些流程上，也容易兩張 ticket 改到同一個檔案。PR 太大、review 不完時，就把 spec 拆成兩份，而不是把 ticket 拆成好幾個 PR。

分支策略是 GitHub Flow：只有一個可以部署的 `main`，PR 的 base 一律是 `main`。多個 session 或 subagent 並行時特別容易把 PR 疊在別的分支上，所以用 CI 擋，而不是靠記得。

### 5. 不要過度擴張基礎設施

一開始自建 k3s、Argo CD 和 GitOps 的部署鏈路，跑通了，但花了太多時間在叢集和網路排錯，偏離了核心。後來正式 Demo 改走 Cloudflare Workers、Azure Container Apps 和 Supabase，k3s 只保留為備用。

這段不算白做：代理後面要還原轉發標頭這類問題，就是在 k3s 上踩到的（見下面的程式碼踩雷）。重點是做過之後知道該停在哪裡。前端 MVP 的 PR 就是因為中途穿插基礎設施的建置而一直卡住。之後的規則是：spec 實作到一半，不改架構、不擴張基建；要改就另開 spec。

### 6. 能寫成確定性檢查的，就不要只寫成文件

寫給 agent 的規則就像貼在牆上的紙條，忙起來就會被忽略；lint、測試和 CI 才會每次都擋。

後端禁止直接讀系統時鐘的架構測試是一開始就有的；前端的 ESLint 護欄、CI 的 lint 步驟和 `pr-base` 檢查，則是看了 Grokbot 團隊的分享（見參考資料）之後才補上：把原本只寫在 `web/AGENTS.md` 和 `issue-tracker.md` 的規則，改成會擋的檢查。疊 PR 的事故（#87）在那之前就發生過，當時只寫成文件。

這個專案已經做成檢查的：

- 「現在」只有一個來源：後端用架構測試 `產品程式碼不直接讀系統時鐘_現在一律來自IDateTimeProvider` 擋住直接讀系統時鐘，前端用 ESLint 禁止 `new Date()` 和 `Date.now()`，只能從 `clock.ts` 取得
- 架構測試也規定 API 回應的時間欄位一律用 `DateTimeOffset`，不用 `DateTime`
- ESLint 禁止裸寫 `fetch`、用 `as` 強轉型別、引入 axios 和 `bootstrap-vue-next`
- CI 的 `pr-base` 擋掉 base 不是 `main` 的 PR
- NuGet 用 `--locked-mode`；pnpm 用 `packageManager` 固定版本，並設定套件冷卻期

原則是每修一個錯就問一次：能不能加一條檢查，讓它不會再發生？不能，才寫進 `AGENTS.md`。最後留在 `AGENTS.md` 的，應該只剩檢查不到的判斷（例如分工、什麼時候該停下來問），以及要先讀哪些文件。

### 7. 前端做到夠用就好，測試策略跟後端不一樣

這個專案的重心在後端和 AI agent 協作，前端的定位跟 support domain 一樣：做到夠用就好。

架構上曾經研究過 Feature-Sliced Design，但查下來它不是 Vue 3 的主流做法，所以沒有採用。前端照 Vue 3 常見的方式，依功能類型分資料夾（`views`、`components`、`stores`、`composables`、`lib`），而且**不含業務規則**：規則參數和報到時窗都由後端提供，規則由後端的整合測試保證，前端只負責呈現後端的回應。

測試的思路跟後端很不一樣。後端的每個 slice 都是「輸入 → 規則 → 輸出」，用 Testcontainers 寫整合測試就能驗；前端要驗的是畫面互動，最有價值的反而是走過整條流程的 E2E：

| 層 | 工具 | 狀態 |
|---|---|---|
| 單元 | Vitest，驗 `lib/`、`stores/`、`composables/` 裡的判斷 | 已導入，CI 會跑 |
| 元件互動 | Vitest 加 Vue Test Utils，驗畫面怎麼呈現後端的回應 | 已導入，CI 會跑 |
| 主流程 E2E | Playwright，後端全部 mock | 規劃中（#62） |
| 部署後冒煙 | LLM browser agent 對真實部署操作畫面並截圖 | PoC 規劃中（#94、#95），只當輔助，不當必過檢查 |

最有價值的 E2E 和 browser agent 都還沒做完，前端這塊目前著墨不多。

Browser agent 不打算當必過檢查，原因是成本、結果不穩定，以及 prompt injection 的風險：demo 的 Admin 帳號是公開的，任何人都能改 Room 名稱，agent 讀到的文字不可信（[研究筆記](research/e2e-and-browser-agent.md)）。

### 8. AI 時代更要補學科知識

這個專案最難的部分不在框架用法，而在資料庫和併發：exclusion constraint、`tstzrange` 的半開區間、`FOR SHARE` 和 `FOR UPDATE` 列鎖、交易裡的處理順序。AI 寫出來的併發程式就算有錯，不懂這些也看不出來，更不知道該怎麼驗證。

語法和函式庫用法常常變動，查得到也問得到；判斷對錯需要的學科知識，只能自己補。

### 9. 文件依用途分層，每層只有一個權威來源

文件不是越多越好，而是每份都要回答一個不同的問題：

| 層 | 文件 | 回答什麼 | 壽命 |
|---|---|---|---|
| 情境 | `docs/domain/stories.md` | 誰、怎麼完成一件事 | 長期 |
| 詞彙 | `GLOSSARY.md` | 程式和文件用哪個詞 | 長期 |
| 規則 | `docs/domain/examples.md` 加整合測試 | 規則是什麼（權威來源） | 長期 |
| 決策 | `docs/adr/` | 為什麼這樣做 | 長期，只新增不改寫 |
| 工作 | spec、ticket（GitHub Issues） | 這次要做什麼 | 用完就封存，是鷹架 |
| 證據 | PR | 做了什麼、怎麼驗證 | 留在歷史裡 |
| 給 agent | `AGENTS.md`、`docs/agents/` | 先讀什麼、怎麼做 | 長期，保持精簡 |
| 給人 | `README.md`、這份文件 | 故事與取捨 | 長期 |

兩個重點：

- **同一件事只寫在一層**，其他層用連結指過去。README 和 `AGENTS.md` 各寫一次同樣的事實，改了一邊，另一邊就過時；這次 README 寫錯的幾處就是這樣來的。
- **分清楚長期文件和鷹架**。spec 和 ticket 用完就封存，留下來的是規則、決策和測試。

這不是哪一個框架的固定做法，而是 spec-driven development 和 agent 上下文管理的社群實務；做法相近的公開例子見參考資料。

## 程式碼踩雷

「現在怎麼防」一欄：✅ 有確定性檢查擋住；⚠️ 只寫在文件裡；❌ 還沒擋。

| 踩雷 | 證據 | 現在怎麼防 |
|---|---|---|
| 只在應用層檢查重疊，併發下兩筆預約還是會撞在一起 | [ADR 0001](adr/0001-exclusion-constraint-for-booking-overlap.md) | ✅ DB 的 exclusion constraint，捕捉 23P01 回 409；重疊和併發寫成整合測試 |
| 停用 Room 時，被「其實早該釋放」的逾時預約擋住 | `5262d2a` | ✅ 停用前先釋放；`DeactivateRoomTests` 的 `已過報到截止點但還沒被排程釋放的Booking_不阻擋停用` |
| 停用 Room 的查詢 EF 翻譯不了，InMemory 的單元測試卻測不出來 | `0bff060` | ✅ 整合測試有涵蓋；⚠️ 「查詢的寫法也要有整合測試」還沒寫成規則 |
| 模板的冪等對重試回 409，用戶端分不出是「已經成功」還是「時段被搶走」 | [ADR 0005](adr/0005-idempotency-replay-for-create-booking.md) | ✅ 冪等鍵存在 DB、跟建立預約在同一個交易，重試回傳原本那一筆 |
| VSA 的嵌套 DTO 在 OpenAPI 全部撞成 `Request`、`Response` | [ADR 0006](adr/0006-openapi-schema-reference-ids-for-nested-slices.md) | ✅ 自訂 `CreateSchemaReferenceId` |
| 端點沒宣告回應型別，前端產生的型別缺了；204 之類沒有 body 的成功回應被當成失敗 | `db4631c`、`26516c8` | ⚠️ 前端的 `unwrap` 已修；前端用到的查詢端點和建立預約由 `OpenApiResponseSchemaTests` 驗回應結構，但「每個端點都要宣告 `.Produces<T>()`」還沒有涵蓋所有端點的架構測試 |
| 在代理後面，所有訪客的連線 IP 都是代理的位址，共用同一個限流額度 | `fb1a8c8` | ✅ 還原 `X-Forwarded-For`；`ClientIpRateLimitTests` |
| 在代理後面，應用程式以為請求是 HTTP，Scalar 被瀏覽器當成 mixed content 擋掉 | `6423c06` | ✅ 還原 `X-Forwarded-Proto`；`OpenApiServerUrlTests` |
| 限流排在驗證之後，沒帶 token 的請求不計入額度 | `cf36435` | ✅ `ClientIpRateLimitTests` 的 `沒帶token的請求也計入額度` |
| 同一個功能的 PR 疊在另一個 PR 上，下層先合併，上層的內容就沒有進 main | #87 的 base 是 `fix/web-review-followups`，同樣的內容後來重開成 #89 | ✅ CI 的 `pr-base` 擋掉 base 不是 `main` 的 PR |
| AI 寫的文件跟事實不符：README 寫錯斷言庫、把「部分端點」寫成「強制」、把仍在跑的 k3s 寫成已收斂 | #96 | ❌ 靠 review 抓到；之後考慮在 CI 檢查文件連結和指令 |

## 參考資料

有些做法是從下面的資料學來的：開發流程用的是 Matt Pocock 的 agent skill，`stories.md` 來自 Domain Storytelling，「Spec 是鷹架」來自陳宜昌的分享，前端的 ESLint 護欄、CI 的 lint 和 `pr-base` 檢查是看了 Grokbot 團隊的分享才加的。其他心得是做專案時摸索出來的，事後看到這兩場分享，講法大致相同，一併列出對照：

- Matt Pocock，[mattpocock/skills](https://github.com/mattpocock/skills)（MIT）
  - 第 2、4 條的開發流程：grill、寫 spec、拆 ticket、TDD，以及詞彙表和 ADR 的維護方式
- Stefan Hofer、Henning Schwentner，《Domain Storytelling: A Collaborative, Visual, and Agile Way to Build Domain-Driven Software》，Addison-Wesley，2021；方法介紹：<https://domainstorytelling.org/>
  - 第 4 條 `stories.md` 的做法出處
- 陳宜昌（YC），〈AI Coding 新時代的團隊開發：從一個人用 AI 到 AI Native 公司〉，HWDC 2026 Keynote，YouTube 頻道「YC不只加速器」：<https://www.youtube.com/watch?v=-B9WLMJAiZM>
  - 第 4 條「Spec 是鷹架」的概念出處
  - 也對應第 1、8 條：用詞彙表和 ADR 引導 agent、人負責決策與驗證
- SpaceXSI 的 Grokbot 團隊分享，收錄於 AI Engineer 的直播〈AIE CODE: Google DeepMind, Anthropic, SpaceXSI, TypeSafe, Lovable, Ramp, etc〉，1:00:00～1:18:40：<https://www.youtube.com/watch?v=ZZ19zhYnDKY&t=3600s>
  - 第 6 條前端 ESLint 護欄、CI 的 lint 和 `pr-base` 檢查的出處：用確定性檢查取代寫給 agent 的說明
  - 也對應第 2 條：AI 會放大 codebase 現有的寫法
  - 中文整理：Agent 煉金術士，〈SpaceX 主任工程師教你：讓 AI 少寫垃圾〉：<https://www.youtube.com/watch?v=OPAdcgNb4ts>

第 9 條的文件分層沒有單一出處，以下是做法相近的公開例子：

- [Percona-Lab/pmm-specs](https://github.com/Percona-Lab/pmm-specs) 的 `AGENTS.md`：每個 ticket 一個資料夾放 spec 和 ADR，spec 先經過 PR review 才開始實作，已接受的 ADR 不改寫，改用新的 ADR 取代
- [yibie/SPEC-AGENTS.md](https://github.com/yibie/SPEC-AGENTS.md)：把穩定的專案知識、會變動的任務狀態和 `docs/adr/` 分開，`AGENTS.md` 只當入口
