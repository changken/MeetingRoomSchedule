import assert from 'node:assert/strict'
import fs from 'node:fs'
import os from 'node:os'
import path from 'node:path'
import { describe, it } from 'node:test'
import { REQUIRED_SCREENSHOTS, verifySmokeRun } from './verify.mjs'

const TARGET_DATE = '2026-12-24'
const SUBJECT = '[smoke] 20261223T070000Z-abc123'
const API_BASE_URL = 'https://api.example.test'
const EMAIL = 'alice@example.test'
const PASSWORD = 'super-secret-test-password'
const TOKEN = 'eyJhbGciOiJIUzI1NiJ9.fake-access-token'

function makeStructuredOutput(overrides = {}) {
  return {
    runId: '20261223T070000Z-abc123',
    targetDate: TARGET_DATE,
    targetUrl: 'https://web.example.test',
    availableRooms: ['Room A'],
    roomName: 'Room A',
    bookingSubject: SUBJECT,
    summary: '完成建立並取消預約',
    steps: [
      { name: 'login', status: 'pass', detail: '登入成功', screenshot: '01-after-login.png' },
      { name: 'search_available_rooms', status: 'pass', detail: '找到 1 間空房', screenshot: '02-available-rooms.png' },
      { name: 'create_booking', status: 'pass', detail: '預約成功', screenshot: '03-booking-created.png' },
      { name: 'room_schedule_week', status: 'pass', detail: '會議室時程看得到預約', screenshot: '04-room-schedule-week.png' },
      { name: 'my_bookings_week', status: 'pass', detail: '我的預約看得到預約', screenshot: '05-my-bookings-week.png' },
      { name: 'cancel_booking', status: 'pass', detail: '已取消', screenshot: '06-booking-cancelled.png' },
    ],
    ...overrides,
  }
}

function makeRawResult(structuredOutput) {
  return {
    total_cost_usd: 0.42,
    structured_output: structuredOutput,
  }
}

function makeBooking(overrides = {}) {
  return {
    id: '11111111-2222-3333-4444-555555555555',
    room: { id: 'aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee', name: 'Room A' },
    organizer: { id: '99999999-8888-7777-6666-555555555555', displayName: 'Alice' },
    subject: SUBJECT,
    expectedAttendees: 1,
    start: '2026-12-24T02:00:00Z',
    end: '2026-12-24T03:00:00Z',
    status: 'cancelled',
    cancellation: {
      cancelledBy: { id: '99999999-8888-7777-6666-555555555555', displayName: 'Alice' },
      cancelledAt: '2026-12-23T07:05:00Z',
      reason: null,
    },
    ...overrides,
  }
}

function createMockFetch({ pages = [[makeBooking()]] } = {}) {
  const calls = []
  const fetchImpl = async (url, init = {}) => {
    calls.push({ url: String(url), init })
    const parsedUrl = new URL(url)

    if (parsedUrl.pathname === '/auth/login' && init.method === 'POST') {
      return new Response(JSON.stringify({ accessToken: TOKEN, expiresIn: 3600 }), {
        status: 200,
        headers: { 'content-type': 'application/json' },
      })
    }

    if (parsedUrl.pathname === '/bookings/mine') {
      const page = Number(parsedUrl.searchParams.get('page') ?? '1')
      const pageSize = Number(parsedUrl.searchParams.get('pageSize') ?? '100')
      const items = pages[page - 1] ?? []
      const totalCount = pages.reduce((sum, p) => sum + p.length, 0)
      const hasNextPage = page < pages.length
      return new Response(
        JSON.stringify({
          items,
          page,
          pageSize,
          totalCount,
          hasNextPage,
          hasPreviousPage: page > 1,
        }),
        { status: 200, headers: { 'content-type': 'application/json' } },
      )
    }

    return new Response('Not Found', { status: 404 })
  }

  return { fetchImpl, calls }
}

