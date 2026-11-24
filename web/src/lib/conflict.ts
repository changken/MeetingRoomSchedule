// 409 重疊時後端附上的衝突預約（problem 的 conflictingBooking 欄位，OpenAPI 沒有型別）
export interface ConflictingBooking {
  id: string
  subject: string
  organizer: { displayName: string }
  start: string
  end: string
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null
}

function isNonEmptyString(value: unknown): value is string {
  return typeof value === 'string' && value !== ''
}

function isConflictingBooking(value: unknown): value is ConflictingBooking {
  return (
    isRecord(value) &&
    isNonEmptyString(value.id) &&
    isNonEmptyString(value.subject) &&
    isNonEmptyString(value.start) &&
    isNonEmptyString(value.end) &&
    isRecord(value.organizer) &&
    isNonEmptyString(value.organizer.displayName)
  )
}

export function conflictingBookingOf(problem: unknown): ConflictingBooking | null {
  if (!isRecord(problem)) return null
  return isConflictingBooking(problem.conflictingBooking) ? problem.conflictingBooking : null
}
