# 怎麼跑測試

整合測試用 Testcontainers 起 PostgreSQL，需要 Docker。開發機（Windows）沒有 Docker，要在 WSL 跑。

## 指令

```text
wsl -d Ubuntu-26.04 --exec bash -lc "cd '/mnt/d/repo/VerticalSlice專案/MeetingRoomSchedule' && export MSBUILDDISABLENODEREUSE=1 && dotnet test MeetingRoomSchedule.slnx --artifacts-path /tmp/art -p:UseSharedCompilation=false > /tmp/out.log 2>&1; grep -E '^(Passed|Failed)!' /tmp/out.log"
```

輸出會列出單元、架構、整合三個專案各自的 `Passed!`／`Failed!`。完成的標準見 `AGENTS.md`：`dotnet build` 沒有警告、`dotnet test` 全部通過。

## 三個容易踩的坑

- 輸出一定要導到檔案再讀，不要接管線。閒置的 MSBuild 節點會握住管線，讓指令等不到結束
- 不要在 `wsl` 指令裡用 `nohup ... &`，`wsl` 結束時背景行程會被收掉；要背景執行就用工具的 `run_in_background`
- `pkill -f` 會比對到自己那條 bash 指令而把自己殺掉

## 並行（鎖）測試的做法

先用另一個交易對該列 `FOR UPDATE`，依序送出兩個請求，輪詢 `pg_stat_activity` 確認都卡在鎖上，再放行。helper 在 `tests/IntegrationTests/Bookings/RescheduleBookingTests.cs`：`SendQueuedOnRowLockAsync`、`WaitForLockWaitersAsync`。

## PostgreSQL 版本

`IntegrationTestWebAppFactory` 寫死 `postgres:17`。AGENTS.md 要求它跟 Supabase 專案的主版本一致，但**這一點還沒對照過 Supabase 專案的實際版本**。確認後請更新這一節。
