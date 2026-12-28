import { endOptions, startOptions, type BookingRules } from './slots'

// 找空房的條件和網址 query 互轉。網址的值是不可信的輸入：
// 格式不對、不在選項裡的值一律忽略，改用預設值，不報錯。真正的把關仍在後端。
export interface SearchState {
  date: string
  start: string
  end: string
  attendees: number
  equipment: string[]
}

type Query = Record<string, unknown>

function first(value: unknown): string {
  const v = Array.isArray(value) ? value[0] : value
  return typeof v === 'string' ? v : ''
}

export function isRealDate(value: string): boolean {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(value)) return false
  const d = new Date(`${value}T00:00:00Z`)
  return !Number.isNaN(d.getTime()) && d.toISOString().startsWith(value)
}

export function parseSearchQuery(
  query: Query,
  rules: BookingRules,
  knownEquipment: string[],
  today: string,
): SearchState {
  const date = isRealDate(first(query.date)) ? first(query.date) : today

  const startRaw = first(query.start)
  const start = startOptions(rules).includes(startRaw) ? startRaw : ''
  const endRaw = first(query.end)
  const end = start && endOptions(rules, start).includes(endRaw) ? endRaw : ''

  const attendeesRaw = Number(first(query.attendees))
  const attendees = Number.isInteger(attendeesRaw) && attendeesRaw >= 1 ? attendeesRaw : 1

  const rawEquipment = Array.isArray(query.equipment) ? query.equipment : [query.equipment]
  const equipment = [...new Set(rawEquipment.filter((c): c is string => typeof c === 'string'))].filter((c) =>
    knownEquipment.includes(c),
  )

  return { date, start, end, attendees, equipment }
}

export function toSearchQuery(state: SearchState): Record<string, string | string[]> {
  return {
    date: state.date,
    start: state.start,
    end: state.end,
    attendees: String(state.attendees),
    ...(state.equipment.length > 0 ? { equipment: state.equipment } : {}),
  }
}
