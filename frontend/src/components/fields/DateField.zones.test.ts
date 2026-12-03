import { afterAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { mount } from '@vue/test-utils'
import { createI18n } from 'vue-i18n'
import DateField from './DateField.vue'
import type { CollectionMeta, FieldMeta } from '../../types/schema'
import { parseItemToForm } from '../../lib/parseItemToForm'
import { buildItemPayload } from '../../lib/buildItemPayload'
import { isDirty, snapshotModel } from '../../lib/formDirty'
import en from '../../locales/en'

const i18n = createI18n({ legacy: false, locale: 'en', fallbackLocale: 'en', messages: { en } })
const opts = { global: { plugins: [i18n], stubs: { teleport: true }, renderStubDefaultSlot: true } }
const field = (iface: string, name = 'f'): FieldMeta => ({
  name, label: 'F', required: false, searchable: false, sortable: false,
  readOnly: false, hidden: false, translatable: false, sort: 0, isSystem: false, interface: iface,
} as FieldMeta)

// Santiago springs forward at 24:00 on the first Sunday of September 2026, so the day the tests pick
// there has no local midnight; Kiritimati (UTC+14) and Pago_Pago (UTC-11) are the extreme offsets.
const ZONES = [
  { tz: 'Asia/Taipei', offset: -480 },
  { tz: 'America/New_York', offset: 300 },
  { tz: 'America/Santiago', offset: 180 },
  { tz: 'Pacific/Kiritimati', offset: -840 },
  { tz: 'Pacific/Pago_Pago', offset: 660 },
  { tz: 'Asia/Kolkata', offset: -330 },
] as const
afterAll(() => vi.unstubAllEnvs())

async function pick(w: ReturnType<typeof mount>, day: string): Promise<void> {
  await w.get('button').trigger('click')
  await w.vm.$nextTick()
  await w.vm.$nextTick()
  await w.get(`[data-value="${day}"]`).trigger('click')
}

const pickerDay = (w: ReturnType<typeof mount>): number[] => {
  const shown = w.findComponent({ name: 'DatePicker' }).props('modelValue') as Date
  return [shown.getFullYear(), shown.getMonth() + 1, shown.getDate()]
}

const timeValue = (w: ReturnType<typeof mount>): string =>
  (w.get('input[type="time"]').element as HTMLInputElement).value

describe.each(ZONES)('DateField in $tz', ({ tz, offset }) => {
  beforeEach(() => {
    vi.stubEnv('TZ', tz)
    expect(new Date(2026, 0, 15).getTimezoneOffset()).toBe(offset)
  })

  it('emits UTC midnight of the picked day for a date field', async () => {
    const w = mount(DateField, { props: { field: field('date'), modelValue: '2026-05-01T00:00:00Z' }, ...opts })
    await pick(w, '2026-05-10')
    expect(w.emitted('update:modelValue')?.at(-1)).toEqual(['2026-05-10T00:00:00Z'])
  })

  it('picks, serializes, parses and displays the same day, including a day with no local midnight', async () => {
    for (const [start, picked] of [
      ['2026-09-01T00:00:00Z', '2026-09-06'], ['2026-05-01T00:00:00Z', '2026-05-10'], ['2026-12-01T00:00:00Z', '2026-12-31'],
    ] as const) {
      const w = mount(DateField, { props: { field: field('date'), modelValue: start }, ...opts })
      await pick(w, picked)
      const wire = w.emitted('update:modelValue')!.at(-1)![0] as string
      expect(wire).toBe(`${picked}T00:00:00Z`)
      await w.setProps({ modelValue: wire })
      const [y, m, d] = picked.split('-').map(Number)
      // The picker's own local-calendar day is asserted rather than its formatted text: the vendored
      // DateFormatter caches its Intl formatter, which fixes the zone it was first built in.
      expect(pickerDay(w), `${tz} ${picked}`).toEqual([y, m, d])
    }
  })

  it('shows the stored UTC day in the picker for a date field', () => {
    const w = mount(DateField, { props: { field: field('date'), modelValue: '2026-05-10T00:00:00Z' }, ...opts })
    expect(pickerDay(w)).toEqual([2026, 5, 10])
  })

  it('emits the epoch-day UTC time for a typed time, and shows it back', async () => {
    const w = mount(DateField, { props: { field: field('time'), modelValue: '' }, ...opts })
    for (const typed of ['09:00', '00:00', '23:59']) {
      await w.get('input[type="time"]').setValue(typed)
      const wire = w.emitted('update:modelValue')!.at(-1)![0]
      expect(wire).toBe(`1970-01-01T${typed}:00Z`)
      await w.setProps({ modelValue: wire })
      expect(timeValue(w)).toBe(typed)
    }
  })

  it('emits null when a time is cleared', async () => {
    const w = mount(DateField, { props: { field: field('time'), modelValue: '1970-01-01T09:00:00Z' }, ...opts })
    await w.get('input[type="time"]').setValue('')
    expect(w.emitted('update:modelValue')?.at(-1)).toEqual([null])
  })

  it('keeps a dateTime field an instant in the local zone', () => {
    const w = mount(DateField, { props: { field: field('dateTime'), modelValue: '2026-05-10T08:30:00Z' }, ...opts })
    const expected = new Date('2026-05-10T08:30:00Z')
    const hh = String(expected.getHours()).padStart(2, '0')
    const mm = String(expected.getMinutes()).padStart(2, '0')
    expect(timeValue(w)).toBe(`${hh}:${mm}`)
  })

  // Defensive inputs: no throw and no emit on mount; the value shows empty or as the backend reads it.
  it('shows a Date object handed to a date or time field by its UTC day and clock time', () => {
    const at = new Date('2026-05-10T09:30:00Z')
    const d = mount(DateField, { props: { field: field('date'), modelValue: at }, ...opts })
    expect(pickerDay(d)).toEqual([2026, 5, 10])
    const t = mount(DateField, { props: { field: field('time'), modelValue: at }, ...opts })
    expect(timeValue(t)).toBe('09:30')
    expect(d.emitted('update:modelValue')).toBeUndefined()
    expect(t.emitted('update:modelValue')).toBeUndefined()
  })

  it('shows empty for a blank, unparseable or invalid-Date value on a date or time field', () => {
    for (const iface of ['date', 'time']) {
      for (const bad of ['', 'nope', null, undefined, 12, new Date(Number.NaN)]) {
        const w = mount(DateField, { props: { field: field(iface), modelValue: bad }, ...opts })
        if (iface === 'date') expect(w.findComponent({ name: 'DatePicker' }).props('modelValue')).toBeNull()
        else expect(timeValue(w)).toBe('')
        expect(w.emitted('update:modelValue')).toBeUndefined()
      }
    }
  })

  it('reads a zone-less string on a dateTime field as UTC, the way the backend does', () => {
    const w = mount(DateField, { props: { field: field('dateTime'), modelValue: '2026-08-11T14:30:00' }, ...opts })
    const expected = new Date('2026-08-11T14:30:00Z')
    expect(w.findComponent({ name: 'DatePicker' }).props('modelValue')).toEqual(expected)
    expect(w.emitted('update:modelValue')).toBeUndefined()
  })

  it('loads, shows and saves an untouched date, time and dateTime exactly as loaded', () => {
    const fields = [field('date', 'day'), field('time', 'clock'), field('time', 'clockSeconds'), field('dateTime', 'at')]
    const meta = { name: 'Thing', fields, relations: [] } as unknown as CollectionMeta
    const loaded: Record<string, string> = {
      day: '2026-05-09T16:00:00Z', // a legacy local-midnight value
      clock: '2026-05-10T01:00:00Z',
      clockSeconds: '1970-01-01T09:00:30Z', // non-zero seconds
      at: '2026-05-10T08:30:00Z',
    }
    const model = parseItemToForm(meta, { id: '1', ...loaded }, [])
    const baseline = snapshotModel(model)
    for (const f of fields) {
      const w = mount(DateField, { props: { field: f, modelValue: model.shared[f.name] }, ...opts })
      expect(w.emitted('update:modelValue'), f.name).toBeUndefined()
    }
    expect(isDirty(baseline, model)).toBe(false)
    expect(buildItemPayload(meta, model, [], 'update')).toMatchObject(loaded)
  })
})
