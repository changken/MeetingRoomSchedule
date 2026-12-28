# ADR 0007：前端週檢視採用 FullCalendar（Bootstrap 5 主題）

- 狀態：Accepted
- 日期：2026-12

## Context

「會議室時程（Room Schedule）」和「我的預約」要改用週行事曆呈現，讓員工能一次看到整週的時段佔用與自己的預約，並支援在會議室時程上拖拉空白時段帶入建立預約。

原本 `web/AGENTS.md` 規定只使用 Bootstrap 5.3（僅引入 CSS）、不另寫元件樣式；但 Bootstrap 5.3 本身沒有行事曆元件。若要實作週檢視，必須在既有規範與元件選型之間做明確取捨，並將這項例外記錄下來，避免後續維護者誤以為違反規範而重構或引入其他樣式框架。

## Decision

在 `web/` 採用 FullCalendar 作為週檢視行事曆元件：

- 安裝 `@fullcalendar/vue3` 以及 MIT 授權的核心外掛：`@fullcalendar/core`、`@fullcalendar/timegrid`、`@fullcalendar/daygrid`、`@fullcalendar/list`、`@fullcalendar/interaction`（不使用付費的 premium 外掛）。
- 使用 `@fullcalendar/bootstrap5` 主題外掛與既有 Bootstrap 5.3 視覺一致。
- 安裝 `luxon` 與 `@fullcalendar/luxon3`，搭配 `/booking-rules` 回傳的 `timeZone`（目前為 `Asia/Taipei`）顯示與解讀時間。若不裝時區外掛，FullCalendar 對命名時區會退化成 UTC 硬轉，導致非台北時區的瀏覽器顯示錯誤時間。
- 時間軸範圍（`openingTime`–`closingTime`）、隱藏日（依 `openDays`）、時間格長度（`slotMinutes`）與時區（`timeZone`）一律來自 `/booking-rules`，前端不寫死。
- 不額外覆寫 FullCalendar 自帶的 CSS。

## Considered Options

| 方案 | 不採用的原因 |
|---|---|
| 用 Bootstrap grid 自己刻週時間格 | 事件重疊排版、目前時間線、手機版呈現與時區換算都要自行維護，成本高且容易出錯 |
| 使用 vue-cal | Bootstrap 主題整合支援較弱 |
| 改用 Tailwind CSS | Tailwind 本身也沒有行事曆元件，最終仍需接 FullCalendar 等 JS 套件，且換框架等於重寫整個 `web/` |
| FullCalendar + `@fullcalendar/bootstrap5` + `@fullcalendar/luxon3`（採用） | 提供完整的週時間格、清單檢視、拖拉選取與時區外掛，核心外掛皆為 MIT 授權，與現有 Bootstrap 5.3 和 Vue 3 整合成本最低 |

## Consequences

**好處**
- 維持既有 Bootstrap 5.3 + Vue 3 架構，不需更換 CSS 框架。
- 內建重疊排版、清單檢視（`listWeek`）、空白時段拖拉選取，並透過 `luxon3` 確保固定以 `Asia/Taipei` 顯示。
- 所有時間規則參數仍單一來自 `/booking-rules`，維持「前端不含規則邏輯」的原則。

**代價**
- 引入 FullCalendar 自帶的版面 CSS，成為 `web/AGENTS.md`「只用 Bootstrap 5.3」的唯一例外，且額外增加 `luxon` 等相依套件。
- 兩個主要畫面（會議室時程、我的預約）會綁定 FullCalendar 的 API 與資料結構，未來若要更換套件需重寫這兩個畫面。
- 拖拉既有 Booking 改期牽涉失敗回彈與 409 呈現，決定見下方補充。

## 補充（2026-12）：拖拉既有 Booking 改期

規格見 issue #105。

- 會議室時程和我的預約的週檢視都能拖移、拉上下緣；只改時段，不換 Room、不改預計人數。可拖的條件跟「改期」按鈕相同（自己的、已預約、還沒開始），會議室時程上別人的 Booking 拖不動。
- 放開後先跳確認對話框，按確認才送出。改期一成功原時段就讓出，誤拖不一定拿得回來。
- 前端不擋重疊。後端拒絕時方塊立刻回原位並重新載入，對話框顯示後端的 `detail`；409 重疊再附上擋住的 Booking。
- 觸控裝置沿用 FullCalendar 的長按；清單模式不能拖。「改期」按鈕保留，跨週、換 Room、改人數和鍵盤操作走它。
