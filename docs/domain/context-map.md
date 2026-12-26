# Context Map

詞彙以 [GLOSSARY.md](../../GLOSSARY.md) 為準。

## 分類

| Context | 類型 | 內容 | 做法 |
|---|---|---|---|
| **Booking** | Core | 建立、取消、改期、報到、未報到釋放；找空房、Room Schedule、我的預約 | 寫入路徑（建立、取消、改期、報到、釋放）由人主導；查詢由 AI 產生、人審 |
| **Room Catalog** | Supporting | Room、Equipment、停用與重新啟用 Room | CRUD，AI 產生 |
| **Identity** | Generic | Supabase Auth、`employees`、角色與 permission、登入代理 | 外部服務加上一層薄薄的整合（ADR 0004），AI 產生 |
| **Demo Operations** | Generic | seed（啟動時套用；Scalar 與自動 migration 只在 Development/Testing 環境開放）；訪客留下的資料由人手動清理 | AI 產生 |

## 關係

```mermaid
flowchart LR
    subgraph Generic
        I[Identity]
        D[Demo Operations]
    end
    subgraph Supporting
        R[Room Catalog]
    end
    subgraph Core
        B[Booking]
    end

    SUPA[Supabase Auth] -->|JWT / JWKS| I
    I -->|Organizer、角色| B
    I -->|Admin 權限| R
    R -->|是否停用、容量、設備| B
    B -->|有未來的 Active Booking 時禁止停用| R
    D -->|還原 seed| R
    D -->|還原 seed| B
```

## 交界處的規則

- Booking 讀取 Room 的停用狀態和容量時，要在同一個交易裡用 `FOR NO KEY UPDATE` 鎖住 Room；Room Catalog 停用 Room 或調整容量時，用 `FOR UPDATE`。這樣「停用」和「建立預約」同時發生時會排隊，不會出現停用的 Room 多出新預約。同一間 Room 的建立和改期也因此彼此排隊（ADR 0003 補充）
- Room Catalog 停用 Room 前，要問 Booking：這間 Room 還有沒有未來或進行中的 Active Booking？有的話就拒絕
- 問之前，先在同一個交易裡釋放該 Room 已逾時的 Booking（見 ADR 0003 補充），否則已過截止、只是排程還沒跑的 Booking 會誤擋停用

## MVP 實作方式

`web/` 的 Vue 前端不是一個 context：它只呼叫 API，不含規則邏輯，整個由 AI 產生。

單一 Web API、單一資料庫的 modular monolith。Context 用 `Features/<Area>/` 分開；模板的 `ArchitectureTests` 可以用來守住依賴方向。
