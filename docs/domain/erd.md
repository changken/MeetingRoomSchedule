# ERD

> 這是設計稿，還沒有對應的 migration（目前程式碼仍是模板骨架）。
> 所有表都放在 `meeting` schema（ADR 0004）。EF 能表達的部分用 entity configuration；標註「raw SQL」的部分寫在 migration 的 `migrationBuilder.Sql()` 裡（ADR 0002）。

```mermaid
erDiagram
    employees ||--o{ bookings : "organizes"
    employees ||--o{ bookings : "cancels"
    employees ||--o{ idempotency_keys : "owns"
    rooms ||--o{ bookings : "hosts"
    rooms ||--o{ room_equipment : "has"
    equipment ||--o{ room_equipment : "installed in"
    bookings ||--o| idempotency_keys : "created by"

    employees {
        uuid id PK
        text email UK
        text display_name
        text role "employee | admin"
        uuid auth_user_id UK "Supabase sub，第一次登入才寫入"
        timestamptz created_at
    }
    rooms {
        uuid id PK
        text name UK
        int capacity "CHECK > 0"
        boolean is_active
        timestamptz created_at
        timestamptz updated_at
    }
    equipment {
        uuid id PK
        text code UK
        text name
    }
    room_equipment {
        uuid room_id PK,FK
        uuid equipment_id PK,FK
    }
    bookings {
        uuid id PK
        uuid room_id FK
        uuid organizer_id FK
        text subject
        int expected_attendees "CHECK > 0"
        tstzrange period "[start, end)"
        text status "confirmed | checked_in | cancelled | released"
        timestamptz created_at
        timestamptz checked_in_at
        timestamptz cancelled_at
        uuid cancelled_by FK
        text cancel_reason
        timestamptz released_at
    }
    idempotency_keys {
        uuid organizer_id PK,FK
        text idempotency_key PK
        text request_hash
        uuid booking_id FK
        timestamptz created_at
    }
```

## 約束

| 表 | 約束 | 理由 | 寫法 |
|---|---|---|---|
| — | `CREATE EXTENSION IF NOT EXISTS btree_gist`（Supabase 放在 `extensions` schema） | exclusion constraint 要比較 `uuid =` | raw SQL |
| bookings | `EXCLUDE USING gist (room_id WITH =, period WITH &&) WHERE (status IN ('confirmed','checked_in'))` | 同一 Room 的 Active Booking 不重疊（ADR 0001） | raw SQL |
| bookings | `CHECK (lower_inc(period) AND NOT upper_inc(period) AND NOT isempty(period))` | 一律是半開區間 | raw SQL |
| bookings | `CHECK (status IN (...))` | 只能是四種狀態 | EF |
| bookings | 狀態和時間戳要一致：`checked_in` 一定有 `checked_in_at`；`cancelled` 一定有 `cancelled_at` 和 `cancelled_by`；`released` 一定有 `released_at` | 避免出現半套的狀態轉換 | raw SQL |
| bookings | partial index `ON bookings (lower(period)) WHERE status = 'confirmed'` | 背景排程找逾時的 Booking（ADR 0003） | raw SQL |
| bookings | index `(organizer_id, lower(period))` | 查「我的預約」 | raw SQL |
| room_equipment | FK 指向 `equipment`，不加 cascade | 還有 Room 在用的設備不能刪，撞 FK 時回 409 | EF |
| rooms | 不提供刪除 | Room 只能停用；有 Booking 紀錄的 Room 本來就刪不掉 | 慣例 |
| employees | 不加 FK 指向 `auth.users` | 不依賴供應商的 schema（ADR 0004） | 慣例 |

這些規則只用約束和慣例表達，**沒有對應的 DB 欄位或 counter**：Capacity 和 Opening Hours 在 handler 裡驗證；Check-in Window 由 `lower(period)` 計算。

## Booking 狀態

```mermaid
stateDiagram-v2
    [*] --> Confirmed: 建立
    Confirmed --> Confirmed: 改期（還沒開始）
    Confirmed --> CheckedIn: 報到（在 Check-in Window 內）
    Confirmed --> Cancelled: 取消（Organizer 或 Admin，報到前）
    Confirmed --> Released: 未報到釋放（過了 Check-in Window）
    CheckedIn --> [*]
    Cancelled --> [*]
    Released --> [*]
```

- Checked-in、Cancelled、Released 都是終態，沒有 Completed 狀態：Checked-in 的 Booking 在 Period 結束後就算結束
- 會佔住 Period 的只有 Confirmed 和 Checked-in（也就是 Active Booking）
