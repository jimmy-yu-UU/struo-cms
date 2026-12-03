import { readTimeZone, setTimeZone } from './zoneForTest'
import { afterAll, beforeEach, describe, expect, it } from 'vitest'
import {
  dayToLocalDate, formatDateValue, formatTimeValue, localDateToDay,
  parseDateValue, parseTimeValue, serializeDateValue, serializeTimeValue,
} from './dateFields'

const ZONES = [{ tz: 'Asia/Taipei' }, { tz: 'America/New_York' }] as const
const originalTz = readTimeZone()
afterAll(() => setTimeZone(originalTz))

describe.each(ZONES)('date and time fields in $tz', ({ tz }) => {
  beforeEach(() => {
    setTimeZone(tz)
    // Proves the zone took effect; without it every assertion below would run in the host zone.
    const expected = tz === 'Asia/Taipei' ? -480 : 300
    expect(new Date(2026, 0, 15).getTimezoneOffset()).toBe(expected)
  })

  it('serializes a picked day to UTC midnight', () => {
    expect(serializeDateValue({ year: 2026, month: 5, day: 10 })).toBe('2026-05-10T00:00:00Z')
    expect(serializeDateValue(localDateToDay(new Date(2026, 4, 10)))).toBe('2026-05-10T00:00:00Z')
  })

  it('serializes a typed time onto 1970-01-01 UTC', () => {
    expect(serializeTimeValue('09:00')).toBe('1970-01-01T09:00:00Z')
    expect(serializeTimeValue('00:00')).toBe('1970-01-01T00:00:00Z')
    expect(serializeTimeValue('23:59')).toBe('1970-01-01T23:59:00Z')
    expect(serializeTimeValue('')).toBeNull()
  })

  it('parses a date value to the same calendar day', () => {
    expect(parseDateValue('2026-05-10T00:00:00Z')).toEqual({ year: 2026, month: 5, day: 10 })
    expect(formatDateValue('2026-05-10T00:00:00Z')).toBe('2026-05-10')
  })

  it('parses a time value to the same clock time whatever the date part', () => {
    expect(parseTimeValue('1970-01-01T09:00:00Z')).toBe('09:00')
    expect(parseTimeValue('2026-05-10T23:59:00Z')).toBe('23:59')
    expect(parseTimeValue('1970-01-01T00:00:00Z')).toBe('00:00')
    expect(formatTimeValue('1970-01-01T09:00:00Z')).toBe('09:00')
  })

  it('round-trips a date and a time unchanged', () => {
    const date = '2026-05-10T00:00:00Z'
    expect(serializeDateValue(parseDateValue(date)!)).toBe(date)
    const time = '1970-01-01T14:05:00Z'
    expect(serializeTimeValue(parseTimeValue(time)!)).toBe(time)
  })

  it('round-trips through the picker date on a DST day', () => {
    for (const iso of ['2026-03-08T00:00:00Z', '2026-11-01T00:00:00Z', '2026-07-04T00:00:00Z']) {
      const picked = dayToLocalDate(parseDateValue(iso)!)
      expect(serializeDateValue(localDateToDay(picked))).toBe(iso)
    }
  })

  it('reads a legacy local-midnight value as its UTC day', () => {
    expect(parseDateValue('2026-05-09T16:00:00Z')).toEqual({ year: 2026, month: 5, day: 9 })
  })

  it('treats a string without a zone as UTC, like the backend', () => {
    expect(parseTimeValue('2026-08-11T14:30:00')).toBe('14:30')
  })

  it('returns null for empty or unparseable values', () => {
    for (const v of [null, undefined, '', 'nope', 42]) {
      expect(parseDateValue(v)).toBeNull()
      expect(parseTimeValue(v)).toBeNull()
    }
  })
})
