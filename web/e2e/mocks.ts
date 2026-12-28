import type { Page, Request, Route } from '@playwright/test'
import type { components } from '../src/api/schema'

export const MOCK_SUPABASE_URL = 'https://e2e.supabase.co'
export const MOCK_API_BASE_URL = 'https://api.e2e.local'
export const MOCK_ACCESS_TOKEN = 'e2e-mock-access-token'

// 遠大於測試固定時鐘（2026-11-19）與真實系統時間，避免 supabase-js 誤判過期而觸發 refresh
const SESSION_EXPIRES_AT = Math.floor(Date.parse('2030-01-01T00:00:00Z') / 1000)

export const CORS_HEADERS: Record<string, string> = {
  'access-control-allow-origin': '*',
}

const PREFLIGHT_HEADERS: Record<string, string> = {
  'access-control-allow-origin': '*',
  'access-control-allow-methods': 'GET, POST, PUT, DELETE, OPTIONS',
  'access-control-allow-headers':
    'authorization, content-type, idempotency-key, apikey, x-client-info, x-supabase-api-version',
}

export const mockEmployee: components['schemas']['GetMeResponse'] = {
  id: '11111111-1111-1111-1111-111111111111',
  email: 'alice@changken.net',
  displayName: 'Alice',
  role: 'employee',
}

export const mockRules: components['schemas']['GetBookingRulesResponse'] = {
  slotMinutes: 15,
  minDurationMinutes: 15,
  maxDurationMinutes: 240,
  bookingHorizonDays: 30,
  openingTime: '08:00',
  closingTime: '20:00',
  timeZone: 'Asia/Taipei',
  openDays: [1, 2, 3, 4, 5],
  checkInOpensBeforeMinutes: 10,
  checkInDeadlineMinutes: 15,
}

export const mockEquipment: components['schemas']['ListEquipmentResponse'][] = [
  { id: '22222222-2222-2222-2222-222222222201', code: 'projector', name: '投影機' },
  { id: '22222222-2222-2222-2222-222222222202', code: 'whiteboard', name: '白板' },
]

export const mockRooms: components['schemas']['GetRoomsResponse'][] = [
  {
    id: '33333333-3333-3333-3333-333333333301',
    name: '玉山會議室',
    capacity: 12,
    isActive: true,
    equipment: [{ code: 'projector', name: '投影機' }],
  },
  {
    id: '33333333-3333-3333-3333-333333333302',
    name: '合歡會議室',
    capacity: 6,
    isActive: true,
    equipment: [{ code: 'whiteboard', name: '白板' }],
  },
]

// SearchAvailableRoomsResponse 的欄位名稱是 equipments（與 GetRoomsResponse 的 equipment 不同）
export const mockAvailableRooms: components['schemas']['SearchAvailableRoomsResponse'][] = [
  {
    id: mockRooms[0].id,
    name: mockRooms[0].name,
    capacity: mockRooms[0].capacity,
    equipments: mockRooms[0].equipment,
  },
]

// 會議室時程與我的預約用的預約固定在 2026-11-16 那一週與下一週；時間是 UTC（台北時間減 8 小時）
export const mockScheduleItems: (components['schemas']['GetRoomScheduleScheduleItem'] & { roomId: string })[] = [
  {
    // 2026-11-20 週五 15:00–16:00，Alice 自己的
    roomId: mockRooms[1].id,
    id: '66666666-6666-6666-6666-666666666601',
    period: { start: '2026-11-20T07:00:00Z', end: '2026-11-20T08:00:00Z' },
    subject: '週會',
    organizer: { id: mockEmployee.id, displayName: mockEmployee.displayName },
    status: 'confirmed',
  },
  {
    // 2026-11-24 週二 10:00–11:00，下一週
    roomId: mockRooms[1].id,
    id: '66666666-6666-6666-6666-666666666602',
    period: { start: '2026-11-24T02:00:00Z', end: '2026-11-24T03:00:00Z' },
    subject: '面試',
    organizer: { id: '11111111-1111-1111-1111-111111111112', displayName: 'Bob' },
    status: 'confirmed',
  },
]

export const mockMyBookings: components['schemas']['GetMyBookingsResponse'][] = [
  {
    // 2026-11-20 週五 14:00–15:00
    id: '77777777-7777-7777-7777-777777777701',
    room: { id: mockRooms[0].id, name: mockRooms[0].name },
    organizer: { id: mockEmployee.id, displayName: mockEmployee.displayName },
    subject: '專案檢討',
    expectedAttendees: 4,
    start: '2026-11-20T06:00:00Z',
    end: '2026-11-20T07:00:00Z',
    status: 'confirmed',
    cancellation: null,
  },
  {
    // 2026-11-19 週四 13:00–14:00，已取消
    id: '77777777-7777-7777-7777-777777777702',
    room: { id: mockRooms[1].id, name: mockRooms[1].name },
    organizer: { id: mockEmployee.id, displayName: mockEmployee.displayName },
    subject: '讀書會',
    expectedAttendees: 2,
    start: '2026-11-19T05:00:00Z',
    end: '2026-11-19T06:00:00Z',
    status: 'cancelled',
    cancellation: {
      cancelledBy: { id: mockEmployee.id, displayName: mockEmployee.displayName },
      cancelledAt: '2026-11-18T00:00:00Z',
      reason: null,
    },
  },
]

