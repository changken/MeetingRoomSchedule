# ADR 0003：未報到釋放用背景排程，加上寫入前在同一個交易裡先釋放

- 狀態：Accepted
- 日期：2026-10

## Context

Booking 過了 Check-in Window（開始後 15 分鐘）還沒報到，要變成 Released、讓出 Period。
如果只靠背景排程，排程延遲或主機休眠（部署平台可能會縮到 0）時，應該釋放的 Booking 還是 Confirmed，會讓 exclusion constraint 繼續擋住合法的新預約。

## Decision

- **背景排程**：`BackgroundService` 每分鐘執行一次條件式 UPDATE，把 `status = 'confirmed'` 而且已經過了報到截止的 Booking 改成 `released`
- **寫入前先釋放**：建立和改期 Booking 時，在同一個交易裡、寫入之前，先對目標 Room 執行同一段釋放
- **報到和釋放互斥**：兩者都是 `WHERE status = 'confirmed'` 的條件式 UPDATE，判斷時間用同一個截止點（報到要 `now < 截止`，釋放要 `now >= 截止`）。同時發生時，靠列鎖排隊，只會有一個成功；報到失敗的那一方回 409
- 「現在」一律由 `IDateTimeProvider` 提供，不用 DB 的 `now()`，測試才能控制時間

## Consequences

**好處**
- 寫入一定正確，不受排程延遲或主機休眠影響
- 背景排程只是讓讀取（找空房、Room Schedule、我的預約）盡快反映現況

**代價**
- 讀取最多會落後大約 1 分鐘，例如剛過截止的 Booking 在找空房時還是被算成佔用
- 建立預約的交易裡出現釋放邏輯，**這是刻意的設計**，不要當成重複程式碼刪掉

## 補充（2026-10）

取消也加入同一個截止點的互斥：取消時跟建立、改期一樣先執行釋放，再做 `WHERE status = 'confirmed'` 而且「現在 < 截止」的條件式 UPDATE。過了截止、排程還沒跑的 Booking，取消的結果是 Released、回 409「預約已被釋放」，不是 Cancelled。見 `docs/domain/examples.md` 範例 5.6。

## 補充（2026-11）

停用 Room 也在同一個交易裡、判斷有沒有 Active Booking 之前，先對該 Room 執行同一段釋放。已過截止、排程還沒跑的 Booking 本來就該是 Released，不該擋住停用。停用不會寫入新的 Booking，所以這裡只是讓判斷基於正確的狀態。

## 補充（2026-12）

建立和改期鎖 Room 的方式由 `FOR SHARE` 改成 `FOR NO KEY UPDATE`，同一間 Room 的寫入彼此排隊；改期連原本的 Room 一起鎖（依 id 順序）。

原因：兩個交易同時寫入重疊時段時，exclusion constraint 會讓它們互等，PostgreSQL 中止其中一個（`40P01`），輸家收到 500 而不是 409。並行測試量到建立約 35%、改期約 18% 會發生。

防重疊仍然只靠 constraint（ADR 0001），這裡沒有先查再寫。之後有寫入路徑漏了鎖，最壞結果是 500，不會重複預約。沒採用「捕捉 `40P01` 後重試整個交易」，因為輸家每次要多等約 1 秒的 `deadlock_timeout`。

已知限制：改期的原 Room 是交易前讀的，同一筆 Booking 被並行改期時可能過期。Room 鎖本身一律依 id 順序取得，不會互等；要在 constraint 上互等，得有兩筆 Booking 同時讀到過期的原 Room、又剛好互換。沒有為此先鎖 Booking 列：先鎖 Booking 再鎖 Room，會和「持有 Room 鎖時釋放逾時 Booking」形成新的互等。
