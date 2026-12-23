#!/usr/bin/env bash
set -euo pipefail

# browser agent 冒煙 PoC 啟動腳本（#95，含建立與取消）
# 使用本機既有的 claude 登入狀態（不傳 --bare），只開放安全的 Playwright MCP 瀏覽器工具。
# 結束後由外部 verify.mjs 檢查結構化結果並查詢後端 API 確認建立與取消。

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

# 防止誤用 Admin 示範帳號執行冒煙
if node -e 'const s = process.argv[1]; process.exit(/管理員|admin/i.test(s) ? 1 : 0)' "$DEMO_ACCOUNT"; then
  :
else
  echo "錯誤：SMOKE_DEMO_ACCOUNT 不可使用管理員（Admin）帳號：$DEMO_ACCOUNT" >&2
  exit 2
fi

# 非 dry-run 模式下，先確認 API 驗證所需的環境變數皆已設定，避免建立預約後才發現無法驗證
if [[ "$DRY_RUN" -eq 0 ]]; then
  MISSING_VARS=()
  [[ -n "${SMOKE_API_BASE_URL:-}" ]] || MISSING_VARS+=("SMOKE_API_BASE_URL")
  [[ -n "${SMOKE_EMPLOYEE_EMAIL:-}" ]] || MISSING_VARS+=("SMOKE_EMPLOYEE_EMAIL")
  [[ -n "${SMOKE_EMPLOYEE_PASSWORD:-}" ]] || MISSING_VARS+=("SMOKE_EMPLOYEE_PASSWORD")
  if [[ "${#MISSING_VARS[@]}" -gt 0 ]]; then
    echo "錯誤：非 dry-run 模式缺少必要的環境變數：${MISSING_VARS[*]}" >&2
    echo "提示：--dry-run 可在不設定憑證的情況下預覽產出的 prompt 與 mcp-config。" >&2
    exit 2
  fi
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
BOOKING_SUBJECT="[smoke] ${RUN_ID}"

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
  const [playbookPath, promptPath, runId, targetUrl, demoAccount, targetDate, bookingSubject, screenshotDir] = process.argv.slice(1);
  const template = fs.readFileSync(playbookPath, "utf8");
  const rendered = template
    .replaceAll("{{RUN_ID}}", runId)
    .replaceAll("{{TARGET_URL}}", targetUrl)
    .replaceAll("{{DEMO_ACCOUNT}}", demoAccount)
    .replaceAll("{{TARGET_DATE}}", targetDate)
    .replaceAll("{{BOOKING_SUBJECT}}", bookingSubject)
    .replaceAll("{{SCREENSHOT_DIR}}", screenshotDir);
  fs.writeFileSync(promptPath, rendered, "utf8");
' "$PLAYBOOK_PATH" "$PROMPT_PATH" "$RUN_ID" "$TARGET_URL" "$DEMO_ACCOUNT" "$TARGET_DATE" "$BOOKING_SUBJECT" "$SCREENSHOT_DIR_NATIVE"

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
echo "Subject:        $BOOKING_SUBJECT"
if [[ -n "${SMOKE_API_BASE_URL:-}" ]]; then
  echo "API Base URL:   $SMOKE_API_BASE_URL"
fi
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

# 交由 verify.mjs 同時驗證結構化結果與後端 API（憑證僅透過環境變數讀取，不經命令列傳遞）
node "$SCRIPT_DIR_NATIVE/verify.mjs" \
  --raw-result "$RAW_RESULT_PATH" \
  --parsed-result "$PARSED_RESULT_PATH" \
  --stderr "$STDERR_PATH" \
  --screenshots-dir "$SCREENSHOT_DIR_NATIVE" \
  --subject "$BOOKING_SUBJECT" \
  --target-date "$TARGET_DATE"
