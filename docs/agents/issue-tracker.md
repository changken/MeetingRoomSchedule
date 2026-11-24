# Issue tracker：GitHub（gh CLI）

這個 repo 的 issue 和 spec 放在 GitHub（https://github.com/changken/MeetingRoomSchedule）的 Issues，一律用 `gh` CLI 操作。
`gh` 會從 `git remote`（origin）推斷 repo；需要時用 `-R changken/MeetingRoomSchedule` 指定。

## 慣例

- **建立 issue**：`gh issue create --title "<標題>" --body-file <檔案> --label <label>`。多行內容先寫到暫存檔再用 `--body-file`，不要用 `--body` 塞長字串
- **加標籤**：`gh issue edit <n> --add-label <label>`；移除用 `--remove-label <label>`
- **讀 issue**：`gh issue view <n>`，連留言一起讀用 `gh issue view <n> --comments`
- **列出 issue**：`gh issue list --search "<關鍵字>" --label <label> --state open|closed|all`
- **留言**：`gh issue comment <n> --body-file <檔案>`
- **關閉**：`gh issue close <n> --comment "<說明>"`
- **父子關係**：在子 issue 內文第一行寫 `Part of #<父 issue>`，並在父 issue 內文用 task list 列出子 issue
- **PR 的 base**：一律是 `main`，不疊 PR（疊在別的 PR 上時，下層先合併，上層的內容就不會進 main）。base 設錯用 `gh pr edit <n> --base main` 改回來
- **依賴**：在內文寫 `Blocked by #<n>`，一行一個
- **拆 ticket 前**：先確認這份 spec 依賴的 infra、CI/CD、測試設定已就緒。沒就緒的，小的放成最前面的 ticket 並用 `Blocked by` 標出；大的另開 spec 與 PR，先合進 main

需要結構化資料時用 `--json <欄位>`。

## Pull requests 當作 triage 來源

**PRs as a request surface: no.**（如果這個 repo 要把外部 PR 當作功能需求，改成 `yes`；`/triage` 會讀這個設定。）

設成 `yes` 時，PR 也走同一套標籤和狀態，對應的指令是 `gh pr`。

## 當 skill 說「publish to the issue tracker」

建立一個 GitHub issue。

## 當 skill 說「fetch the relevant ticket」

照上面的「讀 issue」讀取。

## Wayfinding operations

給 `/wayfinder` 用。**map** 是一個 issue，**child** 是它底下的 issue。

- **Map**：一個加上 `wayfinder:map` 標籤的 issue，內文是 Notes / Decisions-so-far / Fog
- **Child ticket**：內文第一行 `Part of #<map>`，並加進 map 內文的 task list。標籤是 `wayfinder:<type>`（`research`/`prototype`/`grilling`/`task`）
- **Blocking**：child 內文的 `Blocked by #<n>`。所有 blocker 都關閉後，ticket 才算 unblocked
- **Frontier**：從 map 的 task list 找出還開著、沒有未關閉 blocker、也沒有 assignee 的 child，依 map 裡的順序取第一個
- **Claim**：`gh issue edit <n> --add-assignee changken`，這要是這個 session 的第一個寫入動作
- **Resolve**：`gh issue comment <n> --body-file <答案>`，接著 `gh issue close <n>`，再把重點和連結追加到 map 的 Decisions-so-far
