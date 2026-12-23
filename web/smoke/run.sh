#!/usr/bin/env bash
set -euo pipefail

# 唯讀 browser agent 冒煙 PoC 啟動腳本（#94）
# 使用本機既有的 claude 登入狀態（不傳 --bare），只開放安全的 Playwright MCP 瀏覽器工具。

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DRY_RUN=0

for arg in "$@"; do
  case "$arg" in
    --dry-run)
      DRY_RUN=1
      ;;
    *)
      echo "未知參數：$arg（僅支援 --dry-run）" >&2
      exit 2
      ;;
  esac
done

to_native_path() {
  if command -v cygpath >/dev/null 2>&1; then
    cygpath -m "$1"
  else
    printf '%s' "$1"
  fi
}

is_windows_shell() {
  case "$(uname -s)" in
    MINGW*|MSYS*|CYGWIN*) return 0 ;;
    *) return 1 ;;
  esac
}

TARGET_URL="${SMOKE_FRONTEND_URL:-https://meeting-room-web.pp24513.workers.dev}"
DEMO_ACCOUNT="${SMOKE_DEMO_ACCOUNT:-員工（Alice）}"

# 防止誤用 Admin 示範帳號執行唯讀冒煙
if node -e 'const s = process.argv[1]; process.exit(/管理員|admin/i.test(s) ? 1 : 0)' "$DEMO_ACCOUNT"; then
  :
else
  echo "錯誤：SMOKE_DEMO_ACCOUNT 不可使用管理員（Admin）帳號：$DEMO_ACCOUNT" >&2
  exit 2
fi

# 計算並驗證 Asia/Taipei 目標日期（預設為台北時間的明天，不讓 LLM 自行推算）
if [[ -n "${SMOKE_TARGET_DATE:-}" ]]; then
  TARGET_DATE="$(node -e '
    const input = process.argv[1];
    if (!/^\d{4}-\d{2}-\d{2}$/.test(input)) {
      console.error(`錯誤：SMOKE_TARGET_DATE 格式必須為 YYYY-MM-DD，收到：${input}`);
      process.exit(1);
    }
    const [y, m, d] = input.split("-").map(Number);
    const dt = new Date(Date.UTC(y, m - 1, d));
    if (dt.getUTCFullYear() !== y || dt.getUTCMonth() + 1 !== m || dt.getUTCDate() !== d) {
      console.error(`錯誤：SMOKE_TARGET_DATE 不是合法的日曆日期：${input}`);
      process.exit(1);
    }
    console.log(input);
  ' "$SMOKE_TARGET_DATE")"
else
  TARGET_DATE="$(node -e '
    const todayTaipei = new Intl.DateTimeFormat("en-CA", {
      timeZone: "Asia/Taipei",
      year: "numeric",
      month: "2-digit",
      day: "2-digit",
    }).format(new Date());
    const [y, m, d] = todayTaipei.split("-").map(Number);
    const tomorrow = new Date(Date.UTC(y, m - 1, d + 1));
    const yy = tomorrow.getUTCFullYear();
    const mm = String(tomorrow.getUTCMonth() + 1).padStart(2, "0");
    const dd = String(tomorrow.getUTCDate()).padStart(2, "0");
    console.log(`${yy}-${mm}-${dd}`);
  ')"
fi

RUN_ID="$(node -e '
  const crypto = require("crypto");
  const stamp = new Date().toISOString().replace(/[-:]/g, "").replace(/\.\d+Z$/, "Z");
  console.log(`${stamp}-${crypto.randomBytes(3).toString("hex")}`);
')"

RUN_DIR="$SCRIPT_DIR/output/$RUN_ID"
SCREENSHOT_DIR="$RUN_DIR/screenshots"
mkdir -p "$SCREENSHOT_DIR"

SCRIPT_DIR_NATIVE="$(to_native_path "$SCRIPT_DIR")"
RUN_DIR_NATIVE="$(to_native_path "$RUN_DIR")"
SCREENSHOT_DIR_NATIVE="$(to_native_path "$SCREENSHOT_DIR")"

