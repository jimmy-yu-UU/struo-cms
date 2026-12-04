import { afterAll, beforeEach, describe, expect, it, vi } from 'vitest'
import {
  dayToLocalDate, formatDateValue, formatTimeValue, localDateToDay,
  parseDateValue, parseInstant, parseTimeValue, serializeDateValue, serializeTimeValue,
} from './dateFields'

const ZONES = [
  { tz: 'Asia/Taipei', offset: -480 },
  { tz: 'America/New_York', offset: 300 },
  { tz: 'America/Santiago', offset: 180 },
  { tz: 'Pacific/Kiritimati', offset: -840 },
  { tz: 'Pacific/Pago_Pago', offset: 660 },
  { tz: 'Asia/Kolkata', offset: -330 },
] as const
afterAll(() => vi.unstubAllEnvs())

describe.each(ZONES)('date and time fields in $tz', ({ tz, offset }) => {
  beforeEach(() => {
    vi.stubEnv('TZ', tz)
    // Proves the zone took effect; without it every assertion below would run in the host zone.
    expect(new Date(2026, 0, 15).getTimezoneOffset()).toBe(offset)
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
    for (const iso of ['2026-03-08T00:00:00Z', '2026-09-06T00:00:00Z', '2026-11-01T00:00:00Z', '2026-07-04T00:00:00Z']) {
      const picked = dayToLocalDate(parseDateValue(iso)!)
      expect(serializeDateValue(localDateToDay(picked))).toBe(iso)
    }
  })

  it('round-trips a year below 100 exactly', () => {
    const iso = '0050-03-01T00:00:00Z'
    expect(parseDateValue(iso)).toEqual({ year: 50, month: 3, day: 1 })
    const picked = dayToLocalDate(parseDateValue(iso)!)
    expect(picked.getFullYear()).toBe(50)
    expect(serializeDateValue(localDateToDay(picked))).toBe(iso)
  })

  it('accepts years 1 to 9999 only, as a .NET DateTime does', () => {
    expect(serializeDateValue({ year: 0, month: 1, day: 1 })).toBeNull()
    expect(serializeDateValue({ year: 1, month: 1, day: 1 })).toBe('0001-01-01T00:00:00Z')
    expect(serializeDateValue({ year: 9999, month: 12, day: 31 })).toBe('9999-12-31T00:00:00Z')
  })

  it('serializes a year below 1000 padded to four digits', () => {
    expect(serializeDateValue({ year: 999, month: 12, day: 31 })).toBe('0999-12-31T00:00:00Z')
  })

  it('refuses to serialize a day that does not exist', () => {
    for (const day of [
      { year: 2026, month: 13, day: 1 }, { year: 2026, month: 0, day: 1 }, { year: 2026, month: 2, day: 30 },
      { year: 2027, month: 2, day: 29 }, { year: 10000, month: 1, day: 1 }, { year: -1, month: 1, day: 1 },
      { year: 2026.5, month: 1, day: 1 },
    ]) expect(serializeDateValue(day), JSON.stringify(day)).toBeNull()
    expect(serializeDateValue({ year: 2028, month: 2, day: 29 })).toBe('2028-02-29T00:00:00Z')
  })

  it('refuses a malformed or out-of-range time', () => {
    for (const raw of ['25:99', '24:00', '09:60', '09:00junk', 'x09:00', '9:00', ' 09:00', '09:00:61', '']) {
      expect(serializeTimeValue(raw), raw).toBeNull()
    }
    expect(serializeTimeValue('09:00:30')).toBe('1970-01-01T09:00:00Z')
  })

  it('reads a legacy local-midnight value as its UTC day', () => {
    expect(parseDateValue('2026-05-09T16:00:00Z')).toEqual({ year: 2026, month: 5, day: 9 })
  })

  it('treats a string without a zone as UTC, like the backend', () => {
    expect(parseTimeValue('2026-08-11T14:30:00')).toBe('14:30')
  })

  it('has no local midnight on the Santiago spring-forward day, and still keeps the day', () => {
    const picked = dayToLocalDate({ year: 2026, month: 9, day: 6 })
    expect(localDateToDay(picked)).toEqual({ year: 2026, month: 9, day: 6 })
  })

  it('returns null for empty or unparseable values', () => {
    for (const v of [null, undefined, '', 'nope', 42]) {
      expect(parseDateValue(v)).toBeNull()
      expect(parseTimeValue(v)).toBeNull()
    }
  })
})

describe('parseInstant', () => {
  it('reads a string without a zone as UTC and a string with an offset as that instant', () => {
    expect(parseInstant('2026-08-11T14:30:00')?.toISOString()).toBe('2026-08-11T14:30:00.000Z')
    expect(parseInstant('2026-08-11T14:30:00+08:00')?.toISOString()).toBe('2026-08-11T06:30:00.000Z')
    expect(parseInstant('2026-05-10')?.toISOString()).toBe('2026-05-10T00:00:00.000Z')
    expect(parseInstant('2026-05-10T09:00:00')?.toISOString()).toBe('2026-05-10T09:00:00.000Z')
    expect(parseInstant('2026-05-10 09:00:00')?.toISOString()).toBe('2026-05-10T09:00:00.000Z')
    expect(parseInstant('2026-05-10T09:00:00Z')?.toISOString()).toBe('2026-05-10T09:00:00.000Z')
    expect(parseInstant('nope')).toBeNull()
    expect(parseInstant('')).toBeNull()
  })
})
