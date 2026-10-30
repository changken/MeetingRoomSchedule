# 研究：取消與改期並行時的行為（User Story 22）

- 日期：2026-10-30
- 性質：研究筆記，不改程式碼。`docs/` 底下原本沒有研究／筆記慣例，所以新建 `docs/research/`。
- User Story 22 的 issue 原文放在 Forgejo，repo 內查不到。本文以 repo 內的程式碼、測試、ADR、`docs/domain/examples.md` 為準。

## 結論先看

**推薦方案 A（維持現狀）**，並做三件事：改 spec 的說法、把測試的「兩個都 200」寫成明確允許的結果、補一條範例到 `examples.md`。
方案 B 要靠 client 帶版本（If-Match）才有效；只在 server 內部讀版本再寫，擋不到「改期先、取消後」。Client 帶版本又會讓使用者取消自己剛改期的預約時吃 409，也會打破 ADR 0005 對取消與改期「重送安全」的前提。
這些成本相對於「少一種可解釋的結果」不划算。詳見第 4 節。

---

## 1. 現況確認

### 1.1 取消（`CancelBooking.cs`）

- 先 `AsNoTracking` 查 Booking 做 404／403／400 檢查，不鎖列。見 `src/MeetingRoomSchedule.Api/Features/Bookings/CancelBooking.cs:47-66`。
- 開交易，先 `ReleaseOverdueAsync(booking.RoomId)`（ADR 0003），再做條件式 UPDATE，見 `CancelBooking.cs:68-81`：

  ```sql
  UPDATE meeting.bookings SET status='cancelled', ...
  WHERE id = {id} AND status = 'confirmed'
    AND {now} < lower(period) + 15min
  ```

- **WHERE 條件沒有帶 start 時間（原 Period）、也沒有版本欄位**。它只認 `id`、`status`、截止點。截止點用的是 DB 當下那一列的 `lower(period)`，不是 handler 先前讀到的值。
- 0 筆更新時，提交交易（保留釋放結果）、重新讀目前狀態，回 409（`CancelBooking.cs:83-91`；錯誤內容見 `Booking.cs:166-174`）。
- 回應用提交後重新讀的 Booking 組成（`CancelBooking.cs:86-108`），所以若改期已先完成，回應裡會是**改期後的 Period 和 Room**。
- 小細節：`ReleaseOverdueAsync` 用的是交易前讀到的 `booking.RoomId`。改期先完成時這是舊 Room，只是多釋放一次舊 Room 的逾時 Booking，無害，但嚴格說不是新 Room。

### 1.2 改期（`RescheduleBooking.cs`）

- 只有 Organizer 本人能改期（`RescheduleBooking.cs:69-73`）。以下行號皆為檔內行號。
- 交易內依序：`FOR SHARE` 鎖目標 Room 並檢查啟用、容量（`:78-97`）→ 釋放目標 Room 逾時 Booking（`:101`）→ 條件式 UPDATE（`:111-119`）：

  ```sql
  UPDATE meeting.bookings SET room_id=..., period=tstzrange(...), expected_attendees=...
  WHERE id = {id} AND status = 'confirmed' AND lower(period) > {now}
  ```

- **改期不鎖 Booking 那一列**，只鎖 Room。Booking 列的互斥完全靠 UPDATE 本身的列鎖。
- 0 筆更新時：必要時補釋放原 Room，再於同一交易內重讀狀態並提交（`:148-167`）。依狀態回 409（`:182-200`；錯誤見 `Booking.cs:185-189`）：
  - `Cancelled`、`Released` 回 `Bookings.CannotRescheduleInactive`，附 `currentStatus`
  - `CheckedIn` 回 `CannotRescheduleCheckedIn`
  - `Confirmed`（已開始）回 `CannotRescheduleStarted`

### 1.3 兩種先後順序的實際行為

依據是 PostgreSQL 的 READ COMMITTED 規則：後到的 UPDATE 會等先到的交易結束；先到者若提交，後到者對**更新後的列版本重新評估 WHERE**，符合才執行。見來源 [S1]、[S4]。專案內的報到也依賴同一個機制，見 `CheckInBooking.cs:51-52` 的註解。

