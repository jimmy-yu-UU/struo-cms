import { readTimeZone, setTimeZone } from '../zoneForTest'
import { afterAll, beforeEach, describe, expect, it } from 'vitest'
import { getFieldType } from './registry'
import { formatCell } from '../formatCell'
import { parseItemToForm } from '../parseItemToForm'
import { buildItemPayload } from '../buildItemPayload'
import { isDirty, snapshotModel } from '../formDirty'
import type { CollectionMeta, FieldMeta } from '../../types/schema'

const f = (name: string, iface: string): FieldMeta => ({
  name, label: name, interface: iface, required: false, searchable: false, sortable: false,
  readOnly: false, hidden: false, translatable: false, sort: 0, isSystem: false,
} as FieldMeta)

const ZONES = [{ tz: 'Asia/Taipei', offset: -480 }, { tz: 'America/New_York', offset: 300 }] as const
const originalTz = readTimeZone()
afterAll(() => setTimeZone(originalTz))

describe.each(ZONES)('date and time list cells in $tz', ({ tz, offset }) => {
  beforeEach(() => {
    setTimeZone(tz)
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

  it('loads and saves an unedited date, time and dateTime unchanged and not dirty', () => {
    const fields = [f('day', 'date'), f('clock', 'time'), f('at', 'dateTime')]
    const meta = { name: 'Thing', fields, relations: [] } as unknown as CollectionMeta
    const loaded = {
      id: '1', day: '2026-05-09T16:00:00Z', clock: '2026-05-10T01:00:00Z', at: '2026-05-10T08:30:00Z',
    }
    const model = parseItemToForm(meta, loaded, [])
    const baseline = snapshotModel(model)
    expect(isDirty(baseline, model)).toBe(false)
    for (const field of fields) {
      expect(getFieldType(field.interface).serialize(model.shared[field.name], field)).toBe(loaded[field.name as 'day'])
    }
    expect(buildItemPayload(meta, model, [], 'update')).toMatchObject({
      day: loaded.day, clock: loaded.clock, at: loaded.at,
    })
  })
})
