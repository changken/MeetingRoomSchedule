import { expect, test, type Page, type Request, type Route } from '@playwright/test'
import type { components } from '../src/api/schema'
import {
  fulfillProblem,
  MOCK_ACCESS_TOKEN,
  mockRooms,
  setupMocks,
  type MockContext,
} from './mocks'

const TARGET_DATE = '2026-11-20'
const TARGET_START = '10:00'
const TARGET_END = '11:00'
const TARGET_ATTENDEES = '4'
const TARGET_SUBJECT = '季度規劃'
const TARGET_ROOM = mockRooms[0]

async function loginAsAlice(page: Page) {
  await page.goto('/')
  await expect(page.getByRole('heading', { name: '會議室預約系統' })).toBeVisible()
  await page.getByRole('button', { name: '員工（Alice）' }).click()
  await expect(page.getByRole('heading', { name: '找會議室' })).toBeVisible()
}

async function searchAvailableRoomAndOpenBooking(page: Page, mocks: MockContext) {
  await page.getByTestId('period-date').fill(TARGET_DATE)
  await page.getByTestId('period-start').selectOption(TARGET_START)
  await page.getByTestId('period-end').selectOption(TARGET_END)
  await page.getByTestId('attendees').fill(TARGET_ATTENDEES)
  await page.getByTestId('search').click()

  await expect(page.getByRole('heading', { name: '可預約的會議室' })).toBeVisible()
  expect(mocks.availableRoomQueries).toHaveLength(1)
  expect(mocks.availableRoomQueries[0].get('start')).toBe('2026-11-20T02:00:00.000Z')
  expect(mocks.availableRoomQueries[0].get('end')).toBe('2026-11-20T03:00:00.000Z')
  expect(mocks.availableRoomQueries[0].get('attendees')).toBe(TARGET_ATTENDEES)

  await page.getByTestId('room-list').getByTestId('book').first().click()
  await expect(page.getByRole('heading', { name: '建立預約' })).toBeVisible()
}

