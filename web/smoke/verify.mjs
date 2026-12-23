import fs from 'node:fs'
import path from 'node:path'
import { pathToFileURL } from 'node:url'

export const REQUIRED_STEPS = [
  'login',
  'search_available_rooms',
  'create_booking',
  'cancel_booking',
]

const DEFAULT_PAGE_SIZE = 100
const DEFAULT_MAX_PAGES = 20

/**
 * 計算指定 Asia/Taipei 日期 10:00–11:00 對應的 UTC epoch 毫秒區間。
 * Asia/Taipei 無日光節約時間，固定為 UTC+08:00（10:00–11:00 = 02:00Z–03:00Z）。
 */
export function expectedTaipeiPeriodUtcMs(targetDate) {
  if (typeof targetDate !== 'string' || !/^\d{4}-\d{2}-\d{2}$/.test(targetDate)) {
    throw new Error(`目標日期格式必須為 YYYY-MM-DD，收到：${targetDate}`)
  }
  const [y, m, d] = targetDate.split('-').map(Number)
  const cal = new Date(Date.UTC(y, m - 1, d))
  if (cal.getUTCFullYear() !== y || cal.getUTCMonth() + 1 !== m || cal.getUTCDate() !== d) {
    throw new Error(`目標日期不是合法的日曆日期：${targetDate}`)
  }
  const startMs = Date.parse(`${targetDate}T02:00:00Z`)
  const endMs = Date.parse(`${targetDate}T03:00:00Z`)
  return { startMs, endMs }
}

/**
 * 檢查 claude -p 的 JSON 輸出是否包含完整的 structured_output，且四個必要步驟皆為 pass。
 */
export function verifyStructuredOutput(rawResult) {
  const errors = []
  if (!rawResult || typeof rawResult.structured_output !== 'object' || rawResult.structured_output === null) {
    return {
      ok: false,
      errors: ['raw-result.json 缺少 structured_output'],
      structuredOutput: null,
      steps: [],
    }
  }

  const out = rawResult.structured_output
  const steps = Array.isArray(out.steps) ? out.steps : []
  const stepResults = REQUIRED_STEPS.map((name) => {
    const step = steps.find((s) => s && s.name === name)
    if (!step) {
      errors.push(`缺少必要步驟：${name}`)
      return { name, status: 'missing', detail: '未回報' }
    }
    if (step.status !== 'pass') {
      errors.push(`步驟失敗：${name}（${step.status}）— ${step.detail ?? '無說明'}`)
    }
    return {
      name,
      status: step.status,
      detail: step.detail ?? '',
      screenshot: step.screenshot ?? '',
    }
  })

  return {
    ok: errors.length === 0,
    errors,
    structuredOutput: out,
    steps: stepResults,
  }
}

function buildCleanupInstructions(booking, targetDate) {
  const roomName = booking.room?.name ?? '(未知會議室)'
  return [
    '偵測到尚未取消的冒煙預約，請手動清理：',
    `- 預約 Id：${booking.id}`,
    `- Subject：${booking.subject}`,
    `- 會議室：${roomName}`,
    `- 目前狀態：${booking.status}`,
    `- 時段：${targetDate} 10:00–11:00（Asia/Taipei）`,
    '清理方式：以公開 Employee 帳號（或 Admin）登入前端，到「我的預約」或該會議室的「看時程」搜尋 [smoke] 前綴，若仍為「已預約（confirmed）」請點擊「取消」並確認。',
    `依據 ADR 0003，若未手動取消，這筆預約會維持佔用到 ${targetDate} 10:15（Asia/Taipei），之後才由未報到釋放（No-show Release）自動釋放。`,
  ].join('\n')
}