PLAYBOOK_PATH="$SCRIPT_DIR_NATIVE/playbook.md"
PW_CONFIG_PATH="$SCRIPT_DIR_NATIVE/playwright-mcp.config.json"
SCHEMA_PATH="$SCRIPT_DIR_NATIVE/result.schema.json"
MCP_CONFIG_PATH="$RUN_DIR_NATIVE/mcp-config.json"
PROMPT_PATH="$RUN_DIR_NATIVE/prompt.md"
RAW_RESULT_PATH="$RUN_DIR_NATIVE/raw-result.json"
PARSED_RESULT_PATH="$RUN_DIR_NATIVE/result.json"
STDERR_PATH="$RUN_DIR_NATIVE/stderr.log"

USE_CMD_WRAPPER=0
if is_windows_shell; then
  USE_CMD_WRAPPER=1
fi

# 產生含絕對路徑的 mcp-config.json
node -e '
  const fs = require("fs");
  const [outPath, pwConfig, outDir, useCmd] = process.argv.slice(1);
  const pwArgs = [
    "-y",
    "@playwright/mcp@latest",
    "--headless",
    "--isolated",
    "--output-dir",
    outDir,
    "--config",
    pwConfig,
  ];
  const server = useCmd === "1"
    ? { command: "cmd", args: ["/c", "npx", ...pwArgs] }
    : { command: "npx", args: pwArgs };
  fs.writeFileSync(outPath, JSON.stringify({ mcpServers: { playwright: server } }, null, 2) + "\n", "utf8");
' "$MCP_CONFIG_PATH" "$PW_CONFIG_PATH" "$SCREENSHOT_DIR_NATIVE" "$USE_CMD_WRAPPER"

# 用 node 代入 playbook 佔位符（避免 sed 跳脫與特殊字元問題）
node -e '
  const fs = require("fs");
  const [playbookPath, promptPath, runId, targetUrl, demoAccount, targetDate, screenshotDir] = process.argv.slice(1);
  const template = fs.readFileSync(playbookPath, "utf8");
  const rendered = template
    .replaceAll("{{RUN_ID}}", runId)
    .replaceAll("{{TARGET_URL}}", targetUrl)
    .replaceAll("{{DEMO_ACCOUNT}}", demoAccount)
    .replaceAll("{{TARGET_DATE}}", targetDate)
    .replaceAll("{{SCREENSHOT_DIR}}", screenshotDir);
  fs.writeFileSync(promptPath, rendered, "utf8");
' "$PLAYBOOK_PATH" "$PROMPT_PATH" "$RUN_ID" "$TARGET_URL" "$DEMO_ACCOUNT" "$TARGET_DATE" "$SCREENSHOT_DIR_NATIVE"

SCHEMA_JSON="$(node -e '
  const fs = require("fs");
  console.log(JSON.stringify(JSON.parse(fs.readFileSync(process.argv[1], "utf8"))));
' "$SCHEMA_PATH")"

# 僅允許 @playwright/mcp@0.0.88 實測存在且安全的瀏覽器工具；
# 明確排除 browser_run_code_unsafe、browser_evaluate、browser_file_upload、browser_drop 等高風險工具。
ALLOWED_TOOLS="mcp__playwright__browser_navigate,mcp__playwright__browser_snapshot,mcp__playwright__browser_click,mcp__playwright__browser_type,mcp__playwright__browser_fill_form,mcp__playwright__browser_select_option,mcp__playwright__browser_wait_for,mcp__playwright__browser_take_screenshot,mcp__playwright__browser_press_key,mcp__playwright__browser_close"

echo "Run ID:         $RUN_ID"
echo "Target URL:     $TARGET_URL"
echo "Demo Account:   $DEMO_ACCOUNT"
echo "Target Date:    $TARGET_DATE (Asia/Taipei)"
echo "Screenshots:    $SCREENSHOT_DIR_NATIVE"
echo "Output Dir:     $RUN_DIR_NATIVE"