| 順序 | 結果 | 依據 |
|---|---|---|
| 改期先、取消後 | 改期 200；取消**也是 200**，最終狀態 Cancelled，Period／Room 是改期後的值，取消回應裡也是新值 | 取消的 WHERE 重新評估：`status` 仍是 confirmed，新的 `lower(period)` > now 所以還沒過截止點，命中 |
| 取消先、改期後 | 取消 200；改期 **409** `Bookings.CannotRescheduleInactive`，`currentStatus = cancelled`，Booking 維持原時段與原 Room | 改期的 WHERE 重新評估：`status` 已是 cancelled，0 筆；`DescribeRejectionAsync` 讀到 Cancelled |

**與假設的比對：兩者一致。** 補充兩點：

1. 取消**一定**回 200（只要沒過截止點）。因為改期要求 `lower(period) > now`，改期後的新 start 一定在未來，取消不會被改期擋住。
2. 取消先、改期後的 409 是 409 `Bookings.CannotRescheduleInactive`，不是 422。

現有測試 `tests/IntegrationTests/Bookings/RescheduleBookingTests.cs:369-411`（`同一筆預約同時取消與改期_互斥且不留下中間狀態`）**已經允許兩種結果**：取消一律斷言 200，改期是 409 或 200 皆可，並檢查不會出現混合狀態。所以方案 A 在測試層面幾乎不用改，只要把註解與 spec 的措辭對齊。

> 注意：測試是用 `Task.WhenAll` 同時送出，實際走哪一條路徑是不確定的。這是一個「兩種結果都合法」的斷言，不是穩定重現某一種順序。

---

## 2. 兩個方案

### 方案 A：維持現狀

取消與改期各是對同一列的條件式 UPDATE，由 PostgreSQL 列鎖排隊。後到者重新評估 WHERE。

**語意**：「取消永遠作用在它執行當下的那一筆 Booking。」改期先完成就取消新時段；取消先完成就拒絕改期。最終狀態永遠是 Cancelled，沒有中間狀態。

```mermaid
sequenceDiagram
    autonumber
    participant C as 取消請求
    participant R as 改期請求
    participant DB as bookings 列
    Note over C,DB: 順序 1：改期先、取消後
    R->>DB: UPDATE ... WHERE confirmed AND lower(period) > now
    DB-->>R: 1 筆，持有列鎖
    C->>DB: UPDATE ... WHERE confirmed AND now < lower+15min
    Note right of DB: 等改期交易結束
    R->>DB: COMMIT（新 Period、新 Room）
    DB-->>C: 重新評估 WHERE：命中，1 筆
    C-->>C: 200，Cancelled，Period 為改期後的值
    R-->>R: 200
```

```mermaid
sequenceDiagram
    autonumber
    participant C as 取消請求
    participant R as 改期請求
    participant DB as bookings 列
    Note over C,DB: 順序 2：取消先、改期後
    C->>DB: UPDATE ... SET status='cancelled'
    DB-->>C: 1 筆，持有列鎖
    R->>DB: UPDATE ... WHERE confirmed AND lower(period) > now
    Note right of DB: 等取消交易結束
    C->>DB: COMMIT
    DB-->>R: 重新評估 WHERE：status 已是 cancelled，0 筆
    R-->>R: 409 CannotRescheduleInactive（currentStatus=cancelled）
    C-->>C: 200
```

### 方案 B：樂觀鎖（版本欄位）

在 `bookings` 加版本欄位，寫入時 WHERE 帶版本。兩種做法要分開看：

- **B1：只在 server 內部使用**。Handler 讀到 Booking 的版本，隔一小段時間再用該版本寫。只擋得到「handler 的讀與寫之間」被改的情況。
- **B2：版本曝露給 client**。GET／回應帶 `version`（或 ETag），取消與改期帶 `If-Match`／`version`，WHERE 帶版本，不符就 409（HTTP 慣例的 If-Match 失敗是 412，專案若沿用 409 要在 spec 說明；此點未在本次取得的官方頁面中驗證）。

