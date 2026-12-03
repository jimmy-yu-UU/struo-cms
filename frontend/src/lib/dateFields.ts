// The `date` and `time` field interfaces are time-zone independent: a date is a calendar day and a
// time is a clock time, both carried as UTC date-times so the backend's DateTime column accepts them.
//   date -> `YYYY-MM-DDT00:00:00Z`   (UTC midnight of the calendar day)
//   time -> `1970-01-01THH:mm:00Z`   (UTC clock time on the epoch day)
// Reading uses UTC getters only, so every editor sees the same day or clock time. A string without
// a zone designator is read as UTC, the way the backend reads it.

export interface CalendarDay {
  readonly year: number
  readonly month: number // 1-12
  readonly day: number
}

const ZONE_SUFFIX = /(?:Z|[+-]\d{2}:?\d{2})$/i
const pad = (n: number, width = 2): string => String(n).padStart(width, '0')

function toInstant(wire: unknown): Date | null {
  if (wire instanceof Date) return Number.isNaN(wire.getTime()) ? null : wire
  if (typeof wire !== 'string' || wire.trim() === '') return null
  const text = wire.trim()
  const d = new Date(ZONE_SUFFIX.test(text) ? text : `${text}Z`)
  return Number.isNaN(d.getTime()) ? null : d
}

export function parseDateValue(wire: unknown): CalendarDay | null {
  const d = toInstant(wire)
  return d ? { year: d.getUTCFullYear(), month: d.getUTCMonth() + 1, day: d.getUTCDate() } : null
}

export function serializeDateValue(day: CalendarDay): string {
  return `${pad(day.year, 4)}-${pad(day.month)}-${pad(day.day)}T00:00:00Z`
}

/** The clock time as `HH:mm`, the value an `<input type="time">` speaks. */
export function parseTimeValue(wire: unknown): string | null {
  const d = toInstant(wire)
  return d ? `${pad(d.getUTCHours())}:${pad(d.getUTCMinutes())}` : null
}

/** `raw` is an `<input type="time">` value (`HH:mm` or `HH:mm:ss`); blank or malformed yields null. */
export function serializeTimeValue(raw: string): string | null {
  const m = /^(\d{2}):(\d{2})/.exec(raw)
  return m ? `1970-01-01T${m[1]}:${m[2]}:00Z` : null
}

/** `YYYY-MM-DD` for read-only display, or null when the value has no day. */
export function formatDateValue(wire: unknown): string | null {
  const day = parseDateValue(wire)
  return day ? `${pad(day.year, 4)}-${pad(day.month)}-${pad(day.day)}` : null
}

export function formatTimeValue(wire: unknown): string | null {
  return parseTimeValue(wire)
}

/** The picker works in the editor's local calendar; this is local midnight of the same day. */
export function dayToLocalDate(day: CalendarDay): Date {
  return new Date(day.year, day.month - 1, day.day)
}

export function localDateToDay(d: Date): CalendarDay {
  return { year: d.getFullYear(), month: d.getMonth() + 1, day: d.getDate() }
}
