# 規則範例（Given / When / Then）

> **草稿，等你審稿。** 這些規則都是規劃時一題一題定下來的，這份只是把它們寫成範例。
> 審的時候請特別找反例；規則語意以這份為準，每個範例之後都會變成一個整合測試。
> 詞彙以 [GLOSSARY.md](../../GLOSSARY.md) 為準。

## 共用前提

- 時區 Asia/Taipei。除非另外註明，「現在」都是 **2026-11-02（一）09:00**
- Room
  - 「小會議室 A」：容量 4，有白板
  - 「中會議室 B」：容量 8，有投影機、視訊設備
  - 「大會議廳 C」：容量 20，有投影機、視訊設備
- Employee：Alice、Bob、Carol 是員工，Dave 是 Admin
- 規則參數
  - Slot 15 分鐘；Period 長度 15 分鐘到 4 小時
  - Booking Horizon 30 天
  - Opening Hours 是平日 08:00–20:00
  - Check-in Window 是 `[開始前 10 分鐘, 開始後 15 分鐘)`

---

## 1. 建立 Booking：時間規則

### 1.1 正常建立
```
When  Alice 預約 B，11-03 10:00–11:00，主題「週會」，預計 6 人
Then  成功，Booking 狀態是 Confirmed
```

### 1.2 沒有對齊 Slot
```
When  Alice 預約 B，11-03 10:10–11:00
Then  拒絕（400），原因包含「開始和結束時間必須對齊 15 分鐘」
```

### 1.3 長度邊界
```
When  Alice 預約 B，11-03 10:00–14:00（剛好 4 小時）
Then  成功

When  Alice 預約 B，11-03 10:00–14:15（4 小時 15 分）
Then  拒絕（400），原因包含「最長 4 小時」
```

### 1.4 開始時間不能是過去或現在
```
Given 現在是 11-02 09:07
When  Alice 預約 B，11-02 09:00–10:00
Then  拒絕（400），原因包含「開始時間必須晚於現在」

When  Alice 預約 B，11-02 09:15–10:00
Then  成功
```

### 1.5 Booking Horizon 邊界
```
When  Alice 預約 B，12-02（三）08:45–09:30（開始時間比「現在 + 30 天」早 15 分鐘）
Then  成功

When  Alice 預約 B，12-02（三）09:00–09:30（開始時間剛好等於「現在 + 30 天」）
Then  拒絕（400），原因包含「只能預約 30 天內」
```

### 1.6 Opening Hours 邊界
```
When  Alice 預約 B，11-03 19:00–20:00
Then  成功（剛好在 20:00 結束）

When  Alice 預約 B，11-03 19:30–20:15
Then  拒絕（400），原因包含「超出開放時間 08:00–20:00」

When  Alice 預約 B，11-07（六）10:00–11:00
Then  拒絕（400），原因包含「週末不開放」
```

### 1.7 必填與人數
```
When  Alice 預約 B，主題空白
Then  拒絕（400）

When  Alice 預約 A（容量 4），預計 6 人
Then  拒絕（422），原因包含「預計人數 6 超過容量 4」
```

### 1.8 停用的 Room
```
Given A 已經被停用
When  Alice 預約 A，11-03 10:00–11:00
Then  拒絕（422），原因包含「會議室已停用」
```

---

## 2. 建立 Booking：不能重疊

### 2.1 與既有 Booking 重疊
```
Given Bob 已預約 B，11-03 10:00–11:00，主題「面試」
When  Alice 預約 B，11-03 10:30–11:30
Then  拒絕（409），回應附上衝突的 Booking：B 10:00–11:00「面試」，預約人 Bob
```

### 2.2 時段相接不算重疊
```
Given Bob 已預約 B，11-03 10:00–11:00
When  Alice 預約 B，11-03 11:00–12:00
Then  成功
```

### 2.3 不同 Room 不互相影響
```
Given Bob 已預約 B，11-03 10:00–11:00
When  Alice 預約 C，11-03 10:00–11:00
Then  成功
```

### 2.4 已取消、已釋放的不佔位
```
Given Bob 預約 B 11-03 10:00–11:00，後來取消了
When  Alice 預約 B，11-03 10:00–11:00
Then  成功
```