EF Core 的做法見 [S2]、[S3]：Npgsql 把 `uint` 屬性對應到 `xmin`（`[Timestamp]` 或 `.IsRowVersion()`），UPDATE 時 WHERE 加上原始值，0 筆就丟 `DbUpdateConcurrencyException`。**這套機制只作用於 `SaveChanges`。** 本專案的取消與改期都是 `ExecuteSqlAsync` 寫 raw SQL，不會自動帶 concurrency token，要手寫 `AND xmin = {version}`，而且 `xmin` 是 `xid` 型別，要轉型比較。這部分是我的推論，官方頁面沒有明講 raw SQL 的行為。

**只有 B2 才能達成「並行時只有一個 200」。** 原因：B1 中，若改期在取消讀取 Booking **之前**就已提交，取消讀到的是新版本，照樣成功，兩個都 200。B1 只是把競爭窗口從「整個請求」縮小成「讀到寫之間」，沒有改變結果集合。

以下時序圖是 B2：兩個請求都帶同一個舊版本 v1。

```mermaid
sequenceDiagram
    autonumber
    participant C as 取消（If-Match v1）
    participant R as 改期（If-Match v1）
    participant DB as bookings 列
    Note over C,DB: 順序 1：改期先、取消後
    R->>DB: UPDATE ... WHERE id AND xmin=v1 AND confirmed ...
    DB-->>R: 1 筆（xmin 變成 v2）
    C->>DB: UPDATE ... WHERE id AND xmin=v1 AND confirmed
    Note right of DB: 等待後重新評估：xmin 已是 v2
    DB-->>C: 0 筆
    C-->>C: 409（版本已變）
    R-->>R: 200
```

```mermaid
sequenceDiagram
    autonumber
    participant C as 取消（If-Match v1）
    participant R as 改期（If-Match v1）
    participant DB as bookings 列
    Note over C,DB: 順序 2：取消先、改期後
    C->>DB: UPDATE ... WHERE id AND xmin=v1 AND confirmed
    DB-->>C: 1 筆（xmin 變成 v2）
    R->>DB: UPDATE ... WHERE id AND xmin=v1 ...
    Note right of DB: 重新評估：xmin 已是 v2，status 也是 cancelled
    DB-->>R: 0 筆
    R-->>R: 409（拒絕原因：版本已變，或 Booking 已取消）
    C-->>C: 200
```

---

## 3. 比較表