// from、to 是台北時間的日期，半開區間；只要和範圍重疊就算
function overlaps(start: string, end: string, from: string | null, to: string | null): boolean {
  const boundary = (date: string) => Date.parse(`${date}T00:00:00+08:00`)
  return (!from || Date.parse(end) > boundary(from)) && (!to || Date.parse(start) < boundary(to))
}

export const mockSession = {
  access_token: MOCK_ACCESS_TOKEN,
  token_type: 'bearer',
  expires_in: 3600 * 24 * 365,
  expires_at: SESSION_EXPIRES_AT,
  refresh_token: 'e2e-mock-refresh-token',
  user: {
    id: '00000000-0000-0000-0000-000000000001',
    aud: 'authenticated',
    role: 'authenticated',
    email: mockEmployee.email,
    app_metadata: { provider: 'email', providers: ['email'] },
    user_metadata: {},
    created_at: '2026-01-01T00:00:00Z',
  },
}

export async function fulfillJson(route: Route, body: unknown, status = 200) {
  await route.fulfill({
    status,
    contentType: 'application/json',
    headers: CORS_HEADERS,
    body: JSON.stringify(body),
  })
}

export async function fulfillProblem(route: Route, body: unknown, status: number) {
  await route.fulfill({
    status,
    contentType: 'application/problem+json',
    headers: CORS_HEADERS,
    body: JSON.stringify(body),
  })
}

function isCreateBookingRequest(
  value: unknown,
): value is components['schemas']['CreateBookingRequest'] {
  if (typeof value !== 'object' || value === null) return false
  return (
    'roomId' in value &&
    typeof value.roomId === 'string' &&
    'start' in value &&
    typeof value.start === 'string' &&
    'end' in value &&
    typeof value.end === 'string' &&
    'subject' in value &&
    typeof value.subject === 'string' &&
    'expectedAttendees' in value &&
    (typeof value.expectedAttendees === 'number' || typeof value.expectedAttendees === 'string')
  )
}

export function buildCreatedBooking(
  payload: components['schemas']['CreateBookingRequest'],
): components['schemas']['CreateBookingResponse'] {
  const room = mockRooms.find((r) => r.id === payload.roomId) ?? mockRooms[0]
  return {
    id: '44444444-4444-4444-4444-444444444401',
    room: { id: room.id, name: room.name },
    organizer: { id: mockEmployee.id, displayName: mockEmployee.displayName },
    subject: payload.subject,
    expectedAttendees: payload.expectedAttendees,
    start: payload.start,
    end: payload.end,
    status: 'confirmed',
  }
}

export interface SetupMocksOptions {
  /**
   * 覆寫 POST /bookings 的回應；回傳 false 代表沿用預設 201 建立成功回應。
   */
  onCreateBooking?: (
    route: Route,
    request: Request,
    body: components['schemas']['CreateBookingRequest'],
  ) => Promise<boolean | void>
  /** 給了就讓改期一律回這個 409，Booking 不變。 */
  rescheduleConflict?: unknown
}

export interface MockContext {
  unexpectedRequests: string[]
  availableRoomQueries: URLSearchParams[]
  scheduleQueries: { roomId: string; params: URLSearchParams }[]
  myBookingQueries: URLSearchParams[]
  cancelledBookingIds: string[]
  rescheduleRequests: { id: string; body: unknown }[]
  createBookingRequests: {
    headers: Record<string, string>
    body: components['schemas']['CreateBookingRequest']
  }[]
}

