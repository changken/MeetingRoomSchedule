// Booking 狀態的中文、配色和是否仍佔住時段，會議室時程和我的預約共用。
// 配色走事件的顏色屬性（inline style），不覆寫 FullCalendar 的 CSS；danger 只留給破壞性按鈕。
const solid = (color: string) => ({ backgroundColor: color, borderColor: color, textColor: '#fff' })
const subtle = (theme: string) => ({
  backgroundColor: `var(--bs-${theme}-bg-subtle)`,
  borderColor: `var(--bs-${theme}-border-subtle)`,
  textColor: `var(--bs-${theme}-text-emphasis)`,
})

interface StatusInfo {
  label: string
  colors: ReturnType<typeof subtle>
  // Active Booking（GLOSSARY）：仍然佔住時段
  active: boolean
}

const statuses: Record<string, StatusInfo> = {
  confirmed: { label: '已預約', colors: solid('var(--bs-primary)'), active: true },
  checked_in: { label: '已報到', colors: solid('var(--bs-success)'), active: true },
  cancelled: { label: '已取消', colors: subtle('secondary'), active: false },
  released: { label: '已釋放', colors: subtle('warning'), active: false },
}

export function statusLabel(status: string): string {
  return statuses[status]?.label ?? status
}

export function isActive(status: string): boolean {
  return statusInfo(status).active
}

/** 認不得的狀態當成已預約。 */
export function statusInfo(status: string): StatusInfo {
  return statuses[status] ?? statuses.confirmed
}