| 面向 | 方案 A：維持現狀 | 方案 B：樂觀鎖（B2，版本曝露給 client） |
|---|---|---|
| 使用者觀感與 API 語意 | 「取消」永遠成功（沒過截止點的話）；改期可能因取消先到而 409。兩個都 200 時，使用者看到取消回應裡是新時段，符合「我取消的是我現在看到的那筆」 | 並行時只有一個 200，另一個 409，語意最乾淨。但使用者在另一個分頁剛改期完，再按取消會拿到 409 要重新整理，反而變得更嚴格 |
| spec／文件改動量 | 小：改 US22 的說法，加一條 `examples.md` 範例（改期先、取消後兩個都 200）。ERD、API 契約都不變 | 大：ERD 加欄位、每個回應加 `version`、取消與改期的請求加 `If-Match`、`examples.md` 要重寫 5.x、6.x，GLOSSARY 可能要加詞 |
| ADR 0001（exclusion constraint） | 完全相容，改期仍是同一列的 UPDATE | 相容，版本檢查在 WHERE，exclusion 仍是最後防線；但 `xmin` 在 23P01 回滾後要重讀 |
| ADR 0003／報到、取消、釋放互斥與同一截止點 | 相容，完全沿用 `status='confirmed'` 加截止點；ADR 0003 的「列鎖排隊、重新評估 WHERE」就是這個機制 | 技術上相容，但多了一個「版本不符」的 409 來源，跟「過了截止點」的 409 要在回應上區分，否則使用者看不懂 |
| ADR 0005（重送安全） | 相容：取消與改期是條件式狀態轉換，重送不會重複效果 | **衝突**：改期成功後 client 重送同一請求，版本已變，會 409，不再能分辨「我自己的重送」與「別人改過」。ADR 0005 第 89 行「其他寫入端點本身就是條件式狀態轉換，重送也不會造成重複效果」的前提要改寫 |
| 實作複雜度 | 零 | 中高：EF migration 加欄位（`xmin` 不需要欄位，但要在 entity 加 `uint` 屬性並設 `.IsRowVersion()`）、兩個 handler 手寫 `xmin` 比對、endpoint 讀 If-Match、所有回傳 Booking 的查詢都要帶 version |
| 對其他寫入路徑 | 無影響 | 報到、釋放、改期都會讓 `xmin` 改變（任何 UPDATE 都會）。釋放排程把 Booking 改成 Released 也會讓使用者的 version 失效，client 要處理的 409 變多。要決定報到是否也要檢查版本，否則行為不一致 |
| 測試難度 | 低：現有測試已涵蓋；要穩定重現單一順序，可用兩條連線、`pg_advisory_lock` 或在測試裡先 `BEGIN; SELECT ... FOR UPDATE` 卡住列，再發另一個請求，最後放行 | 較高：除了並行測試，還要測「舊版本被拒」「版本不曝露給別人」等確定性案例（這部分反而容易，不需並行）。「只有一個 200」可以穩定斷言，比現在的兩種結果寬鬆斷言強 |
| 效能／鎖競爭 | 一次 UPDATE 排隊，列鎖持續到交易結束 [S4]，競爭窗口很短 | 同樣的列鎖，沒有額外成本。樂觀鎖本身不加鎖，但失敗要由 client 重試 [S3] |
| 作品集 demo 價值與風險 | 價值：展示「用 DB 列鎖加條件式 UPDATE 取得正確性，不靠額外機制」，與 ADR 0001／0003 風格一致。風險：面試官可能問「為什麼不用樂觀鎖」，要能回答 | 價值：展示樂觀鎖與 ETag，是常見考點。風險：多出的 API 表面要維護、Scalar 操作時要複製 version、容易讓 demo 者卡在 409；跟其他三條路徑的做法不一致 |

---

## 4. 建議與理由

**推薦方案 A。**

理由：

1. **問題本身不是資料正確性問題。** 兩個結果都沒有中間狀態，最終狀態一致（Cancelled），也不會出現重疊。兩個都 200 是「取消作用在改期後的 Booking」，語意能解釋。這是 spec 說法與測試期望的問題，不是機制缺陷。
2. **方案 B 要有效，必須是 B2。** B1 擋不到「改期先、取消後」，因為取消讀到的就是新版本。B2 需要曝露版本給 client，成本遍及 ERD、每個回應、所有寫入端點與範例。
3. **B2 會破壞既有設計的一致性。** 報到、取消、釋放現在靠同一套「條件式 UPDATE 加截止點」互斥；改期與取消獨獨加版本，行為會不對稱。ADR 0005 的重送安全前提也會被打破。
4. **現有測試已經是方案 A 的形狀。** 改動量是三行文件與一段註解。

具體要做的事（僅列出，本次不執行）：

- 把 US22 的敘述改成：「取消與改期並行時，結果取決於誰先取得列鎖。取消先：改期回 409（`CannotRescheduleInactive`）。改期先：兩者都回 200，Booking 最終是 Cancelled，時段為改期後的值。不會出現混合狀態。」
- `docs/domain/examples.md` 在 5 或 6 節加一條範例，寫明「兩個都 200」是合法結果。
- 測試註解（`RescheduleBookingTests.cs:371`、`:395`、`:407`）對齊上面說法。若想穩定重現兩種順序，各寫一個確定性測試：先在另一條連線 `BEGIN; UPDATE ...` 卡住列，再發兩個請求，依放行順序斷言。

