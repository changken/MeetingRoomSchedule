# ADR 0004：用 Supabase Auth 加 Supabase DB，員工和角色放在自己的 employees 表

- 狀態：Accepted
- 日期：2026-10

## Context

MVP 要部署成公開 demo，需要登入。模板內建了自己簽的 JWT、refresh token 輪替、註冊和 permission-based 授權；規劃時決定把身分驗證交給外部供應商，不在自己的系統裡管密碼和 token。
這是內部系統，「能登入」不等於「是員工」，員工要由組織事先登錄。

## Decision

- **供應商**：Supabase Auth，資料庫也一起放在 Supabase
- **驗證 token**：Supabase 專案改用非對稱簽章金鑰（ES256 或 RS256）；JwtBearer 指向 `https://<ref>.supabase.co/auth/v1` 的 OIDC discovery，`aud` 是 `authenticated`
- **帳號開通**：關閉公開註冊。員工帳號事先在 Supabase 建立，再 seed 到 `employees`
- **員工資料**：`employees` 存 email、顯示名稱、角色，以及 Supabase 的使用者 id（JWT 的 `sub`）。第一次帶 token 呼叫時，用 JWT 的 email 找到對應的員工並寫入 `sub`，之後一律用 `sub` 對應。不加 FK 指向 `auth.users`
- **授權**：token 驗證通過、但 `employees` 裡找不到的 Account，一律回 403。角色存在 `employees`，對應到模板的 permission 機制（實作 `PermissionProvider`），例如 Admin 才有 `rooms:manage`
- **登入**：API 提供 `POST /auth/login`，在伺服器端代為呼叫 Supabase 的帳密登入，只回傳 access token，方便在 Scalar 裡操作。不做 refresh，過期就重新登入
- **Data API**：資料表放在 `meeting` schema，並在 Supabase 專案設定裡關閉 Data API
- **移除模板功能**：模板的 Register、Login、Refresh、`TokenProvider`、`PasswordHasher`、`refresh_tokens` 表都會拿掉，在 walking skeleton 階段處理

## Considered Options

| 方案 | 不採用的原因 |
|---|---|
| 模板內建的 JWT + refresh | refresh 輪替已經寫好了，但密碼和 token 就要自己管；選擇把身分驗證交給外部供應商 |
| Neon Auth（Managed Better Auth） | token 只用 EdDSA（Ed25519），`Microsoft.IdentityModel` 8.23 不支援，要另外引入密碼學套件；效期只有 15 分鐘，也不支援自訂 claims |
| Supabase Auth + Neon DB | 兩個平台的優點都拿到，但要管兩個平台，Supabase 專案也還是可能因為活動太少被暫停 |

## Consequences

**好處**
- 不用自己管密碼雜湊和 token 簽發
- `employees` 不依賴供應商的 schema，整合測試可以自己簽 JWT、覆寫 JwtBearer 的驗證設定，不用連 Supabase

**代價**
- Supabase 免費專案如果 7 天內活動太少會被暫停，要手動恢復；應用程式只要在跑，`NoShowReleaseWorker` 每分鐘對資料庫的操作就會維持活動
- Supabase 依 IP 計算登入頻率限制，所有透過登入代理的訪客都會算在我們伺服器的 IP 上。demo 流量小，可以接受
- 要拆掉模板的身分功能，之後模板的更新就不能直接套用到這部分
- 如果資料表不小心放在 `public`、又沒開 RLS，任何拿到 anon key 的人都能直接讀寫；所以 `meeting` schema 和關閉 Data API 兩件事都要做

## 補充（2026-11）：Demo 登入代理的錯誤對應

`POST /auth/login` 只有帳密被 Supabase 拒絕時回 401；Supabase 連不上或回 5xx 時回 503。兩種情況都不轉傳 Supabase 的訊息。這樣訪客能分辨「密碼錯」和「服務暫時不可用」，也不會把 Supabase 的內部錯誤洩漏出去。

## 補充（2026-11）：前端登入與公開的 demo 帳號

這個專案是求職作品，訪客要能實際操作。領域規則照內部工具設計，demo 的開放程度照作品集的需要決定，兩者分開判斷。

加上 `web/` 前端之後，補上三件事：

- **登入**：前端只提供帳密登入，用 supabase-js，token 由它自動 refresh，anon key 會出現在前端。`POST /auth/login` 保留給 Scalar。不做 Google 登入：關閉註冊時，訪客用 Google 登入一定會被 Supabase 以 `signup_disabled` 擋下，只有專案擁有者自己用得到
- **帳號開通**：維持關閉公開註冊。`GET /me` 回 403 時，前端顯示拒絕頁，請訪客改用 demo 帳號。不提供申請成為 Employee 的流程
- **demo 帳號**：登入頁放一鍵登入的 demo 帳號，密碼公開，其中包含 Admin。這是刻意的選擇，讓訪客能操作 Admin 的功能

**代價**

- 任何訪客都有 Admin 權限，可以停用 Room、調整容量、刪除 Equipment、取消別人的 Booking。系統裡沒有真實資料，權限也出不了這個應用程式，但 demo 資料可能被弄亂，由人手動清理，不做自動重置
- anon key 公開之後，`meeting` schema 和關閉 Data API 這兩道防護不能少

## 補充（2026-11）：公開 demo 帳號的威脅模型

demo 帳號的密碼是公開的，包含 Admin。這一節寫清楚這個選擇擋住了什麼、沒擋什麼，以及什麼時候該改。

**公開的東西**：demo 帳號的密碼和 Supabase anon key。兩者本來就會出現在前端，不算機密。

**拿到之後能做什麼**

- 以 Employee 或 Admin 的身分操作這個應用程式：建立和取消 Booking、停用 Room、調整容量、刪除 Equipment
- 不能直接連資料庫。資料表在 `meeting` schema，Data API 是關的，anon key 讀寫不到
- 碰不到別的系統。專案裡沒有真實資料；service role key 和資料庫連線字串只放在伺服器，不進前端，也不進 repo

**最壞的情況**：demo 資料被改亂，或被灌進大量資料。影響只在這個 demo 本身，重新 seed 就能復原。

**目前不做的事**

匿名登入、Turnstile、IP 限速、自動重置，這些都做得到，但現在沒有人濫用，先做是把力氣花在配角上。核心要展示的是 Booking 的併發和狀態轉換，不是登入流程。

**如果要當成真的系統用，先換掉這幾項**

- demo 帳號改成匿名登入或邀請制，Admin 不再公開
- 登入代理加 Turnstile 和限速
- 補上自動重置，不再靠人手動清理
