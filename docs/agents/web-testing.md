# 前端測試與驗收

動前端測試、寫前端 ticket 的驗收條件、或用 browser agent 實際操作畫面之前先讀。後端測試見 `docs/agents/testing.md`。

## 四層

| 層 | 工具 | 驗什麼 | 誰驗 |
|---|---|---|---|
| 邏輯與元件 | Vitest 加 Vue Test Utils | `canCheckIn` 這類判斷、表單驗證、畫面怎麼呈現後端的回應 | agent 自己跑，CI 跑 |
| mock E2E（CI） | Playwright，攔截 Supabase 與 API 請求並回固定資料 | 登入、找空房、建立預約成功、409 衝突呈現與保留表單、重試冪等與連按防重複、週檢視的滑鼠拖拉與主要操作 | CI 與 agent 跑 |
| 真實環境主流程（agent） | browser agent 對真實部署操作（見 `docs/research/e2e-and-browser-agent.md` 與 issue #93） | 部署後真實的 Supabase、API 與前端整條線是否暢通 | 人手動觸發，不擋合併 |
| 規則呈現與觀感 | 人 | 409 要顯示什麼、版面與文字 | 人，ticket 標 `ready-for-human` |

規則本身（重疊、併發、狀態互斥）由後端整合測試保證，前端只驗證呈現。

## 驗收條件分兩種

- **可自動驗證**：agent 跑完就算完成。
- **只能人驗證**：標 `ready-for-human`，不擋 PR 合併，由人之後並行驗。

依賴「現在」的畫面只能人驗：報到按鈕、過截止後顯示「預約已被釋放」。開放時間是 08:00 到 20:00（Asia/Taipei），這段之外沒有任何預約的報到時窗會涵蓋「現在」。

## 用 browser agent 操作時

預約的時段一律明確指定「明天 10:00 到 11:00」（Asia/Taipei），不吃預設值。預設值是「現在」，半夜時落在開放時間之外。執行步驟、環境變數、API 驗證與殘留預約清理見 `web/smoke/playbook.md`。

### 與人工驗證的界線

browser agent 驗的只是 **409 的機制**（有顯示後端回的 `detail`、表單內容保留）。**「409 要顯示什麼」仍由人決定**，並由人實際操作驗證（與根目錄 `AGENTS.md`、`web/AGENTS.md` 一致）。

### 為什麼 browser agent 不進 CI、何時重新評估

依據研究報告 [`docs/research/e2e-and-browser-agent.md`](../research/e2e-and-browser-agent.md) 與 issue #93，目前 browser agent 冒煙只由人在本機手動觸發，不放進 CI（不設排程、不加 `workflow_dispatch`、不當必過檢查），原因有三：

1. **每次執行成本**：Slack 實驗的參考值為每次 US$15–30（本專案流程較短，實際成本尚未量測）。
2. **穩定度非零**：agent 每次走的動作序列不一致，失敗率不為零，不適合拿來擋合併或製造誤報。
3. **安全風險**：放進 CI 需要暴露 LLM 憑證；同時公開 demo 允許訪客以 Admin 身分改寫頁面文字（ADR 0004），使頁面成為不可信的 prompt injection 入口。

**何時重新評估**：等本機手動跑過幾次、建立實際的單次成本與穩定度基準後；或評估將穩定的流程固化成確定性的 Playwright 測試（執行時不再需要 LLM）。
