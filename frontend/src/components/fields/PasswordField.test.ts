import { describe, expect, it } from 'vitest'
import { mount } from '@vue/test-utils'
import { createI18n } from 'vue-i18n'
import FieldInput from './FieldInput.vue'
import PasswordField from './PasswordField.vue'
import { getFieldType } from '../../lib/fieldTypes/registry'
import { parseItemToForm } from '../../lib/parseItemToForm'
import type { CollectionMeta, FieldMeta } from '../../types/schema'
import en from '../../locales/en'

const i18n = createI18n({ legacy: false, locale: 'en', fallbackLocale: 'en', messages: { en } })
const global = { plugins: [i18n] }
const field = (over: Partial<FieldMeta> = {}): FieldMeta => ({
  name: 'secret', label: 'Secret', interface: 'password', required: false, searchable: false,
  sortable: false, readOnly: false, hidden: false, translatable: false, sort: 0, isSystem: false, ...over,
} as FieldMeta)

describe('PasswordField', () => {
  it('is the component the registry uses for the password interface', () => {
    expect(getFieldType('password').component).toBe(PasswordField)
  })

  it('renders a masked input that does not autofill an existing password', () => {
    const w = mount(PasswordField, { props: { field: field(), modelValue: '' }, global })
    const input = w.get('input')
    expect(input.attributes('type')).toBe('password')
    expect(input.attributes('autocomplete')).toBe('new-password')
  })

  it('round-trips the value through v-model', async () => {
    const w = mount(PasswordField, { props: { field: field(), modelValue: 'abc' }, global })
    expect((w.get('input').element as HTMLInputElement).value).toBe('abc')
    await w.get('input').setValue('abcd')
    expect(w.emitted('update:modelValue')?.at(-1)).toEqual(['abcd'])
  })

  it('binds maxlength from the field', () => {
    const w = mount(PasswordField, { props: { field: field({ maxLength: 64 }), modelValue: '' }, global })
    expect(w.get('input').attributes('maxlength')).toBe('64')
  })

  it('disables the input and the reveal toggle', () => {
    const w = mount(PasswordField, { props: { field: field(), modelValue: '', disabled: true }, global })
    expect(w.get('input').attributes('disabled')).toBeDefined()
    expect(w.get('button').attributes('disabled')).toBeDefined()
  })

  it('puts the id and aria attributes from FieldInput on the input', () => {
    const w = mount(FieldInput, {
      props: { field: field(), modelValue: '', id: 'pw' },
      attrs: { 'aria-invalid': 'true', 'aria-describedby': 'pw-err' },
      global,
    })
    const input = w.get('input')
    expect(input.attributes('id')).toBe('pw')
    expect(input.attributes('aria-invalid')).toBe('true')
    expect(input.attributes('aria-describedby')).toBe('pw-err')
  })

  it('keeps the label association through a for/id pair', () => {
    const host = document.createElement('div')
    document.body.appendChild(host)
    const w = mount(FieldInput, { props: { field: field(), modelValue: '', id: 'pw2' }, global, attachTo: host })
    const label = document.createElement('label')
    label.htmlFor = 'pw2'
    host.prepend(label)
    expect(label.control).toBe(w.get('input').element)
  })

  it('starts empty even when the loaded item carries a value', () => {
    const meta: CollectionMeta = { name: 'vault', label: 'Vault', relations: [], fields: [field({ name: 'secret' })] }
    const model = parseItemToForm(meta, { secret: 'stored-value' }, [])
    expect(model.shared.secret).toBe('')
    const w = mount(FieldInput, { props: { field: field(), modelValue: model.shared.secret }, global })
    expect((w.get('input').element as HTMLInputElement).value).toBe('')
  })

  it('is disabled when the field is read-only', () => {
    const w = mount(FieldInput, { props: { field: field({ readOnly: true }), modelValue: '' }, global })
    expect(w.get('input').attributes('disabled')).toBeDefined()
  })
})