### 2.5 同一格兩人同時搶
```
Given B 11-03 10:00–11:00 是 Available
When  Alice 和 Bob 同時預約 B 11-03 10:00–11:00
Then  只有一人成功，另一人拒絕（409），回應附上搶到的那一筆
  And B 這個時段只有一筆 Active Booking
```

### 2.6 重試帶同一個 Idempotency-Key
```
Given Alice 帶 Idempotency-Key "k1" 預約 B 11-03 10:00–11:00，已經成功
When  Alice 帶 "k1" 送出完全相同的請求
Then  回傳原本那一筆 Booking，跟第一次的狀態碼相同
  And 不會多出第二筆，也不會收到「跟自己衝突」的 409

When  Alice 帶 "k1"，但改成預約 C
Then  拒絕（422），原因包含「Idempotency-Key 已用於不同的請求」

When  Bob 帶 "k1" 預約 C
Then  成功（key 是依 Organizer 區分的）
```

---

## 3. 找空房

### 3.1 依容量由小到大排序
```
Given 11-03 14:00–15:00 A、B、C 都 Available
When  搜尋 11-03 14:00–15:00，3 人
Then  依序回傳 A（4）、B（8）、C（20）
```

### 3.2 設備必須全部具備
```
When  搜尋 11-03 14:00–15:00，3 人，需要「投影機」和「視訊設備」
Then  依序回傳 B、C；A 沒有列出來
```

### 3.3 整段 Period 都要 Available
```
Given Bob 已預約 B，11-03 14:30–15:00
When  搜尋 11-03 14:00–15:00，3 人
Then  回傳 A、C；B 沒有列出來，也不會標註「部分可用」
```

### 3.4 停用的 Room 不列出
```
Given C 已經被停用
When  搜尋 11-03 14:00–15:00，10 人
Then  回傳空清單，不推薦其他時段
```

### 3.5 搜尋條件也套用時間規則
```
When  搜尋 11-07（六）10:00–11:00
Then  拒絕（400），原因跟 1.6 相同
```

### 3.6 釋放還沒跑的時候（已知、可接受的延遲）
```
Given Bob 預約 B 11-02 09:00–10:00，沒有報到；現在是 09:15:20，背景排程還沒執行
When  搜尋 11-02 09:30–10:00，3 人
Then  B 可能還沒列出來（讀取最多落後約 1 分鐘，見 ADR 0003）
```

---

## 4. Room Schedule 與我的預約

### 4.1 Room Schedule 只列 Active Booking
```
Given B 在 11-03 有：Bob 10:00–11:00「面試」（Confirmed）、Carol 13:00–14:00「讀書會」（已取消）
When  Alice 查看 B 在 11-03 的 Room Schedule
Then  只看到 10:00–11:00「面試」，預約人 Bob
```

### 4.2 我的預約包含所有狀態
```
Given Carol 有一筆已取消（Admin Dave 取消，原因「會議室維修」）和一筆 Released 的 Booking
When  Carol 查看我的預約
Then  兩筆都會列出，並顯示狀態；已取消的那筆附上取消者 Dave 和原因「會議室維修」
```

---

## 5. 取消

### 5.1 報到前隨時都能取消，包括寬限時間內
```
Given Alice 預約 B 11-02 09:00–10:00，還沒報到；現在是 09:05
When  Alice 取消
Then  成功，B 09:15 之後的時段馬上就能被預約
```

### 5.2 已報到的不能取消
```
Given Alice 預約 B 11-02 09:00–10:00，已報到
When  Alice 取消
Then  拒絕（409），原因包含「已報到的預約不能取消」
```

### 5.3 不能取消別人的
```
Given Bob 預約 B 11-03 10:00–11:00
When  Alice 取消這筆
Then  拒絕（403）
```

### 5.4 Admin 取消別人的，必須填原因
```
Given Bob 預約 B 11-03 10:00–11:00
When  Dave 取消這筆，沒有填原因
Then  拒絕（400）

When  Dave 取消這筆，原因「會議室維修」
Then  成功，Bob 在我的預約裡看得到取消者 Dave 和原因
```