export async function setupMocks(page: Page, options: SetupMocksOptions = {}): Promise<MockContext> {
  const ctx: MockContext = {
    unexpectedRequests: [],
    availableRoomQueries: [],
    scheduleQueries: [],
    myBookingQueries: [],
    cancelledBookingIds: [],
    rescheduleRequests: [],
    createBookingRequests: [],
  }
  // 取消和改期會改內容，每個測試用自己的一份
  const myBookings = structuredClone(mockMyBookings)
  const scheduleItems = structuredClone(mockScheduleItems)

  async function failUnexpected(route: Route, request: Request) {
    const entry = `${request.method()} ${request.url()}`
    ctx.unexpectedRequests.push(entry)
    await fulfillJson(route, { detail: `未 mock 的請求：${entry}` }, 500)
  }

  await page.route(`${MOCK_SUPABASE_URL}/**`, async (route) => {
    const request = route.request()
    const method = request.method()
    const { pathname } = new URL(request.url())

    if (method === 'OPTIONS') {
      await route.fulfill({ status: 204, headers: PREFLIGHT_HEADERS })
      return
    }

    if (method === 'POST' && pathname === '/auth/v1/token') {
      await fulfillJson(route, mockSession, 200)
      return
    }

    if (method === 'POST' && pathname === '/auth/v1/logout') {
      await route.fulfill({ status: 204, headers: CORS_HEADERS })
      return
    }

    await failUnexpected(route, request)
  })

  await page.route(`${MOCK_API_BASE_URL}/**`, async (route) => {
    const request = route.request()
    const method = request.method()
    const url = new URL(request.url())

    if (method === 'OPTIONS') {
      await route.fulfill({ status: 204, headers: PREFLIGHT_HEADERS })
      return
    }

    if (method === 'GET' && url.pathname === '/me') {
      await fulfillJson(route, mockEmployee)
      return
    }

    if (method === 'GET' && url.pathname === '/booking-rules') {
      await fulfillJson(route, mockRules)
      return
    }

    if (method === 'GET' && url.pathname === '/equipment') {
      await fulfillJson(route, mockEquipment)
      return
    }

    if (method === 'GET' && url.pathname === '/rooms') {
      await fulfillJson(route, mockRooms)
      return
    }

    if (method === 'GET' && url.pathname === '/rooms/available') {
      ctx.availableRoomQueries.push(new URLSearchParams(url.searchParams))
      await fulfillJson(route, mockAvailableRooms)
      return
    }

    const scheduleRoomId = /^\/rooms\/([^/]+)\/schedule$/.exec(url.pathname)?.[1]
    if (method === 'GET' && scheduleRoomId) {
      ctx.scheduleQueries.push({ roomId: scheduleRoomId, params: new URLSearchParams(url.searchParams) })
      const from = url.searchParams.get('from')
      const to = url.searchParams.get('to')
      const items = scheduleItems
        .filter((i) => i.roomId === scheduleRoomId && overlaps(i.period.start, i.period.end, from, to))
        .map(({ id, period, subject, organizer, status }) => ({ id, period, subject, organizer, status }))
      await fulfillJson(route, items)
      return
    }

    if (method === 'GET' && url.pathname === '/bookings/mine') {
      ctx.myBookingQueries.push(new URLSearchParams(url.searchParams))
      const from = url.searchParams.get('from')
      const to = url.searchParams.get('to')
      const items = myBookings.filter((b) => overlaps(b.start, b.end, from, to))
      const body: components['schemas']['PagedListOfResponse'] = {
        items,
        page: 1,
        pageSize: Number(url.searchParams.get('pageSize') ?? 20),
        totalCount: items.length,
        hasNextPage: false,
        hasPreviousPage: false,
      }
      await fulfillJson(route, body)
      return
    }

    const cancelId = /^\/bookings\/([^/]+)\/cancel$/.exec(url.pathname)?.[1]
    const cancelling = myBookings.find((b) => b.id === cancelId)
    if (method === 'POST' && cancelling) {
      ctx.cancelledBookingIds.push(cancelling.id)
      cancelling.status = 'cancelled'
      cancelling.cancellation = {
        cancelledBy: cancelling.organizer,
        cancelledAt: '2026-11-19T00:00:00Z',
        reason: null,
      }
      await route.fulfill({ status: 200, headers: CORS_HEADERS })
      return
    }

    const rescheduleId = /^\/bookings\/([^/]+)\/reschedule$/.exec(url.pathname)?.[1]
    const rescheduling = scheduleItems.find((i) => i.id === rescheduleId)
    if (method === 'POST' && rescheduling) {
      const body: components['schemas']['RescheduleBookingRequest'] = request.postDataJSON()
      ctx.rescheduleRequests.push({ id: rescheduling.id, body })
      if (options.rescheduleConflict) {
        await fulfillProblem(route, options.rescheduleConflict, 409)
        return
      }
      rescheduling.period = { start: body.start, end: body.end }
      await route.fulfill({ status: 200, headers: CORS_HEADERS })
      return
    }

    if (method === 'POST' && url.pathname === '/bookings') {
      const body: unknown = request.postDataJSON()
      if (!isCreateBookingRequest(body)) {
        await failUnexpected(route, request)
        return
      }
      ctx.createBookingRequests.push({
        headers: await request.allHeaders(),
        body,
      })

      if (options.onCreateBooking) {
        const handled = await options.onCreateBooking(route, request, body)
        if (handled !== false) {
          return
        }
      }

      await fulfillJson(route, buildCreatedBooking(body), 201)
      return
    }

    await failUnexpected(route, request)
  })

  return ctx
}