describe('verifySmokeRun', () => {
  it('結構化結果與 API 皆確認建立並取消時通過', async () => {
    const { fetchImpl, calls } = createMockFetch()
    const result = await verifySmokeRun({
      rawResult: makeRawResult(makeStructuredOutput()),
      apiBaseUrl: API_BASE_URL,
      email: EMAIL,
      password: PASSWORD,
      expectedSubject: SUBJECT,
      targetDate: TARGET_DATE,
      fetchImpl,
    })

    assert.equal(result.ok, true)
    assert.equal(result.structured.ok, true)
    assert.equal(result.api.ok, true)
    assert.equal(result.api.booking.id, '11111111-2222-3333-4444-555555555555')
    assert.equal(calls.length, 2)
    assert.equal(calls[1].init.headers.Authorization, `Bearer ${TOKEN}`)
    const serialized = JSON.stringify(result)
    assert.equal(serialized.includes(PASSWORD), false)
    assert.equal(serialized.includes(TOKEN), false)
  })

  it('缺少 structured_output 時失敗', async () => {
    const { fetchImpl } = createMockFetch()
    const result = await verifySmokeRun({
      rawResult: { total_cost_usd: 0.1, result: 'done' },
      apiBaseUrl: API_BASE_URL,
      email: EMAIL,
      password: PASSWORD,
      expectedSubject: SUBJECT,
      targetDate: TARGET_DATE,
      fetchImpl,
    })

    assert.equal(result.ok, false)
    assert.equal(result.structured.ok, false)
    assert.match(result.structured.errors.join('\n'), /structured_output/)
  })

  it('任一步驟失敗或缺少必要步驟時失敗', async () => {
    const { fetchImpl } = createMockFetch()

    const failedStep = makeStructuredOutput({
      steps: [
        { name: 'login', status: 'pass', detail: 'ok', screenshot: '01.png' },
        { name: 'search_available_rooms', status: 'pass', detail: 'ok', screenshot: '02.png' },
        { name: 'create_booking', status: 'fail', detail: '遇到錯誤', screenshot: '03.png' },
        { name: 'cancel_booking', status: 'pass', detail: 'ok', screenshot: '04.png' },
      ],
    })
    const res1 = await verifySmokeRun({
      rawResult: makeRawResult(failedStep),
      apiBaseUrl: API_BASE_URL,
      email: EMAIL,
      password: PASSWORD,
      expectedSubject: SUBJECT,
      targetDate: TARGET_DATE,
      fetchImpl,
    })
    assert.equal(res1.ok, false)
    assert.equal(res1.structured.ok, false)
    assert.match(res1.structured.errors.join('\n'), /create_booking/)

    const missingStep = makeStructuredOutput({
      steps: [
        { name: 'login', status: 'pass', detail: 'ok', screenshot: '01.png' },
        { name: 'search_available_rooms', status: 'pass', detail: 'ok', screenshot: '02.png' },
        { name: 'create_booking', status: 'pass', detail: 'ok', screenshot: '03.png' },
      ],
    })
    const res2 = await verifySmokeRun({
      rawResult: makeRawResult(missingStep),
      apiBaseUrl: API_BASE_URL,
      email: EMAIL,
      password: PASSWORD,
      expectedSubject: SUBJECT,
      targetDate: TARGET_DATE,
      fetchImpl,
    })
    assert.equal(res2.ok, false)
    assert.equal(res2.structured.ok, false)
    assert.match(res2.structured.errors.join('\n'), /cancel_booking/)
  })

  it('週檢視步驟沒回報或失敗時，即使預約已取消仍失敗', async () => {
    const { fetchImpl } = createMockFetch()
    const { steps } = makeStructuredOutput()
    const run = (changed) => verifySmokeRun({
      rawResult: makeRawResult(makeStructuredOutput({ steps: changed })),
      apiBaseUrl: API_BASE_URL,
      email: EMAIL,
      password: PASSWORD,
      expectedSubject: SUBJECT,
      targetDate: TARGET_DATE,
      fetchImpl,
    })

    for (const name of ['room_schedule_week', 'my_bookings_week']) {
      const missing = await run(steps.filter((s) => s.name !== name))
      assert.equal(missing.ok, false)
      assert.match(missing.structured.errors.join('\n'), new RegExp(`缺少必要步驟：${name}`))

      const failed = await run(steps.map((s) => (s.name === name ? { ...s, status: 'fail' } : s)))
      assert.equal(failed.ok, false)
      assert.match(failed.structured.errors.join('\n'), new RegExp(`步驟失敗：${name}`))
      assert.equal(failed.api.ok, true)
    }
  })

  it('API 找不到對應預約時失敗（即使 agent 自稱成功）', async () => {
    const { fetchImpl } = createMockFetch({
      pages: [[makeBooking({ subject: '[smoke] other-run' })]],
    })
    const result = await verifySmokeRun({
      rawResult: makeRawResult(makeStructuredOutput()),
      apiBaseUrl: API_BASE_URL,
      email: EMAIL,
      password: PASSWORD,
      expectedSubject: SUBJECT,
      targetDate: TARGET_DATE,
      fetchImpl,
    })

    assert.equal(result.ok, false)
    assert.equal(result.structured.ok, true)
    assert.equal(result.api.ok, false)
    assert.match(result.api.errors.join('\n'), /找不到/)
  })

  it('API 找到預約但尚未取消時失敗並輸出手動清理指示（含預約 Id 與 Subject）', async () => {
    const bookingId = 'deadbeef-1111-2222-3333-444455556666'
    const { fetchImpl } = createMockFetch({
      pages: [[makeBooking({ id: bookingId, status: 'confirmed', cancellation: null })]],
    })
    const result = await verifySmokeRun({
      rawResult: makeRawResult(makeStructuredOutput()),
      apiBaseUrl: API_BASE_URL,
      email: EMAIL,
      password: PASSWORD,
      expectedSubject: SUBJECT,
      targetDate: TARGET_DATE,
      fetchImpl,
    })

    assert.equal(result.ok, false)
    assert.equal(result.api.ok, false)
    assert.ok(result.api.cleanupInstructions)
    assert.ok(result.api.cleanupInstructions.includes(bookingId))
    assert.ok(result.api.cleanupInstructions.includes(SUBJECT))
    assert.ok(result.api.cleanupInstructions.includes('Room A'))
    assert.ok(result.api.cleanupInstructions.includes('confirmed'))
    assert.ok(result.api.cleanupInstructions.includes(TARGET_DATE))
    assert.equal(result.api.cleanupInstructions.includes(PASSWORD), false)
    assert.equal(result.api.cleanupInstructions.includes(TOKEN), false)
  })

  it('跨頁時仍能透過分頁找到目標預約並確認已取消', async () => {
    const { fetchImpl, calls } = createMockFetch({
      pages: [
        [makeBooking({ id: 'page-1-item', subject: '舊預約' })],
        [makeBooking({ id: 'page-2-target', subject: SUBJECT })],
      ],
    })
    const result = await verifySmokeRun({
      rawResult: makeRawResult(makeStructuredOutput()),
      apiBaseUrl: API_BASE_URL,
      email: EMAIL,
      password: PASSWORD,
      expectedSubject: SUBJECT,
      targetDate: TARGET_DATE,
      fetchImpl,
    })

    assert.equal(result.ok, true)
    assert.equal(result.api.ok, true)
    assert.equal(result.api.booking.id, 'page-2-target')
    assert.equal(calls.length, 3)
  })

  it('以不同 ISO 時區格式（+00:00 / .000Z）比對台北 10:00–11:00 時段正確', async () => {
    const { fetchImpl } = createMockFetch({
      pages: [[
        makeBooking({
          start: '2026-12-24T02:00:00+00:00',
          end: '2026-12-24T03:00:00.000Z',
        }),
      ]],
    })
    const result = await verifySmokeRun({
      rawResult: makeRawResult(makeStructuredOutput()),
      apiBaseUrl: API_BASE_URL,
      email: EMAIL,
      password: PASSWORD,
      expectedSubject: SUBJECT,
      targetDate: TARGET_DATE,
      fetchImpl,
    })

    assert.equal(result.ok, true)
    assert.equal(result.api.ok, true)
  })

  it('重複步驟、未知步驟、is_error 或 subject/targetDate 不符時失敗', async () => {
    const { fetchImpl } = createMockFetch()

    const duplicateSteps = makeStructuredOutput({
      steps: [
        { name: 'login', status: 'pass', detail: 'ok', screenshot: '01.png' },
        { name: 'login', status: 'fail', detail: '第二次登入失敗', screenshot: '01b.png' },
        { name: 'search_available_rooms', status: 'pass', detail: 'ok', screenshot: '02.png' },
        { name: 'create_booking', status: 'pass', detail: 'ok', screenshot: '03.png' },
        { name: 'cancel_booking', status: 'pass', detail: 'ok', screenshot: '04.png' },
      ],
    })
    const dupRes = await verifySmokeRun({
      rawResult: makeRawResult(duplicateSteps),
      apiBaseUrl: API_BASE_URL,
      email: EMAIL,
      password: PASSWORD,
      expectedSubject: SUBJECT,
      targetDate: TARGET_DATE,
      fetchImpl,
    })
    assert.equal(dupRes.ok, false)
    assert.match(dupRes.structured.errors.join('\n'), /重複/)
    assert.match(dupRes.structured.errors.join('\n'), /第二次登入失敗/)

    const mismatchRes = await verifySmokeRun({
      rawResult: {
        ...makeRawResult(makeStructuredOutput({ bookingSubject: '[smoke] wrong', targetDate: '2026-12-25' })),
        is_error: true,
      },
      apiBaseUrl: API_BASE_URL,
      email: EMAIL,
      password: PASSWORD,
      expectedSubject: SUBJECT,
      targetDate: TARGET_DATE,
      fetchImpl,
    })
    assert.equal(mismatchRes.ok, false)
    assert.match(mismatchRes.structured.errors.join('\n'), /is_error/)
    assert.match(mismatchRes.structured.errors.join('\n'), /bookingSubject/)
    assert.match(mismatchRes.structured.errors.join('\n'), /targetDate/)
  })

  it('raw-result.json 標記 is_error 時錯誤訊息包含 terminal_reason 與 result 細節', async () => {
    const { fetchImpl } = createMockFetch()

    const authErrorRes = await verifySmokeRun({
      rawResult: {
        is_error: true,
        terminal_reason: 'api_error',
        result: 'Failed to authenticate: OAuth session expired and could not be refreshed',
        total_cost_usd: 0,
      },
      apiBaseUrl: API_BASE_URL,
      email: EMAIL,
      password: PASSWORD,
      expectedSubject: SUBJECT,
      targetDate: TARGET_DATE,
      fetchImpl,
    })
    assert.equal(authErrorRes.ok, false)
    assert.equal(authErrorRes.structured.ok, false)
    const authErrorText = authErrorRes.structured.errors.join('\n')
    assert.match(authErrorText, /is_error/)
    assert.match(authErrorText, /api_error/)
    assert.match(authErrorText, /Failed to authenticate: OAuth session expired and could not be refreshed/)

    const longResultRes = await verifySmokeRun({
      rawResult: {
        is_error: true,
        terminal_reason: 'api_error',
        result: `line1\n  line2 ${'x'.repeat(350)}`,
        total_cost_usd: 0,
      },
      apiBaseUrl: API_BASE_URL,
      email: EMAIL,
      password: PASSWORD,
      expectedSubject: SUBJECT,
      targetDate: TARGET_DATE,
      fetchImpl,
    })
    const longErrMsg = longResultRes.structured.errors.find((msg) => msg.includes('is_error')) ?? ''
    assert.equal(longErrMsg.includes('\n'), false)
    assert.equal(longErrMsg.includes('…'), true)

    const minimalErrorRes = await verifySmokeRun({
      rawResult: { is_error: true },
      apiBaseUrl: API_BASE_URL,
      email: EMAIL,
      password: PASSWORD,
      expectedSubject: SUBJECT,
      targetDate: TARGET_DATE,
      fetchImpl,
    })
    const minimalErrMsg = minimalErrorRes.structured.errors.find((msg) => msg.includes('is_error')) ?? ''
    assert.equal(minimalErrMsg, 'raw-result.json 標記 is_error 為 true')
  })

  it('同主題同時段有兩筆（一筆已取消、一筆仍為 confirmed）時失敗並輸出未取消那筆的清理指示', async () => {
    const cancelledId = 'cancelled-1111-2222-3333-444455556666'
    const activeId = 'active-1111-2222-3333-444455556666'
    const { fetchImpl } = createMockFetch({
      pages: [
        [makeBooking({ id: cancelledId, status: 'cancelled' })],
        [makeBooking({ id: activeId, status: 'confirmed', cancellation: null })],
      ],
    })
    const result = await verifySmokeRun({
      rawResult: makeRawResult(makeStructuredOutput()),
      apiBaseUrl: API_BASE_URL,
      email: EMAIL,
      password: PASSWORD,
      expectedSubject: SUBJECT,
      targetDate: TARGET_DATE,
      fetchImpl,
    })

    assert.equal(result.ok, false)
    assert.equal(result.api.ok, false)
    assert.equal(result.api.bookings.length, 2)
    assert.ok(result.api.cleanupInstructions)
    assert.ok(result.api.cleanupInstructions.includes(activeId))
    assert.equal(result.api.cleanupInstructions.includes(cancelledId), false)
  })

  it('非 localhost 使用 http:// 時拒絕驗證，localhost/127.0.0.1 允許', async () => {
    const { fetchImpl, calls } = createMockFetch()
    const badRes = await verifySmokeRun({
      rawResult: makeRawResult(makeStructuredOutput()),
      apiBaseUrl: 'http://api.example.test',
      email: EMAIL,
      password: PASSWORD,
      expectedSubject: SUBJECT,
      targetDate: TARGET_DATE,
      fetchImpl,
    })
    assert.equal(badRes.ok, false)
    assert.equal(badRes.api.ok, false)
    assert.match(badRes.api.errors.join('\n'), /https:\/\//)
    assert.equal(calls.length, 0)

    const localRes = await verifySmokeRun({
      rawResult: makeRawResult(makeStructuredOutput()),
      apiBaseUrl: 'http://127.0.0.1:5000',
      email: EMAIL,
      password: PASSWORD,
      expectedSubject: SUBJECT,
      targetDate: TARGET_DATE,
      fetchImpl,
    })
    assert.equal(localRes.ok, true)
    assert.equal(localRes.api.ok, true)
  })

  it('缺少或空檔案截圖時失敗；六張皆非空時通過', async () => {
    assert.deepEqual(REQUIRED_SCREENSHOTS, [
      '01-after-login.png',
      '02-available-rooms.png',
      '03-booking-created.png',
      '04-room-schedule-week.png',
      '05-my-bookings-week.png',
      '06-booking-cancelled.png',
    ])
    const { fetchImpl } = createMockFetch()
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'smoke-verify-'))
    try {
      const last = REQUIRED_SCREENSHOTS.at(-1)
      for (const name of REQUIRED_SCREENSHOTS.slice(0, -1)) {
        fs.writeFileSync(path.join(tmpDir, name), 'png-bytes')
      }
      const missingRes = await verifySmokeRun({
        rawResult: makeRawResult(makeStructuredOutput()),
        apiBaseUrl: API_BASE_URL,
        email: EMAIL,
        password: PASSWORD,
        expectedSubject: SUBJECT,
        targetDate: TARGET_DATE,
        screenshotsDir: tmpDir,
        fetchImpl,
      })
      assert.equal(missingRes.ok, false)
      assert.equal(missingRes.screenshots.ok, false)
      assert.match(missingRes.screenshots.errors.join('\n'), /06-booking-cancelled\.png/)

      fs.writeFileSync(path.join(tmpDir, last), '')
      const emptyRes = await verifySmokeRun({
        rawResult: makeRawResult(makeStructuredOutput()),
        apiBaseUrl: API_BASE_URL,
        email: EMAIL,
        password: PASSWORD,
        expectedSubject: SUBJECT,
        targetDate: TARGET_DATE,
        screenshotsDir: tmpDir,
        fetchImpl,
      })
      assert.equal(emptyRes.ok, false)
      assert.equal(emptyRes.screenshots.ok, false)
      assert.match(emptyRes.screenshots.errors.join('\n'), /06-booking-cancelled\.png/)

      fs.writeFileSync(path.join(tmpDir, last), 'png-bytes')
      const okRes = await verifySmokeRun({
        rawResult: makeRawResult(makeStructuredOutput()),
        apiBaseUrl: API_BASE_URL,
        email: EMAIL,
        password: PASSWORD,
        expectedSubject: SUBJECT,
        targetDate: TARGET_DATE,
        screenshotsDir: tmpDir,
        fetchImpl,
      })
      assert.equal(okRes.ok, true)
      assert.equal(okRes.screenshots.ok, true)
    } finally {
      fs.rmSync(tmpDir, { recursive: true, force: true })
    }
  })
})
