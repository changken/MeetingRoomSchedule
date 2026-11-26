# 怎麼跑測試

整合測試用 Testcontainers 起 PostgreSQL，需要 Docker。開發機（Windows）用 [kiri](https://github.com/libracoder/kiri) 提供 Docker 引擎（取代吃記憶體的 Docker Desktop）：`docker context` 和 builder 都是 `kiri`，kiri Desktop 開機自動啟動，所以**直接在 Windows 跑**，不必進 WSL，也不必手動保活。

## 指令

```powershell
docker version --format '{{.Server.Version}}'   # 連不上就先確認 kiri Desktop 有在跑
dotnet test MeetingRoomSchedule.slnx --nologo
```

輸出是本機語系（繁中是 `已通過!`／`失敗!`），三個專案（單元、架構、整合）各一行。完成的標準見 `AGENTS.md`：`dotnet build` 沒有警告、`dotnet test` 全部通過。

## 備案：WSL 裡的 dockerd

kiri 不能用時，改用 WSL 發行版（`Ubuntu-26.04`）裡的 dockerd：`docker context use wsl2`（指向 `tcp://127.0.0.1:2375`）。發行版閒置會自己關，dockerd 跟著停，Testcontainers 會報 `Failed to connect to Docker endpoint`。

- 讓發行版保持開著：在背景執行 `wsl -d Ubuntu-26.04 --exec sleep 1800`（用工具的 `run_in_background`）
- 發行版啟動後 dockerd 還要約 10 秒才接受連線，先用 `docker version` 確認再跑測試

也可以直接在 WSL 裡跑：

```text
wsl -d Ubuntu-26.04 --exec bash -lc "cd '/mnt/d/repo/VerticalSlice專案/MeetingRoomSchedule' && export MSBUILDDISABLENODEREUSE=1 && dotnet test MeetingRoomSchedule.slnx -p:UseSharedCompilation=false > /tmp/out.log 2>&1; grep -E '^(Passed|Failed)!' /tmp/out.log"
```

- 不要加 `--artifacts-path`：`DateTimeRulesTests` 從編譯輸出目錄往上找 `*.slnx` 定位專案根目錄，輸出放到 `/tmp` 會找不到而失敗
- 輸出一定要導到檔案再讀，不要接管線。閒置的 MSBuild 節點會握住管線，讓指令等不到結束
- 不要在 `wsl` 指令裡用 `nohup ... &`，`wsl` 結束時背景行程會被收掉；要背景執行就用工具的 `run_in_background`
- `pkill -f` 會比對到自己那條 bash 指令而把自己殺掉

## 並行（鎖）測試的做法

先用另一個交易對該列 `FOR UPDATE`，依序送出兩個請求，輪詢 `pg_stat_activity` 確認都卡在鎖上，再放行。helper 在 `tests/IntegrationTests/Bookings/RescheduleBookingTests.cs`：`SendQueuedOnRowLockAsync`、`WaitForLockWaitersAsync`。

## PostgreSQL 版本

`IntegrationTestWebAppFactory` 寫死 `postgres:17`。Supabase 專案經 SQL 查詢確認是 17.6，主版本一致。Supabase 升大版時，要同步改這個 image tag。
