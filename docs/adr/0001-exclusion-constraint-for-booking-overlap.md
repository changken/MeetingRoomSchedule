# ADR 0001：用 PostgreSQL exclusion constraint 防止同一 Room 的 Booking 重疊

- 狀態：Accepted
- 日期：2026-10

## Context

「同一間 Room 的 Active Booking 不能重疊」是這個系統最核心的不變條件。
如果在應用層先查有沒有重疊、再寫入，併發時會失效：兩個交易同時查，都看不到對方，結果兩筆都寫入成功。
最早的骨架用 SQLite，模板預設用 PostgreSQL。

## Decision

在 `bookings` 上加 partial exclusion constraint，並啟用 `btree_gist` 擴充：

```sql
EXCLUDE USING gist (room_id WITH =, period WITH &&)
    WHERE (status IN ('confirmed', 'checked_in'))
```

- `period` 用 `tstzrange`，一律是半開區間 `[start, end)`，所以時段相接不算重疊
- Cancelled 和 Released 的 Booking 不在約束範圍內，會自動讓出時段
- 應用層捕捉 SqlState `23P01`，再查一次撞到的是哪一筆 Booking，回 409 並附上它的 Period、Subject 和 Organizer
- 建立 Booking 和改期都只靠這個約束擋重疊，不另外寫「先查再寫」的檢查

## Considered Options

| 方案 | 不採用的原因 |
|---|---|
| SQLite，在交易內先查再寫 | SQLite 一次只允許一個寫入者，所以不會重複預約；但部署要掛持久化磁碟，也不能水平擴展，「併發正確性」在作品集裡也比較沒有說服力 |
| PostgreSQL，用 `FOR UPDATE` 鎖住 Room 再查重疊 | 可以換到 MySQL，但每一條寫入路徑都要記得先鎖，正確性要靠人守 |

## Consequences

**好處**
- 併發安全由 DB 保證，handler 不需要為了防重疊另外上鎖（為了避免 deadlock 仍要鎖 Room，見 ADR 0003 補充）
- 規則集中在 schema，整合測試可以直接驗證約束確實存在

**代價**
- 被 PostgreSQL 綁住，而且需要 `btree_gist`（Supabase 要在 `extensions` schema 啟用，建專案時第一步就驗證）
- 撞到約束時 DB 只說「撞了」，要再查一次才能告訴使用者撞到哪一筆
- 單元測試用的 EF InMemory 不會執行這個約束，所以重疊相關的規則**只能用整合測試**（Testcontainers）驗證
