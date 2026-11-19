# 手動初始化並複製 PostgreSQL 資料目錄

`docker-compose.yml` 使用 `postgres:17-alpine`。若要先在一次性容器中初始化 PostgreSQL，再把初始化後的 `PGDATA` 複製到專案的 `./.containers/db`，請在 WSL 的 Ubuntu-26.04 中切到專案根目錄執行：

```sh
mkdir -p ./.containers/db

docker run --rm \
  -e POSTGRES_DB=meetingroomschedule \
  -e POSTGRES_USER=postgres \
  -e POSTGRES_PASSWORD=postgres \
  -v "$(pwd)/.containers/db:/target" \
  --entrypoint sh \
  postgres:17-alpine \
  -c '
    docker-entrypoint.sh postgres &
    entrypoint_pid=$!

    until pg_isready -h 127.0.0.1 -U postgres -d meetingroomschedule; do
      sleep 1
    done

    gosu postgres pg_ctl -D "$PGDATA" -m fast -w stop
    wait "$entrypoint_pid" || true

    cp -a "$PGDATA"/. /target/
  '
```

容器會使用映像預設的 `PGDATA` 初始化資料庫，等待 PostgreSQL 可連線後，以 `postgres` 身分正常停止，再複製資料檔。`--rm` 會在指令結束後移除一次性容器。

注意事項：

- 請從 WSL 執行，不要在 PowerShell 執行 Docker bind mount 指令：PowerShell 的路徑轉換可能讓 bind path 不如預期。
- 資料目錄必須放在 WSL 的 Linux 檔案系統（ext4）中，例如 `~/MeetingRoomSchedule/.containers/db`。不要放在 `/mnt/c`、`/mnt/d` 等 Windows 磁碟掛載路徑；這些路徑的權限／所有權呈現可能是 `777`、`root` 等，無法正確保留 PostgreSQL 所需的檔案權限與所有權。
- 目標目錄應為空目錄。不要用此指令覆蓋正在使用中的 PostgreSQL 資料目錄。
- 啟動過程中 `pg_isready` 暫時輸出 `no response` 是正常的輪詢結果；初始化完成、正式伺服器啟動後應看到 `accepting connections`。
- `locale: not found`／`no usable system locales` 是 Alpine 映像可能出現的警告，不會阻止此處的初始化。