### 5.5 已經不是 Confirmed 的不能取消
```
Given Alice 的 Booking 已經是 Released
When  Alice 取消
Then  拒絕（409），回應附上目前狀態 Released
```

### 5.6 過了報到截止、排程還沒釋放時取消
```
Given Alice 預約 B 11-02 09:00–10:00，沒有報到；現在是 09:15:20，背景排程還沒執行
When  Alice 取消
Then  拒絕（409）「預約已被釋放」，Booking 的狀態是 Released，不是 Cancelled
      （取消時跟寫入前一樣先執行未報到釋放；過了截止點就不能再取消）
```

---

## 6. 改期

### 6.1 正常改期，Booking 還是同一筆
```
Given Alice 預約 B 11-03 10:00–11:00，Id = X
When  Alice 改期成 C 11-03 14:00–15:30
Then  成功，Booking 的 Id 還是 X，B 10:00–11:00 被讓出來
```

### 6.2 改期撞到別人，原本的 Booking 不變
```
Given Alice 預約 B 11-03 10:00–11:00；Bob 預約 C 11-03 14:00–15:00
When  Alice 改期成 C 11-03 14:30–15:30
Then  拒絕（409），回應附上 Bob 的那一筆
  And Alice 原本的 B 10:00–11:00 仍然有效
```

### 6.3 改期到跟自己原本重疊的時段
```
Given Alice 預約 B 11-03 10:00–11:00
When  Alice 改期成 B 11-03 10:30–11:30
Then  成功（不算跟自己衝突）
```

### 6.4 已經開始的不能改期
```
Given Alice 預約 B 11-02 09:00–10:00，還沒報到；現在是 09:05
When  Alice 改期成 11-02 10:00–11:00
Then  拒絕（409），原因包含「已經開始的預約不能改期」
  And 她還是可以在 09:15 前報到，或直接取消（5.1）
```

### 6.5 已報到的不能延長
```
Given Alice 預約 B 11-02 09:00–10:00，已在 08:55 報到；現在 08:58，還沒開始
When  Alice 改期成 09:00–10:30
Then  拒絕（409），原因包含「已報到的預約不能改期」
```

### 6.6 容量調降後再改期
```
Given Alice 預約 B 11-05 10:00–11:00，預計 6 人；之後 Dave 把 B 的容量從 8 改成 4
Then  Alice 這筆 Booking 仍然有效（調整容量不影響既有的 Booking）

When  Alice 只改時間，改成 B 11-05 14:00–15:00，預計人數不變
Then  拒絕（422），原因包含「預計人數 6 超過容量 4」
```

### 6.7 不能改別人的
```
Given Bob 預約 B 11-03 10:00–11:00
When  Dave（Admin）改期這筆
Then  拒絕（403），Admin 只能取消別人的 Booking
```

### 6.8 取消和改期同時發生
```
Given Alice 預約 B 11-03 10:00–11:00，還沒開始
When  Alice 同時送出「取消」和「改期成 C 11-03 14:00–15:00」
Then  結果取決於誰先取得這一列的鎖，只會是其中一種，不會出現中間狀態：
        取消先完成 → 取消成功（200）；改期拒絕（409），回應附上目前狀態 cancelled，Booking 維持原時段 B 10:00–11:00
        改期先完成 → 改期成功（200）；取消也成功（200），Booking 最終是 Cancelled，時段是改期後的 C 14:00–15:00
  And 取消一定成功：改期後的新開始時間一定在未來，不會讓預約變成不可取消
  And 兩個都回 200 是合法結果：取消作用在它執行當下的那一筆，不需要版本比對
```

---

## 7. 報到

### 7.1 Check-in Window 邊界
```
Given Alice 預約 B 11-02 10:00–11:00
When  Alice 在 09:49 報到
Then  拒絕（409），原因包含「報到時間是 09:50–10:15」

When  Alice 在 09:50 報到
Then  成功，狀態變成 Checked-in

When  Alice 在 10:14:59 報到
Then  成功

When  Alice 在 10:15:00 報到
Then  拒絕（409），原因包含「已超過報到時間」
```

