import { expect, test, type Locator, type Page } from '@playwright/test'
import { mockRooms, setupMocks, type MockContext } from './mocks'

// 用合歡（清單裡的第二間），避免帶入的會議室剛好是第一個選項而誤過
const ROOM = mockRooms[1]

// 週格線整個放進畫面：拖拉途中不會因為靠近邊緣而自動捲動
test.use({ viewport: { width: 1280, height: 1600 } })

let mocks: MockContext

test.beforeEach(async ({ page }) => {
  // 固定在 2026-11-19 08:00（台北時間，週四）
  await page.clock.setFixedTime(new Date('2026-11-19T00:00:00Z'))
  mocks = await setupMocks(page)
  await page.goto('/')
  await page.getByRole('button', { name: '員工（Alice）' }).click()
  await expect(page.getByRole('heading', { name: '找會議室' })).toBeVisible()
})

test.afterEach(() => {
  expect(mocks.unexpectedRequests).toEqual([])
})

// 週格線載入完、預約畫出來之後才量座標
async function openSchedule(page: Page) {
  await page.getByTestId('room-list').getByRole('listitem').filter({ hasText: ROOM.name }).getByRole('link', { name: '看時程' }).click()
  await expect(page.getByRole('heading', { name: ROOM.name })).toBeVisible()
  await expect(event(page, '週會')).toBeVisible()
}

function event(page: Page, title: string): Locator {
  return page.locator('.fc-event').filter({ hasText: title })
}

// FullCalendar 沒有「某天某格」的元素：x 取那一天的欄，y 取那個時間的列
async function cellCenter(page: Page, date: string, time: string) {
  const column = await page.locator(`td.fc-timegrid-col[data-date="${date}"]`).boundingBox()
  const row = await page.locator(`.fc-timegrid-slot-lane[data-time="${time}:00"]`).boundingBox()
  if (!column || !row) throw new Error(`週格線上找不到 ${date} ${time}`)
  return { x: column.x + column.width / 2, y: row.y + row.height / 2 }
}

// 用真的滑鼠從第一格拖到最後一格；最後一格本身也算在選取範圍內
async function drag(page: Page, date: string, firstSlot: string, lastSlot: string) {
  const from = await cellCenter(page, date, firstSlot)
  const to = await cellCenter(page, date, lastSlot)
  await page.mouse.move(from.x, from.y)
  await page.mouse.down()
  await page.mouse.move(to.x, to.y, { steps: 8 })
  await page.mouse.up()
}

async function expectBookingForm(page: Page, date: string, start: string, end: string) {
  await expect(page.getByRole('heading', { name: '建立預約' })).toBeVisible()
  const url = new URL(page.url())
  expect(url.pathname).toBe('/bookings/new')
  expect(Object.fromEntries(url.searchParams)).toEqual({ roomId: ROOM.id, date, start, end })
  await expect(page.getByTestId('room')).toHaveValue(ROOM.id)
  await expect(page.getByTestId('period-date')).toHaveValue(date)
  await expect(page.getByTestId('period-start')).toHaveValue(start)
  await expect(page.getByTestId('period-end')).toHaveValue(end)
}

test.describe('會議室時程週檢視（mock）', () => {
  test('拖拉空白時段帶入會議室、日期、開始和結束到建立預約', async ({ page }) => {
    await openSchedule(page)

    await drag(page, '2026-11-20', '10:15', '11:30')

    await expectBookingForm(page, '2026-11-20', '10:15', '11:45')
  })

  test('拖拉已經過去的時段不會跳轉', async ({ page }) => {
    await openSchedule(page)
    const scheduleUrl = page.url()

    // 週三比固定的「現在」早
    await drag(page, '2026-11-18', '10:00', '10:45')
    expect(page.url()).toBe(scheduleUrl)

    // 同一個畫面拖得動未來的時段，代表上面不是因為拖拉本身失效
    await drag(page, '2026-11-20', '10:00', '10:45')
    await expectBookingForm(page, '2026-11-20', '10:00', '11:00')
  })

  test('單擊空白格不會跳轉，要拖拉才帶到建立預約', async ({ page }) => {
    await openSchedule(page)
    const scheduleUrl = page.url()
    const cell = await cellCenter(page, '2026-11-20', '10:00')

    await page.mouse.click(cell.x, cell.y)
    expect(page.url()).toBe(scheduleUrl)

    // 接著拖另一段：表單帶到的是拖拉的值，代表上面那一下單擊沒有先跳走
    await drag(page, '2026-11-20', '13:00', '13:45')
    await expectBookingForm(page, '2026-11-20', '13:00', '14:00')
  })

  test('切換週會用新的日期範圍重新查詢，點預約看詳細內容', async ({ page }) => {
    await openSchedule(page)
    await expect(page.getByTestId('week-label')).toHaveText('2026-11-16 – 2026-11-22')

    await page.getByTestId('next-week').click()

    await expect(page.getByTestId('week-label')).toHaveText('2026-11-23 – 2026-11-29')
    await expect(event(page, '面試')).toBeVisible()
    await expect(event(page, '週會')).toHaveCount(0)
    expect(new URL(page.url()).searchParams.get('date')).toBe('2026-11-26')
    expect(mocks.scheduleQueries.map((q) => [q.roomId, q.params.get('from'), q.params.get('to')])).toEqual([
      [ROOM.id, '2026-11-16', '2026-11-23'],
      [ROOM.id, '2026-11-23', '2026-11-30'],
    ])

    await event(page, '面試').click()

    const modal = page.getByTestId('modal')
    await expect(modal).toContainText('面試')
    await expect(modal).toContainText(ROOM.name)
    await expect(modal).toContainText('2026-11-24 10:00–11:00')
    await expect(modal).toContainText('Bob')
  })
})

