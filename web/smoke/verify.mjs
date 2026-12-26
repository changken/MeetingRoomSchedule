import fs from 'node:fs'
import path from 'node:path'
import { pathToFileURL } from 'node:url'

export const REQUIRED_STEPS = [
  'login',
  'search_available_rooms',
  'create_booking',
  'room_schedule_week',
  'my_bookings_week',
  'cancel_booking',
]

export const REQUIRED_SCREENSHOTS = [
  '01-after-login.png',
  '02-available-rooms.png',
  '03-booking-created.png',
  '04-room-schedule-week.png',
  '05-my-bookings-week.png',
  '06-booking-cancelled.png',
]

const DEFAULT_PAGE_SIZE = 100
const MAX_PAGES = 20

/**
 * 檢查字串是否為合法的 YYYY-MM-DD 日曆日期（含閏年與月份天數檢查）。
 */
export function isValidCalendarDate(value) {
  if (typeof value !== 'string' || !/^\d{4}-\d{2}-\d{2}$/.test(value)) {
    return false
  }
  const [y, m, d] = value.split('-').map(Number)
  const cal = new Date(Date.UTC(y, m - 1, d))
  return cal.getUTCFullYear() === y && cal.getUTCMonth() + 1 === m && cal.getUTCDate() === d
}

/**
 * 計算指定 Asia/Taipei 日期 10:00–11:00 對應的 UTC epoch 毫秒區間。
 * Asia/Taipei 無日光節約時間，固定為 UTC+08:00（10:00–11:00 = 02:00Z–03:00Z）。
 */
export function expectedTaipeiPeriodUtcMs(targetDate) {
  if (!isValidCalendarDate(targetDate)) {
    throw new Error(`目標日期必須為合法的 YYYY-MM-DD 日曆日期，收到：${targetDate}`)
  }
  const startMs = Date.parse(`${targetDate}T02:00:00Z`)
  const endMs = Date.parse(`${targetDate}T03:00:00Z`)
  return { startMs, endMs }
}

/**
 * 將 raw-result.json 標記為 is_error 時的 terminal_reason 與 result 整理成單行錯誤訊息。
 */
function formatRawErrorMessage(rawResult) {
  const terminalReason = typeof rawResult?.terminal_reason === 'string'
    ? rawResult.terminal_reason.trim()
    : ''
  let rawDetail = typeof rawResult?.result === 'string'
    ? rawResult.result.replace(/\s+/g, ' ').trim()
    : ''
  if (rawDetail.length > 300) {
    rawDetail = `${rawDetail.slice(0, 300)}…`
  }

  let msg = 'raw-result.json 標記 is_error 為 true'
  if (terminalReason) {
    msg += `（terminal_reason=${terminalReason}）`
  }
  if (rawDetail) {
    msg += `：${rawDetail}`
  }
  return msg
}

/**
 * 檢查 claude -p 的 JSON 輸出是否包含完整的 structured_output、未標記錯誤、
 * 每個必要步驟各恰好出現一次且皆為 pass，並交叉核對 subject 與 targetDate。
 */
export function verifyStructuredOutput(rawResult, { expectedSubject, targetDate } = {}) {
  const errors = []
  if (rawResult?.is_error === true) {
    errors.push(formatRawErrorMessage(rawResult))
  }

  if (!rawResult || typeof rawResult.structured_output !== 'object' || rawResult.structured_output === null) {
    errors.push('raw-result.json 缺少 structured_output')
    return {
      ok: false,
      errors,
      structuredOutput: null,
      steps: [],
    }
  }

  const out = rawResult.structured_output
  if (expectedSubject !== undefined && out.bookingSubject !== expectedSubject) {
    errors.push(`structured_output.bookingSubject 不符：預期「${expectedSubject}」，收到「${out.bookingSubject ?? '(無)'}」`)
  }
  if (targetDate !== undefined && out.targetDate !== targetDate) {
    errors.push(`structured_output.targetDate 不符：預期「${targetDate}」，收到「${out.targetDate ?? '(無)'}」`)
  }

  const steps = Array.isArray(out.steps) ? out.steps : []
  const requiredSet = new Set(REQUIRED_STEPS)
  const grouped = new Map(REQUIRED_STEPS.map((name) => [name, []]))

  for (const step of steps) {
    if (!step || typeof step !== 'object' || typeof step.name !== 'string' || !requiredSet.has(step.name)) {
      errors.push(`出現未知或格式錯誤的步驟：${String(step?.name ?? '(無名稱)')}`)
      continue
    }
    grouped.get(step.name).push(step)
  }

  const stepResults = REQUIRED_STEPS.map((name) => {
    const matches = grouped.get(name)
    if (matches.length === 0) {
      errors.push(`缺少必要步驟：${name}`)
      return { name, status: 'missing', detail: '未回報' }
    }
    if (matches.length > 1) {
      errors.push(`步驟重複出現（${matches.length} 次）：${name}`)
    }
    for (const m of matches) {
      if (m.status !== 'pass') {
        errors.push(`步驟失敗：${name}（${m.status}）— ${m.detail ?? '無說明'}`)
      }
    }
    const representative = matches.find((m) => m.status !== 'pass') ?? matches[0]
    return {
      name,
      status: representative.status,
      detail: representative.detail ?? '',
      screenshot: representative.screenshot ?? '',
    }
  })

  return {
    ok: errors.length === 0,
    errors,
    structuredOutput: out,
    steps: stepResults,
  }
}

