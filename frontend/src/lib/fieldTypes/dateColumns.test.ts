import { afterAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { formatCell } from '../formatCell'
import type { FieldMeta } from '../../types/schema'

const f = (name: string, iface: string): FieldMeta => ({
  name, label: name, interface: iface, required: false, searchable: false, sortable: false,
  readOnly: false, hidden: false, translatable: false, sort: 0, isSystem: false,
} as FieldMeta)

const ZONES = [
  { tz: 'Asia/Taipei', offset: -480 },
  { tz: 'America/New_York', offset: 300 },
  { tz: 'America/Santiago', offset: 180 },
  { tz: 'Pacific/Kiritimati', offset: -840 },
  { tz: 'Pacific/Pago_Pago', offset: 660 },
  { tz: 'Asia/Kolkata', offset: -330 },
] as const
afterAll(() => vi.unstubAllEnvs())

describe.each(ZONES)('date and time list cells in $tz', ({ tz, offset }) => {
  beforeEach(() => {
    vi.stubEnv('TZ', tz)
    expect(new Date(2026, 0, 15).getTimezoneOffset()).toBe(offset)
  })

  it('shows the stored calendar day of a date value', () => {
    expect(formatCell('2026-05-10T00:00:00Z', f('d', 'date'))).toBe('2026-05-10')
  })

  it('shows the stored clock time of a time value', () => {
    expect(formatCell('1970-01-01T09:00:00Z', f('t', 'time'))).toBe('09:00')
    expect(formatCell('1970-01-01T23:59:00Z', f('t', 'time'))).toBe('23:59')
  })

  it('shows a dateTime value in the local zone', () => {
    const d = new Date('2026-05-10T08:30:00Z')
    const p = (n: number): string => String(n).padStart(2, '0')
    const expected = `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())} ${p(d.getHours())}:${p(d.getMinutes())}`
    expect(formatCell('2026-05-10T08:30:00Z', f('x', 'dateTime'))).toBe(expected)
  })

  it('falls back to the raw text for an unparseable value', () => {
    expect(formatCell('nope', f('d', 'date'))).toBe('nope')
  })
})