function trimTrailingSlash(url) {
  return String(url ?? '').replace(/\/+$/, '')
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
  maxPages = DEFAULT_MAX_PAGES,
}) {
  if (!apiBaseUrl || !email || !password) {
    return {
      ok: false,
      booking: null,
      errors: ['缺少 API 驗證所需的環境變數（SMOKE_API_BASE_URL、SMOKE_EMPLOYEE_EMAIL、SMOKE_EMPLOYEE_PASSWORD）'],
      cleanupInstructions: null,
    }
  }

  let startMs
  let endMs
  try {
    ;({ startMs, endMs } = expectedTaipeiPeriodUtcMs(targetDate))
  } catch (err) {
    return {
      ok: false,
      booking: null,
      errors: [err.message],
      cleanupInstructions: null,
    }
  }

  const baseUrl = trimTrailingSlash(apiBaseUrl)

  let accessToken
  try {
    const loginRes = await fetchImpl(`${baseUrl}/auth/login`, {
      method: 'POST',
      headers: { 'content-type': 'application/json' },
      body: JSON.stringify({ email, password }),
    })
    if (!loginRes.ok) {
      return {
        ok: false,
        booking: null,
        errors: [`API 登入失敗（HTTP ${loginRes.status}）`],
        cleanupInstructions: null,
      }
    }
    const loginData = await loginRes.json()
    accessToken = loginData?.accessToken
    if (typeof accessToken !== 'string' || !accessToken) {
      return {
        ok: false,
        booking: null,
        errors: ['API 登入回應缺少 accessToken'],
        cleanupInstructions: null,
      }
    }
  } catch {
    return {
      ok: false,
      booking: null,
      errors: ['呼叫 POST /auth/login 時發生網路或回應解析錯誤'],
      cleanupInstructions: null,
    }
  }

  let matchedBooking = null
  let hitPageCap = false

  for (let page = 1; page <= maxPages; page += 1) {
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
        return {
          ok: false,
          booking: null,
          errors: [`查詢 GET /bookings/mine（第 ${page} 頁）失敗（HTTP ${res.status}）`],
          cleanupInstructions: null,
        }
      }
      data = await res.json()
    } catch {
      return {
        ok: false,
        booking: null,
        errors: [`呼叫 GET /bookings/mine（第 ${page} 頁）時發生網路或回應解析錯誤`],
        cleanupInstructions: null,
      }
    }

    const items = Array.isArray(data?.items) ? data.items : []
    const found = items.find((item) => {
      if (!item || item.subject !== expectedSubject) return false
      return Date.parse(item.start) === startMs && Date.parse(item.end) === endMs
    })

    if (found) {
      matchedBooking = found
      break
    }

    if (!data?.hasNextPage) {
      break
    }

    if (page === maxPages) {
      hitPageCap = true
    }
  }

  if (!matchedBooking) {
    const errors = [
      `API 找不到符合 Subject「${expectedSubject}」且時段為 ${targetDate} 10:00–11:00（Asia/Taipei）的預約`,
    ]
    if (hitPageCap) {
      errors.push(`已達分頁上限（${maxPages} 頁），未繼續往下查詢`)
    }
    return {
      ok: false,
      booking: null,
      errors,
      cleanupInstructions: null,
    }
  }

  const isCancelled = matchedBooking.status === 'cancelled' && matchedBooking.cancellation != null
  if (!isCancelled) {
    const reason = matchedBooking.status !== 'cancelled'
      ? `API 顯示該預約狀態為「${matchedBooking.status}」，尚未取消`
      : 'API 顯示該預約狀態為 cancelled，但缺少 cancellation 紀錄'
    return {
      ok: false,
      booking: matchedBooking,
      errors: [reason],
      cleanupInstructions: buildCleanupInstructions(matchedBooking, targetDate),
    }
  }

  return {
    ok: true,
    booking: matchedBooking,
    errors: [],
    cleanupInstructions: null,
  }
}

/**
 * 同時檢查結構化結果與 API 真實狀態；兩者皆通過才算冒煙通過。
 */
export async function verifySmokeRun({
  rawResult,
  apiBaseUrl,
  email,
  password,
  expectedSubject,
  targetDate,
  fetchImpl = fetch,
  maxPages = DEFAULT_MAX_PAGES,
}) {
  const structured = verifyStructuredOutput(rawResult)
  const api = await verifyBookingViaApi({
    apiBaseUrl,
    email,
    password,
    expectedSubject,
    targetDate,
    fetchImpl,
    maxPages,
  })

  return {
    ok: structured.ok && api.ok,
    structured,
    api,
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
  }
  if (rawResult?.total_cost_usd !== undefined) {
    console.log(`預估花費（total_cost_usd）：${rawResult.total_cost_usd}`)
  }

  if (!verification.ok) {
    console.error('結果：未通過（必須同時通過結構化結果與 API 驗證）')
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