if [[ "$DRY_RUN" -eq 1 ]]; then
  echo "Dry run 完成：未呼叫 claude。"
  exit 0
fi

if ! command -v claude >/dev/null 2>&1; then
  echo "錯誤：找不到 claude CLI，請先安裝並完成登入。" >&2
  exit 1
fi

CLAUDE_ARGS=(
  -p
  --tools ""
  --strict-mcp-config
  --mcp-config "$MCP_CONFIG_PATH"
  --permission-mode dontAsk
  --disable-slash-commands
  --no-session-persistence
  --allowedTools "$ALLOWED_TOOLS"
  --output-format json
  --json-schema "$SCHEMA_JSON"
)

if [[ -n "${SMOKE_MAX_BUDGET_USD:-}" ]]; then
  CLAUDE_ARGS+=(--max-budget-usd "$SMOKE_MAX_BUDGET_USD")
fi

# 不使用 claude 結束碼判斷成敗（agent 認定步驟失敗時結束碼仍可能為 0）
claude "${CLAUDE_ARGS[@]}" < "$RUN_DIR/prompt.md" > "$RUN_DIR/raw-result.json" 2> "$RUN_DIR/stderr.log" || true

# 解析 raw-result.json（不依賴 jq）
node -e '
  const fs = require("fs");
  const [rawPath, parsedPath, stderrPath, screenshotsDir] = process.argv.slice(1);
  if (!fs.existsSync(rawPath)) {
    console.error("失敗：找不到 raw-result.json");
    process.exit(1);
  }
  const rawText = fs.readFileSync(rawPath, "utf8").trim();
  if (!rawText) {
    console.error("失敗：raw-result.json 為空");
    if (fs.existsSync(stderrPath)) {
      const err = fs.readFileSync(stderrPath, "utf8").trim();
      if (err) console.error("stderr:\n" + err);
    }
    process.exit(1);
  }
  let raw;
  try {
    raw = JSON.parse(rawText);
  } catch (e) {
    console.error("失敗：raw-result.json 不是合法 JSON：" + e.message);
    process.exit(1);
  }
  if (!raw || typeof raw.structured_output !== "object" || raw.structured_output === null) {
    console.error("失敗：raw-result.json 缺少 structured_output");
    if (typeof raw?.result === "string" && raw.result) console.error("result:\n" + raw.result);
    if (raw?.total_cost_usd !== undefined) console.error(`total_cost_usd: ${raw.total_cost_usd}`);
    process.exit(1);
  }
  const out = raw.structured_output;
  fs.writeFileSync(parsedPath, JSON.stringify(out, null, 2) + "\n", "utf8");

  const requiredSteps = ["login", "search_available_rooms"];
  const steps = Array.isArray(out.steps) ? out.steps : [];
  console.log("=== 冒煙結果 ===");
  console.log(`摘要：${out.summary ?? "(無)"}`);
  console.log(`可用會議室：${Array.isArray(out.availableRooms) && out.availableRooms.length > 0 ? out.availableRooms.join("、") : "(無)"}`);
  for (const name of requiredSteps) {
    const step = steps.find((s) => s && s.name === name);
    console.log(`- ${name}: ${step ? step.status : "missing"} — ${step ? step.detail : "未回報"}`);
  }
  console.log(`截圖目錄：${screenshotsDir}`);
  if (raw.total_cost_usd !== undefined) {
    console.log(`預估花費（total_cost_usd）：${raw.total_cost_usd}`);
  }

  const allPassed = requiredSteps.every((name) => {
    const step = steps.find((s) => s && s.name === name);
    return step && step.status === "pass";
  });
  if (!allPassed) {
    console.error("結果：未通過（至少一個必要步驟失敗或缺漏）");
    process.exit(1);
  }
  console.log("結果：通過（請仍由人目視檢查截圖）");
' "$RAW_RESULT_PATH" "$PARSED_RESULT_PATH" "$STDERR_PATH" "$SCREENSHOT_DIR_NATIVE"