test.describe('建立預約主流程（mock）', () => {
  let mocks: MockContext | undefined
  let createBookingHandler:
    | ((
        route: Route,
        request: Request,
        body: components['schemas']['CreateBookingRequest'],
      ) => Promise<boolean | void>)
    | null

  function getMocks(): MockContext {
    if (!mocks) {
      throw new Error('mocks 尚未初始化')
    }
    return mocks
  }

  test.beforeEach(async ({ page }) => {
    mocks = undefined
    createBookingHandler = null
    // 2026-11-19 08:00（台北時間，週四）；隔天 2026-11-20 週五一定開放
    await page.clock.install({ time: new Date('2026-11-19T00:00:00Z') })
    mocks = await setupMocks(page, {
      onCreateBooking: async (route, request, body) => {
        if (!createBookingHandler) {
          return false
        }
        return createBookingHandler(route, request, body)
      },
    })
  })

  test.afterEach(() => {
    const current = mocks
    mocks = undefined
    if (current) {
      expect(current.unexpectedRequests).toEqual([])
    }
  })

  test('登入後找空房並建立預約成功', async ({ page }) => {
    const currentMocks = getMocks()
    await loginAsAlice(page)
    await searchAvailableRoomAndOpenBooking(page, currentMocks)

    await page.getByTestId('subject').fill(TARGET_SUBJECT)
    await page.getByTestId('submit').click()

    const created = page.getByTestId('created')
    await expect(created).toBeVisible()
    await expect(created).toContainText('預約成功')
    await expect(created).toContainText(TARGET_ROOM.name)
    await expect(created).toContainText('10:00–11:00')
    await expect(created).toContainText(TARGET_SUBJECT)
    await expect(created).toContainText('已預約')

    expect(currentMocks.createBookingRequests).toHaveLength(1)
    const req = currentMocks.createBookingRequests[0]
    expect(req.headers['authorization']).toBe(`Bearer ${MOCK_ACCESS_TOKEN}`)
    expect(req.headers['idempotency-key']).toBeTruthy()
    expect(req.body).toEqual({
      roomId: TARGET_ROOM.id,
      start: '2026-11-20T02:00:00.000Z',
      end: '2026-11-20T03:00:00.000Z',
      subject: TARGET_SUBJECT,
      expectedAttendees: 4,
    })
  })

  test('建立預約遇到 409 時顯示擋住的預約且保留表單內容', async ({ page }) => {
    const currentMocks = getMocks()
    createBookingHandler = async (route) => {
      await fulfillProblem(
        route,
        {
          type: 'https://tools.ietf.org/html/rfc7231#section-6.5.8',
          title: 'Bookings.Overlap',
          status: 409,
          detail: '該時段已被預約',
          conflictingBooking: {
            id: '55555555-5555-5555-5555-555555555501',
            subject: '面試',
            organizer: { id: '11111111-1111-1111-1111-111111111112', displayName: 'Bob' },
            start: '2026-11-20T02:00:00Z',
            end: '2026-11-20T03:00:00Z',
          },
        },
        409,
      )
    }

    await loginAsAlice(page)
    await searchAvailableRoomAndOpenBooking(page, currentMocks)

    await page.getByTestId('subject').fill(TARGET_SUBJECT)
    await page.getByTestId('submit').click()

    const conflict = page.getByTestId('conflict')
    await expect(conflict).toBeVisible()
    await expect(conflict).toContainText('該時段已被預約')
    await expect(conflict).toContainText('面試')
    await expect(conflict).toContainText('Bob')
    await expect(conflict).toContainText('10:00–11:00')
    await expect(conflict.getByRole('link')).toHaveAttribute(
      'href',
      `/rooms/${TARGET_ROOM.id}/schedule?date=${TARGET_DATE}`,
    )

    await expect(page.getByTestId('room')).toHaveValue(TARGET_ROOM.id)
    await expect(page.getByTestId('period-date')).toHaveValue(TARGET_DATE)
    await expect(page.getByTestId('period-start')).toHaveValue(TARGET_START)
    await expect(page.getByTestId('period-end')).toHaveValue(TARGET_END)
    await expect(page.getByTestId('subject')).toHaveValue(TARGET_SUBJECT)
    await expect(page.getByTestId('attendees')).toHaveValue(TARGET_ATTENDEES)
  })

  test('送出失敗後重試帶同一把 Idempotency-Key', async ({ page }) => {
    const currentMocks = getMocks()
    let attempt = 0
    createBookingHandler = async (route) => {
      attempt += 1
      if (attempt === 1) {
        await route.abort('failed')
        return
      }
      return false
    }

    await loginAsAlice(page)
    await searchAvailableRoomAndOpenBooking(page, currentMocks)

    await page.getByTestId('subject').fill(TARGET_SUBJECT)
    await page.getByTestId('submit').click()

    await expect(page.getByTestId('error')).toBeVisible()

    await page.getByTestId('submit').click()
    await expect(page.getByTestId('created')).toBeVisible()

    expect(currentMocks.createBookingRequests).toHaveLength(2)
    const firstKey = currentMocks.createBookingRequests[0].headers['idempotency-key']
    const secondKey = currentMocks.createBookingRequests[1].headers['idempotency-key']
    expect(firstKey).toBeTruthy()
    expect(secondKey).toBe(firstKey)
  })

  test('連按兩次送出只送出一次', async ({ page }) => {
    const currentMocks = getMocks()
    let release!: () => void
    const held = new Promise<void>((resolve) => {
      release = resolve
    })
    let inFlightCount = 0

    createBookingHandler = async () => {
      inFlightCount += 1
      try {
        await held
        return false
      } finally {
        inFlightCount -= 1
      }
    }

    await loginAsAlice(page)
    await searchAvailableRoomAndOpenBooking(page, currentMocks)

    await page.getByTestId('subject').fill(TARGET_SUBJECT)
    const submitButton = page.getByTestId('submit')
    await submitButton.click()

    await expect(submitButton).toBeDisabled()
    await expect(submitButton).toHaveText('送出中…')
    await expect.poll(() => inFlightCount).toBe(1)

    // 送出中再次觸發表單送出，不應產生第二筆請求
    await page.locator('form').dispatchEvent('submit')
    await expect(submitButton).toBeDisabled()
    await expect(submitButton).toHaveText('送出中…')
    expect(inFlightCount).toBe(1)
    expect(currentMocks.createBookingRequests).toHaveLength(1)

    release()
    await expect(page.getByTestId('created')).toBeVisible()
    expect(currentMocks.createBookingRequests).toHaveLength(1)
  })
})