/**
 * 檢查預期截圖檔案是否存在且非空。
 */
export function verifyScreenshots(screenshotsDir) {
  const errors = []
  const files = REQUIRED_SCREENSHOTS.map((filename) => {
    const fullPath = path.join(screenshotsDir, filename)
    if (!fs.existsSync(fullPath)) {
      errors.push(`缺少截圖檔案：${filename}`)
      return { name: filename, ok: false, size: 0 }
    }
    const stat = fs.statSync(fullPath)
    if (!stat.isFile() || stat.size === 0) {
      errors.push(`截圖檔案為空或不是一般檔案：${filename}`)
      return { name: filename, ok: false, size: stat.size }
    }
    return { name: filename, ok: true, size: stat.size }
  })
  return { ok: errors.length === 0, errors, files }
}

function buildCleanupInstructions(uncancelledBookings, targetDate) {
  const lines = ['偵測到尚未取消的冒煙預約，請手動清理：']
  for (const booking of uncancelledBookings) {
    const roomName = booking.room?.name ?? '(未知會議室)'
    lines.push(
      `- 預約 Id：${booking.id}｜Subject：${booking.subject}｜會議室：${roomName}｜目前狀態：${booking.status}｜時段：${targetDate} 10:00–11:00（Asia/Taipei）`,
    )
  }
  lines.push(
    `清理方式：以公開 Employee 帳號（或 Admin）登入前端，到「我的預約」切到「清單」，或開啟該會議室的「看時程」並切到包含 ${targetDate} 的那一週，尋找 [smoke] 前綴，若仍為「已預約（confirmed）」請點擊「取消」並確認。`,
    `依據 ADR 0003，若未手動取消，上述預約會維持佔用到 ${targetDate} 10:15（Asia/Taipei），之後才由未報到釋放（No-show Release）自動釋放。`,
  )
  return lines.join('\n')
}

function trimTrailingSlash(url) {
  return String(url ?? '').replace(/\/+$/, '')
}

function validateApiBaseUrl(apiBaseUrl) {
  let parsed
  try {
    parsed = new URL(apiBaseUrl)
  } catch {
    return { ok: false, error: `SMOKE_API_BASE_URL 不是合法網址：${apiBaseUrl}` }
  }
  const isLocalHost = parsed.hostname === 'localhost' || parsed.hostname === '127.0.0.1'
  if (parsed.protocol !== 'https:' && !(parsed.protocol === 'http:' && isLocalHost)) {
    return { ok: false, error: 'SMOKE_API_BASE_URL 必須使用 https://（僅 localhost 與 127.0.0.1 允許 http://）' }
  }
  return { ok: true, baseUrl: trimTrailingSlash(apiBaseUrl) }
}

/**
 * 透過後端 API（POST /auth/login + GET /bookings/mine）獨立確認預約真的建立且已取消。
 * 絕對不在回傳值或錯誤訊息中輸出 password 或 accessToken。
 */
