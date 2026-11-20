// 409 重疊時後端附上的衝突預約（problem 的 conflictingBooking 欄位，OpenAPI 沒有型別）
export interface ConflictingBooking {
  id: string
  subject: string
  organizer: { displayName: string }
  start: string
  end: string
}

export function conflictingBookingOf(problem: unknown): ConflictingBooking | null {
  const value = (problem as { conflictingBooking?: Partial<ConflictingBooking> } | undefined)?.conflictingBooking
  if (!value || !value.id || !value.start || !value.end || !value.subject || !value.organizer?.displayName) return null
  return value as ConflictingBooking
}
