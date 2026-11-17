# Issue tracker：Forgejo（fj CLI）

這個 repo 的 issue 和 spec 放在自架 Forgejo（https://git.home.changken.net/changken/MeetingRoomSchedule）的 Issues，一律用 `fj` CLI 操作。
`fj` 會從 `git remote`（origin）推斷 repo；需要時用 `-r changken/MeetingRoomSchedule` 指定。

## 慣例

- **建立 issue**：`fj issue create "<標題>" --body-file <檔案>`。多行內容先寫到暫存檔再用 `--body-file`，不要用 `--body` 塞長字串，也不要省略（省略會開編輯器）
- **加標籤**：`fj issue create` 不能直接帶標籤，要建立後再加：`fj issue edit <n> labels --add <label>`；移除用 `--rm <label>`
- **讀 issue**：`fj issue view <n>`（標題和內容），留言用 `fj issue view <n> comments`
- **列出 issue**：`fj issue search [關鍵字] --labels <label> --state open|closed|all`
- **留言**：`fj issue comment <n> --body-file <檔案>`
- **關閉**：`fj issue close <n> --with-msg "<說明>"`
- **父子關係**：Forgejo 沒有 sub-issue。在子 issue 內文第一行寫 `Part of #<父 issue>`，並在父 issue 內文用 task list 列出子 issue
- **改 PR 的 base**：`fj pr edit` 沒有這個選項，只能在 Forgejo 網頁改。疊式 PR 逐層合併時，先在下一層分支做 `git merge -s ours origin/main` 再 push，才不會因 squash 而衝突
- **依賴**：`fj issue depend add <n> <被依賴的 issue...>`（n 要等那些 issue 完成才能開始）；用 `fj issue depend list <n>` 查詢

`fj` 沒有 JSON 輸出，需要結構化資料時直接讀 `fj issue view` 的文字。

## Pull requests 當作 triage 來源

**PRs as a request surface: no.**（如果這個 repo 要把外部 PR 當作功能需求，改成 `yes`；`/triage` 會讀這個設定。）

設成 `yes` 時，PR 也走同一套標籤和狀態，對應的指令是 `fj pr`。

## 當 skill 說「publish to the issue tracker」

建立一個 Forgejo issue。

## 當 skill 說「fetch the relevant ticket」

照上面的「讀 issue」讀取。

## Wayfinding operations

給 `/wayfinder` 用。**map** 是一個 issue，**child** 是它底下的 issue。

- **Map**：一個加上 `wayfinder:map` 標籤的 issue，內文是 Notes / Decisions-so-far / Fog
- **Child ticket**：內文第一行 `Part of #<map>`，並加進 map 內文的 task list。標籤是 `wayfinder:<type>`（`research`/`prototype`/`grilling`/`task`）
- **Blocking**：`fj issue depend add <child> <blocker...>`。所有 blocker 都關閉後，ticket 才算 unblocked
- **Frontier**：從 map 的 task list 找出還開著、沒有未關閉 blocker、也沒有 assignee 的 child，依 map 裡的順序取第一個
- **Claim**：`fj issue assign <n> changken`，這要是這個 session 的第一個寫入動作
- **Resolve**：`fj issue comment <n> --body-file <答案>`，接著 `fj issue close <n>`，再把重點和連結追加到 map 的 Decisions-so-far