### 7.2 只有 Organizer 能報到
```
Given Alice 預約 B 11-02 10:00–11:00
When  Bob 在 10:00 替她報到
Then  拒絕（403）

When  Dave（Admin）在 10:00 替她報到
Then  拒絕（403）
```

### 7.3 報到和釋放同時發生
```
Given Alice 預約 B 11-02 10:00–11:00，還沒報到
When  10:14:59.9 Alice 報到，同時 10:15:00 背景排程開始釋放
Then  兩者只會有一個成功：
        報到先完成 → 狀態是 Checked-in，排程略過這筆
        釋放先完成 → 狀態是 Released，報到拒絕（409）「預約已被釋放」
  And 不會出現既 Checked-in 又 Released 的情況
```

---

## 8. 未報到釋放

### 8.1 過了 Check-in Window 就釋放
```
Given Bob 預約 B 11-02 10:00–11:00，沒有報到
When  背景排程在 10:15 之後執行
Then  Booking 變成 Released，B 10:15–11:00 變成 Available
```

### 8.2 寫入前先釋放，不必等排程
```
Given Bob 預約 B 11-02 10:00–11:00，沒有報到；現在 10:15:20，排程還沒跑
When  Carol 預約 B 11-02 10:30–11:00
Then  成功：同一個交易裡先把 Bob 的 Booking 釋放，再寫入 Carol 的
```

### 8.3 被釋放的不能恢復，遲到要重新預約（Alice 遲到）
```
Given Alice 預約 B 11-02 10:00–11:00，10:15 被釋放；現在 10:20，B 還空著
When  Alice 報到
Then  拒絕（409）「預約已被釋放」

When  Alice 預約 B 11-02 10:15–11:00
Then  拒絕（400）「開始時間必須晚於現在」

When  Alice 預約 B 11-02 10:30–11:00
Then  成功（最早只能從下一個時間格開始；不提供「立即使用」）
```

---

## 9. Room Catalog

### 9.1 還有未來或進行中的 Active Booking 時不能停用
```
Given B 有 Bob 11-03 10:00–11:00（Confirmed），以及 Carol 現在正在進行的 08:30–09:30（Checked-in）
When  Dave 停用 B
Then  拒絕（409），回應列出這兩筆 Booking
```

### 9.2 只有過去或不佔位的 Booking 時可以停用
```
Given B 只剩下昨天的 Booking，以及已取消、已釋放的 Booking
When  Dave 停用 B
Then  成功；之後 Dave 可以重新啟用 B
```

### 9.3 停用和建立預約同時發生
```
Given B 是啟用的，沒有任何未來的 Booking
When  Dave 停用 B，同時 Alice 預約 B 11-03 10:00–11:00
Then  只會有兩種結果之一：
        停用先完成 → Alice 拒絕（422）「會議室已停用」
        預約先完成 → Dave 拒絕（409），回應列出 Alice 的 Booking
  And 不會出現「B 已停用卻有一筆未來的 Active Booking」
```

### 9.4 只有 Admin 能維護 Room 和 Equipment
```
When  Alice 新增一間 Room
Then  拒絕（403）
```

### 9.5 還有 Room 在用的 Equipment 不能刪
```
Given B 有投影機
When  Dave 刪除投影機
Then  拒絕（409）
```

---

## 10. 身分

### 10.1 token 有效，但不是 Employee
```
Given 某個 Supabase Account 的 token 有效，但 employees 裡找不到對應的 email
When  呼叫任何需要登入的端點
Then  拒絕（403）
```

### 10.2 第一次登入時用 email 連結
```
Given employees 裡有 Alice 的 email，但還沒有對應的 Supabase 使用者 id
When  Alice 第一次帶 token 呼叫 API
Then  系統用 JWT 的 email 找到 Alice，記下她的 `sub`；之後一律用 `sub` 對應
```

### 10.3 Admin 才能用管理端點
```
When  Alice 停用 B
Then  拒絕（403）
```

---

## TODO（審稿時補）
- 跨日的 Period：例如 19:00 開始、隔天才結束。目前已經被 Opening Hours 擋掉，要不要明確寫成一條規則？
- 改期時把預計人數調高到超過新 Room 的容量（同 1.7，只是發生在改期）