test.describe('拖拉既有預約改期（mock）', () => {
  const WEEKLY = '66666666-6666-6666-6666-666666666601'
  // 週會原本是週五 15:00–16:00；抓著 15:30 那一格拖到週四 10:30，變成週四 10:00–11:00
  async function moveWeekly(page: Page) {
    const from = await cellCenter(page, '2026-11-20', '15:30')
    const to = await cellCenter(page, '2026-11-19', '10:30')
    await page.mouse.move(from.x, from.y)
    await page.mouse.down()
    await page.mouse.move(to.x, to.y, { steps: 8 })
    await page.mouse.up()
  }
  const inColumn = (page: Page, date: string) =>
    page.locator(`td.fc-timegrid-col[data-date="${date}"] .fc-event`).filter({ hasText: '週會' })

  test('拖到新時段，確認後送出並顯示在新位置', async ({ page }) => {
    await openSchedule(page)

    await moveWeekly(page)

    // 只有確認對話框，放開那一下不會另外點開預約詳細內容
    const modal = page.getByTestId('modal')
    await expect(modal).toHaveCount(1)
    await expect(page.getByTestId('move-from')).toHaveText('2026-11-20 15:00–16:00')
    await expect(page.getByTestId('move-to')).toHaveText('2026-11-19 10:00–11:00')
    await expect(inColumn(page, '2026-11-19')).toBeVisible()
    expect(mocks.rescheduleRequests).toEqual([])

    await page.getByTestId('move-confirm').click()

    await expect(modal).toHaveCount(0)
    await expect.poll(() => mocks.scheduleQueries.length).toBe(2)
    await expect(inColumn(page, '2026-11-19')).toContainText('10:00')
    await expect(inColumn(page, '2026-11-20')).toHaveCount(0)
    expect(mocks.rescheduleRequests).toEqual([
      {
        id: WEEKLY,
        body: { roomId: ROOM.id, start: '2026-11-19T02:00:00.000Z', end: '2026-11-19T03:00:00.000Z', expectedAttendees: null },
      },
    ])
  })

  test('放開後按 Esc 回到原位，不送出', async ({ page }) => {
    await openSchedule(page)
    await moveWeekly(page)
    await expect(page.getByTestId('move-confirm')).toBeVisible()

    await page.keyboard.press('Escape')

    await expect(page.getByTestId('modal')).toHaveCount(0)
    await expect(inColumn(page, '2026-11-20')).toContainText('15:00')
    expect(mocks.rescheduleRequests).toEqual([])
  })

  test('409 時方塊回到原位，對話框顯示擋住的預約，按 Esc 關閉', async ({ page }) => {
    // 較晚註冊的 route 先執行，蓋過 beforeEach 的那一份
    mocks = await setupMocks(page, {
      rescheduleConflict: {
        detail: '該時段已被預約',
        conflictingBooking: {
          id: '66666666-6666-6666-6666-666666666609',
          subject: '客戶訪談',
          organizer: { id: '11111111-1111-1111-1111-111111111112', displayName: 'Bob' },
          start: '2026-11-19T02:30:00Z',
          end: '2026-11-19T03:30:00Z',
        },
      },
    })
    await openSchedule(page)
    await moveWeekly(page)

    await page.getByTestId('move-confirm').click()

    const error = page.getByTestId('move-error')
    await expect(error).toContainText('該時段已被預約')
    await expect(error).toContainText('2026-11-19 10:30–11:30')
    await expect(error).toContainText('客戶訪談')
    await expect(error).toContainText('Bob')
    await expect(inColumn(page, '2026-11-20')).toContainText('15:00')
    await expect(inColumn(page, '2026-11-19')).toHaveCount(0)
    expect(mocks.rescheduleRequests).toHaveLength(1)
    await expect(page.getByTestId('move-form')).toBeVisible()

    await page.keyboard.press('Escape')
    await expect(page.getByTestId('modal')).toHaveCount(0)
  })
})

test.describe('我的預約週檢視（mock）', () => {
  test('在週檢視點預約取消後顯示已取消，可以隱藏已取消的預約', async ({ page }) => {
    await page.getByTestId('nav-my-bookings').click()

    const active = event(page, `${mockRooms[0].name}・專案檢討`)
    const cancelled = event(page, `${mockRooms[1].name}・讀書會`)
    await expect(active).toBeVisible()
    await expect(cancelled).toBeVisible()
    expect(mocks.myBookingQueries[0].get('from')).toBe('2026-11-16')
    expect(mocks.myBookingQueries[0].get('to')).toBe('2026-11-23')

    await active.click()
    const modal = page.getByTestId('modal')
    await expect(modal).toContainText('2026-11-20 14:00–15:00')
    await modal.getByTestId('cancel').click()
    await page.getByTestId('cancel-confirm').click()

    await expect(modal).toHaveCount(0)
    await expect(active).toHaveClass(/text-decoration-line-through/)
    expect(mocks.cancelledBookingIds).toEqual(['77777777-7777-7777-7777-777777777701'])
    await active.click()
    await expect(modal).toContainText('已取消')
    await modal.getByTestId('modal-close').click()

    await page.getByTestId('hide-inactive').check()

    await expect(active).toHaveCount(0)
    await expect(cancelled).toHaveCount(0)
    expect(new URL(page.url()).searchParams.get('hideInactive')).toBe('1')
  })
})
