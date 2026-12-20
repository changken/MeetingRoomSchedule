# web：前端專屬規則

這份只放前端才需要的規則。共用的守則、詞彙、分工和 Core 不變條件在根目錄的 `AGENTS.md`，動手前先讀；兩邊衝突時以根目錄為準。

指令、環境變數和目錄結構見 `web/README.md`，這裡不重複。

## 先讀這些

- 根目錄 `GLOSSARY.md`：畫面文字用中文詞，識別字用英文詞，不用 _Avoid_ 裡的詞
- ADR 0004（含 2026-11 補充）：身分驗證和公開 demo 帳號的前提
- ADR 0007：行事曆採用 FullCalendar 的理由與限制

## 規則

- 畫面一律用繁體中文；時間一律用 Asia/Taipei 顯示和輸入
- 樣式用 Bootstrap 5.3（npm 的 `bootstrap`，只引入 CSS），對話框用 Bootstrap 的 Modal；不用 `bootstrap-vue-next` 或 Tailwind，也不自己另寫一套元件樣式。手機寬度不破版即可，不另外設計手機版
- 行事曆例外（ADR 0007）：週檢視可用 `@fullcalendar/*`、`@fullcalendar/bootstrap5` 主題和 `@fullcalendar/luxon3`，不另外覆寫它們的 CSS；時區、開放時間、時間格長度一律來自 `/booking-rules`
- 前端不含規則邏輯：規則參數和報到時窗由後端提供，前端不自己算、不寫死
- 規則相關的呈現方式（例如 409 要顯示什麼）由人決定，並由人實際操作驗證
- API 型別由 OpenAPI 文件產生（`pnpm gen:api`），不手寫；`src/api/schema.d.ts` 要跟著 commit
- 不改後端。發現端點缺東西（例如 OpenAPI 缺回應結構、列表拿不到需要的資料），先問，不自己加
- 被後端規則擋下時，直接顯示後端回的 `detail`，不自己改寫
- `VITE_*` 變數會被打進公開的 JS，只放公開值。demo 密碼和 key 放在 `web/.env.local`，不寫進 repo 的文件
- `src/demo/accounts.ts` 只放公開的 demo 帳號，不放專案擁有者自己的帳號

## 測試

- Vitest 加 Vue Test Utils；測試檔跟被測檔放在一起（`*.test.ts`），描述用中文講行為，例如 `未登入進主畫面會被導到登入頁`
- 完成的標準：`pnpm lint`、`pnpm build` 和 `pnpm test` 都通過。lint 規則見 `web/eslint.config.js`，違反時改程式，不用 `eslint-disable` 繞過
- 測試分層、驗收條件怎麼分、用 browser agent 操作時怎麼選時段，見 `docs/agents/web-testing.md`
- 這裡的測試不保證後端規則。重疊、併發這類規則由後端整合測試保證，前端只驗證畫面怎麼呈現後端的回應