**什麼情況下改選方案 B：**

- 產品要求「使用者在 UI 看到的版本若已被改過，就不能直接取消或改期」，也就是真的有人類編輯畫面與 stale 資料問題。
- 之後新增了「編輯 Subject、人數」這類**多欄位、非條件式**的 PATCH／PUT，那種更新是 read-modify-write，才真的需要樂觀鎖（也就是 [S3] 描述的 `SaveChanges` 情境）。到那時再為 Booking 加版本，順便套到取消與改期。
- 有第三方 client 會重放舊請求，需要伺服端判斷「這個請求是基於哪一版」。

---

## 5. 來源清單

專案內：

- `src/MeetingRoomSchedule.Api/Features/Bookings/CancelBooking.cs:47-108`
- `src/MeetingRoomSchedule.Api/Features/Bookings/RescheduleBooking.cs:69-73`、`:78-119`、`:148-200`（檔內行號）
- `src/MeetingRoomSchedule.Api/Features/Bookings/Booking.cs:37-41`（截止點）、`:166-174`（`CancelRejected`）、`:185-189`（`CannotRescheduleInactive`）
- `src/MeetingRoomSchedule.Api/Features/Bookings/CheckInBooking.cs:51-59`
- `src/MeetingRoomSchedule.Api/Features/Bookings/NoShowReleaser.cs:24-33`
- `tests/IntegrationTests/Bookings/RescheduleBookingTests.cs:369-411`
- `docs/adr/0001-exclusion-constraint-for-booking-overlap.md`（exclusion constraint 防重疊；本文對 PostgreSQL exclusion constraint 的說法僅依此 ADR，未另查官方頁面）
- `docs/adr/0003-no-show-release-sweeper-plus-release-before-write.md:15`、`:30`
- `docs/adr/0005-idempotency-replay-for-create-booking.md:89`
- `docs/domain/examples.md` 範例 5.6、6.1–6.7、7.3
- `AGENTS.md` 的 Core 不變條件（取消、報到、釋放、改期）

官方文件（2026-10-30 擷取）：

- [S1] PostgreSQL，Transaction Isolation，Read Committed：https://www.postgresql.org/docs/current/transaction-iso.html
  - 後到的 UPDATE 等先到的交易；先到者提交後，對更新後的列版本重新評估 WHERE，符合才繼續
  - 也提到可能看到不一致快照，只適合簡單條件
- [S2] Npgsql EF Core Provider，Concurrency Tokens：https://www.npgsql.org/efcore/modeling/concurrency.html
  - `uint` 屬性以 `[Timestamp]` 或 `.IsRowVersion()` 對應到 `xmin`
  - 序列化失敗與死結在 `SaveChanges` 內會轉成 `DbUpdateConcurrencyException`，明確呼叫 commit 不在轉換範圍
  - 頁面未提到 `UseXminAsConcurrencyToken`
- [S3] EF Core，Handling Concurrency Conflicts：https://learn.microsoft.com/en-us/ef/core/saving/concurrency
  - Concurrency token 加在 UPDATE 的 WHERE，0 筆影響就丟 `DbUpdateConcurrencyException`，應用程式要決定提示使用者或重試
  - 也說明 repeatable read（PostgreSQL 為序列化錯誤）可作為替代
- [S4] PostgreSQL，Explicit Locking，Row-Level Locks：https://www.postgresql.org/docs/current/explicit-locking.html
  - 一般 UPDATE 取得 `FOR NO KEY UPDATE`；列鎖只擋寫入者與加鎖者，不擋讀；列鎖到交易結束或回滾到 savepoint 才釋放

未驗證或屬推論的部分：

- EF Core／Npgsql 的 concurrency token 對 `ExecuteSqlAsync` raw SQL 不會自動生效（推論，官方頁面未明講）
- If-Match 失敗在 HTTP 慣例回 412（一般知識，未在本次取得的頁面查證）
- `xmin` 為 32 位元交易 id、在 wraparound 後可能重複，僅在長壽命列且極端情況下成為問題，本次未查證