export async function verifyBookingViaApi({
  apiBaseUrl,
  email,
  password,
  expectedSubject,
  targetDate,
  fetchImpl = fetch,
}) {
  const fail = (errors, bookings = [], cleanupInstructions = null) => ({
    ok: false,
    booking: bookings[0] ?? null,
    bookings,
    errors,
    cleanupInstructions,
  })

  if (!apiBaseUrl || !email || !password) {
    return fail(['缺少 API 驗證所需的環境變數（SMOKE_API_BASE_URL、SMOKE_EMPLOYEE_EMAIL、SMOKE_EMPLOYEE_PASSWORD）'])
  }

  const urlCheck = validateApiBaseUrl(apiBaseUrl)
  if (!urlCheck.ok) {
    return fail([urlCheck.error])
  }
  const { baseUrl } = urlCheck

  let startMs
  let endMs
  try {
    ;({ startMs, endMs } = expectedTaipeiPeriodUtcMs(targetDate))
  } catch (err) {
    return fail([err.message])
  }

  let accessToken
  try {
    const loginRes = await fetchImpl(`${baseUrl}/auth/login`, {
      method: 'POST',
      headers: { 'content-type': 'application/json' },
      body: JSON.stringify({ email, password }),
    })
    if (!loginRes.ok) {
      return fail([`API 登入失敗（HTTP ${loginRes.status}）`])
    }
    const loginData = await loginRes.json()
    accessToken = loginData?.accessToken
    if (typeof accessToken !== 'string' || !accessToken) {
      return fail(['API 登入回應缺少 accessToken'])
    }
  } catch {
    return fail(['呼叫 POST /auth/login 時發生網路或回應解析錯誤'])
  }

  const matchedBookings = []
  let hitPageCap = false

  for (let page = 1; page <= MAX_PAGES; page += 1) {
    let data
    try {
      const res = await fetchImpl(
        `${baseUrl}/bookings/mine?page=${page}&pageSize=${DEFAULT_PAGE_SIZE}`,
        {
          method: 'GET',
          headers: { Authorization: `Bearer ${accessToken}` },
        },
      )
      if (!res.ok) {
        return fail([`查詢 GET /bookings/mine（第 ${page} 頁）失敗（HTTP ${res.status}）`])
      }
      data = await res.json()
    } catch {
      return fail([`呼叫 GET /bookings/mine（第 ${page} 頁）時發生網路或回應解析錯誤`])
    }

    const items = Array.isArray(data?.items) ? data.items : []
    const found = items.filter((item) => {
      if (!item || item.subject !== expectedSubject) return false
      return Date.parse(item.start) === startMs && Date.parse(item.end) === endMs
    })

    matchedBookings.push(...found)

    if (!data?.hasNextPage) {
      break
    }

    if (page === MAX_PAGES) {
      hitPageCap = true
    }
  }

  if (matchedBookings.length === 0) {
    const errors = [
      `API 找不到符合 Subject「${expectedSubject}」且時段為 ${targetDate} 10:00–11:00（Asia/Taipei）的預約`,
    ]
    if (hitPageCap) {
      errors.push(`已達分頁上限（${MAX_PAGES} 頁），未繼續往下查詢`)
    }
    return fail(errors)
  }

  const uncancelledBookings = matchedBookings.filter(
    (booking) => !(booking.status === 'cancelled' && booking.cancellation != null),
  )
  if (uncancelledBookings.length > 0) {
    const errors = uncancelledBookings.map((booking) => (
      booking.status !== 'cancelled'
        ? `API 顯示預約（${booking.id}）狀態為「${booking.status}」，尚未取消`
        : `API 顯示預約（${booking.id}）狀態為 cancelled，但缺少 cancellation 紀錄`
    ))
    return fail(
      errors,
      matchedBookings,
      buildCleanupInstructions(uncancelledBookings, targetDate),
    )
  }

  if (hitPageCap) {
    return fail(
      [`已達分頁上限（${MAX_PAGES} 頁），無法保證所有符合條件的預約都已檢查`],
      matchedBookings,
    )
  }

  return {
    ok: true,
    booking: matchedBookings[0],
    bookings: matchedBookings,
    errors: [],
    cleanupInstructions: null,
  }
}

/**
 * 同時檢查結構化結果、API 真實狀態與（若有提供）截圖檔案；全部通過才算冒煙通過。
 */
export async function verifySmokeRun({
  rawResult,
  apiBaseUrl,
  email,
  password,
  expectedSubject,
  targetDate,
  screenshotsDir,
  fetchImpl = fetch,
}) {
  const structured = verifyStructuredOutput(rawResult, { expectedSubject, targetDate })
  const api = await verifyBookingViaApi({
    apiBaseUrl,
    email,
    password,
    expectedSubject,
    targetDate,
    fetchImpl,
  })
  const screenshots = screenshotsDir ? verifyScreenshots(screenshotsDir) : null

  return {
    ok: structured.ok && api.ok && (screenshots === null || screenshots.ok),
    structured,
    api,
    screenshots,
  }
}

function parseArgs(argv) {
  const args = {}
  for (let i = 0; i < argv.length; i += 1) {
    const key = argv[i]
    const value = argv[i + 1]
    if (value === undefined || !key.startsWith('--')) {
      throw new Error(`參數格式錯誤：${key}`)
    }
    args[key.slice(2)] = value
    i += 1
  }
  return args
}

