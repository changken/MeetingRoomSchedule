# ADR 0005：建立 Booking 的冪等改成回傳原本那一筆，不沿用模板的 409

- 狀態：Accepted
- 日期：2026-10

## Context

模板的 `IdempotencyFilter` 用 HybridCache 記住 Idempotency-Key，同一個 key 第二次送來時直接回 409。
用在建立 Booking 上會有問題：用戶端第一次請求其實已經成功，只是沒收到回應；重試時拿到的 409，看起來跟「時段被別人預約走」是同一種錯誤，用戶端分不出來。
exclusion constraint 已經保證不會重複預約，所以冪等的用途不是防重複，而是讓重試的人**拿回自己的那筆 Booking**。

## Decision

- 建立 Booking 必須帶 `Idempotency-Key`
- key 存在 DB 的 `idempotency_keys` 表，以「Organizer + key」為唯一鍵，記錄對應的 Booking Id 和請求內容的雜湊；跟建立 Booking 寫在同一個交易裡
- 同一個 Organizer 用同一個 key 重試、內容也相同時，回傳原本那筆 Booking 和相同的狀態碼；key 相同但內容不同，回 422
- 其他寫入端點（取消、改期、報到）本身就是條件式狀態轉換，重送也不會造成重複效果，所以不要求帶 key

## Considered Options

| 方案 | 不採用的原因 |
|---|---|
| 沿用模板的 409 | 用戶端要自己去查「我的預約」才知道到底有沒有成功 |
| 把 key 和結果存在 HybridCache | 存在記憶體，主機重啟或縮到 0 之後就不見了，也沒辦法跟建立 Booking 放在同一個交易 |

## Consequences

- 多一張表；而且這部分跟模板分歧，模板的 `IdempotencyFilter` 不會用在建立 Booking 上
- 重試回應要能從 DB 重建，所以 Booking 的回應形狀要能由 Booking 本身組出來
