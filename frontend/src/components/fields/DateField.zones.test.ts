import { readTimeZone, setTimeZone } from '../../lib/zoneForTest'
import { afterAll, beforeEach, describe, expect, it } from 'vitest'
import { mount } from '@vue/test-utils'
import { createI18n } from 'vue-i18n'
import DateField from './DateField.vue'
import type { FieldMeta } from '../../types/schema'
import en from '../../locales/en'

const i18n = createI18n({ legacy: false, locale: 'en', fallbackLocale: 'en', messages: { en } })
const opts = { global: { plugins: [i18n], stubs: { teleport: true }, renderStubDefaultSlot: true } }
const field = (iface: string): FieldMeta => ({
  name: 'f', label: 'F', required: false, searchable: false, sortable: false,
  readOnly: false, hidden: false, translatable: false, sort: 0, isSystem: false, interface: iface,
} as FieldMeta)

const ZONES = [{ tz: 'Asia/Taipei', offset: -480 }, { tz: 'America/New_York', offset: 300 }] as const
const originalTz = readTimeZone()
afterAll(() => setTimeZone(originalTz))

async function pick(w: ReturnType<typeof mount>, day: string): Promise<void> {
  await w.get('button').trigger('click')
  await w.vm.$nextTick()
  await w.vm.$nextTick()
  await w.get(`[data-value="${day}"]`).trigger('click')
}

describe.each(ZONES)('DateField in $tz', ({ tz, offset }) => {
  beforeEach(() => {
    setTimeZone(tz)
    expect(new Date(2026, 0, 15).getTimezoneOffset()).toBe(offset)
  })

  it('emits UTC midnight of the picked day for a date field', async () => {
    const w = mount(DateField, { props: { field: field('date'), modelValue: '2026-05-01T00:00:00Z' }, ...opts })
    await pick(w, '2026-05-10')
    expect(w.emitted('update:modelValue')?.at(-1)).toEqual(['2026-05-10T00:00:00Z'])
  })

  it('shows the stored UTC day in the picker for a date field', () => {
    const w = mount(DateField, { props: { field: field('date'), modelValue: '2026-05-10T00:00:00Z' }, ...opts })
    const shown = w.findComponent({ name: 'DatePicker' }).props('modelValue') as Date
    expect([shown.getFullYear(), shown.getMonth(), shown.getDate()]).toEqual([2026, 4, 10])
  })

  it('emits the epoch-day UTC time for a typed time', async () => {
    const w = mount(DateField, { props: { field: field('time'), modelValue: '' }, ...opts })
    await w.get('input[type="time"]').setValue('09:00')
    expect(w.emitted('update:modelValue')?.at(-1)).toEqual(['1970-01-01T09:00:00Z'])
  })

  it('shows the stored UTC clock time for a time field', () => {
    const w = mount(DateField, { props: { field: field('time'), modelValue: '1970-01-01T09:00:00Z' }, ...opts })
    expect((w.get('input[type="time"]').element as HTMLInputElement).value).toBe('09:00')
  })

  it('emits null when a time is cleared', async () => {
    const w = mount(DateField, { props: { field: field('time'), modelValue: '1970-01-01T09:00:00Z' }, ...opts })
    await w.get('input[type="time"]').setValue('')
    expect(w.emitted('update:modelValue')?.at(-1)).toEqual([null])
  })

  it('emits nothing on mount, so an unedited value is sent back as loaded', () => {
    for (const [iface, value] of [['date', '2026-05-09T16:00:00Z'], ['time', '2026-05-10T01:00:00Z'], ['dateTime', '2026-05-10T08:30:00Z']] as const) {
      const w = mount(DateField, { props: { field: field(iface), modelValue: value }, ...opts })
      expect(w.emitted('update:modelValue'), iface).toBeUndefined()
    }
  })

  it('keeps a dateTime field an instant in the local zone', async () => {
    const w = mount(DateField, { props: { field: field('dateTime'), modelValue: '2026-05-10T08:30:00Z' }, ...opts })
    const expected = new Date('2026-05-10T08:30:00Z')
    const hh = String(expected.getHours()).padStart(2, '0')
    const mm = String(expected.getMinutes()).padStart(2, '0')
    expect((w.get('input[type="time"]').element as HTMLInputElement).value).toBe(`${hh}:${mm}`)
  })
})
