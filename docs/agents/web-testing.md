# 前端測試與驗收

動前端測試、寫前端 ticket 的驗收條件、或用 browser agent 實際操作畫面之前先讀。後端測試見 `docs/agents/testing.md`。

## 三層

| 層 | 工具 | 驗什麼 | 誰驗 |
|---|---|---|---|
| 邏輯與元件 | Vitest 加 Vue Test Utils | `canCheckIn` 這類判斷、表單驗證、畫面怎麼呈現後端的回應 | agent 自己跑，CI 跑 |
| mock E2E（CI） | Playwright，攔截 Supabase 與 API 請求並回固定資料 | 登入、找空房、建立預約成功、409 衝突呈現與保留表單、重試冪等與連按防重複 | CI 與 agent 跑 |
| 真實環境主流程（agent） | browser agent 對真實部署操作（見 `docs/research/e2e-and-browser-agent.md` 與 issue #93） | 部署後真實的 Supabase、API 與前端整條線是否暢通 | 人手動觸發，不擋合併 |
| 規則呈現與觀感 | 人 | 409 要顯示什麼、版面與文字 | 人，ticket 標 `ready-for-human` |

規則本身（重疊、併發、狀態互斥）由後端整合測試保證，前端只驗證呈現。

## 驗收條件分兩種

- **可自動驗證**：agent 跑完就算完成。
- **只能人驗證**：標 `ready-for-human`，不擋 PR 合併，由人之後並行驗。

依賴「現在」的畫面只能人驗：報到按鈕、過截止後顯示「預約已被釋放」。開放時間是 08:00 到 20:00（Asia/Taipei），這段之外沒有任何預約的報到時窗會涵蓋「現在」。

## 用 browser agent 操作時

預約的時段一律明確指定「明天 10:00 到 11:00」，不吃預設值。預設值是「現在」，半夜時落在開放時間之外。