async function runCli() {
  const args = parseArgs(process.argv.slice(2))
  const rawPath = args['raw-result']
  const parsedPath = args['parsed-result']
  const stderrPath = args['stderr']
  const screenshotsDir = args['screenshots-dir']
  const expectedSubject = args['subject']
  const targetDate = args['target-date']

  if (!rawPath || !expectedSubject || !targetDate) {
    console.error('用法：node verify.mjs --raw-result <path> --subject <subject> --target-date <YYYY-MM-DD> [--parsed-result <path>] [--stderr <path>] [--screenshots-dir <path>]')
    process.exit(2)
  }

  let rawResult = null
  if (!fs.existsSync(rawPath)) {
    console.error('失敗：找不到 raw-result.json')
  } else {
    const rawText = fs.readFileSync(rawPath, 'utf8').trim()
    if (!rawText) {
      console.error('失敗：raw-result.json 為空')
      if (stderrPath && fs.existsSync(stderrPath)) {
        const errText = fs.readFileSync(stderrPath, 'utf8').trim()
        if (errText) console.error(`stderr:\n${errText}`)
      }
    } else {
      try {
        rawResult = JSON.parse(rawText)
      } catch (err) {
        console.error(`失敗：raw-result.json 不是合法 JSON：${err.message}`)
      }
    }
  }

  if (parsedPath && rawResult && typeof rawResult.structured_output === 'object' && rawResult.structured_output !== null) {
    fs.writeFileSync(parsedPath, JSON.stringify(rawResult.structured_output, null, 2) + '\n', 'utf8')
  }

  const verification = await verifySmokeRun({
    rawResult,
    apiBaseUrl: process.env.SMOKE_API_BASE_URL,
    email: process.env.SMOKE_EMPLOYEE_EMAIL,
    password: process.env.SMOKE_EMPLOYEE_PASSWORD,
    expectedSubject,
    targetDate,
    screenshotsDir,
  })

  console.log('=== 冒煙結果 ===')
  if (verification.structured.structuredOutput) {
    const out = verification.structured.structuredOutput
    console.log(`摘要：${out.summary ?? '(無)'}`)
    console.log(`目標 Subject：${expectedSubject}`)
    console.log(`選定會議室：${out.roomName ?? '(無)'}`)
    console.log(`可用會議室：${Array.isArray(out.availableRooms) && out.availableRooms.length > 0 ? out.availableRooms.join('、') : '(無)'}`)
  } else {
    console.log(`目標 Subject：${expectedSubject}`)
  }

  console.log('--- 結構化步驟檢查 ---')
  for (const step of verification.structured.steps) {
    console.log(`- ${step.name}: ${step.status} — ${step.detail}`)
  }
  if (verification.structured.errors.length > 0) {
    for (const msg of verification.structured.errors) {
      console.error(`錯誤（結構化結果）：${msg}`)
    }
  }
  if (rawResult?.is_error === true && stderrPath && fs.existsSync(stderrPath)) {
    const errText = fs.readFileSync(stderrPath, 'utf8').trim()
    if (errText) {
      const snippet = errText.length > 1000 ? `${errText.slice(0, 1000)}…` : errText
      console.error(`claude stderr（截錄）：\n${snippet}`)
    }
  }

  console.log('--- API 驗證結果 ---')
  if (verification.api.ok) {
    const b = verification.api.booking
    console.log(`已確認建立並取消：id=${b.id}，room=${b.room?.name ?? '(未知)'}，status=${b.status}`)
  } else {
    for (const msg of verification.api.errors) {
      console.error(`錯誤（API 驗證）：${msg}`)
    }
    if (verification.api.cleanupInstructions) {
      console.error(verification.api.cleanupInstructions)
    }
  }

  if (screenshotsDir) {
    console.log(`截圖目錄：${screenshotsDir}`)
    if (verification.screenshots && !verification.screenshots.ok) {
      for (const msg of verification.screenshots.errors) {
        console.error(`錯誤（截圖檢查）：${msg}`)
      }
    }
  }
  if (rawResult?.total_cost_usd !== undefined) {
    console.log(`預估花費（total_cost_usd）：${rawResult.total_cost_usd}`)
  }

  if (!verification.ok) {
    console.error('結果：未通過（必須同時通過結構化結果、API 驗證與截圖檢查）')
    process.exit(1)
  }
  console.log('結果：通過（已由 API 確認建立並取消；請仍由人目視檢查截圖）')
}

const isMain = process.argv[1] && pathToFileURL(path.resolve(process.argv[1])).href === import.meta.url
if (isMain) {
  runCli().catch((err) => {
    console.error(`驗證程序發生未預期錯誤：${err.message}`)
    process.exit(1)
  })
}
