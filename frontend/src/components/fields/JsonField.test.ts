import { describe, it, expect, afterEach } from 'vitest'
import { config, mount } from '@vue/test-utils'
import { i18n } from '../../i18n'
import JsonField from './JsonField.vue'
import type { FieldMeta } from '../../types/schema'

function field(over: Partial<FieldMeta> & { interface: string }): FieldMeta {
  return { name: 'f', label: 'F', required: false, searchable: false, sortable: false,
    readOnly: false, hidden: false, translatable: false, sort: 0, isSystem: false, ...over } as FieldMeta
}

config.global.plugins = [i18n]

describe('JsonField', () => {
  afterEach(() => { i18n.global.locale.value = 'en' })

  it('words a malformed buffer from the field label in the interface language, never from the engine', async () => {
    for (const [locale, expected] of [['en', 'Payload must be valid JSON.'], ['zh-TW', 'Payload不是有效的 JSON。']] as const) {
      i18n.global.locale.value = locale
      const w = mount(JsonField, { props: { field: field({ interface: 'json', label: 'Payload' }), modelValue: null } })
      await w.get('textarea').setValue('{ not json')
      expect(w.get('.json-error').text()).toBe(expected)
      expect(w.emitted('update:draft')?.at(-1)).toEqual([{ text: '{ not json', error: expected }])
    }
  })


  it('initialises the textarea from the model value (pretty-printed)', () => {
    const w = mount(JsonField, { props: { field: field({ interface: 'json' }), modelValue: { a: 1 } } })
    const ta = w.find('textarea')
    expect((ta.element as HTMLTextAreaElement).value).toContain('"a": 1')
  })

  it('emits the parsed value on valid JSON input', async () => {
    const w = mount(JsonField, { props: { field: field({ interface: 'json' }), modelValue: null } })
    await w.find('textarea').setValue('{"x": [1, 2]}')
    expect(w.emitted('update:modelValue')?.at(-1)).toEqual([{ x: [1, 2] }])
  })

  it('emits null on a blank buffer', async () => {
    const w = mount(JsonField, { props: { field: field({ interface: 'json' }), modelValue: { a: 1 } } })
    await w.find('textarea').setValue('   ')
    expect(w.emitted('update:modelValue')?.at(-1)).toEqual([null])
  })

  it('does not emit and shows an error on malformed JSON', async () => {
    const w = mount(JsonField, { props: { field: field({ interface: 'json' }), modelValue: null } })
    await w.find('textarea').setValue('{ not json')
    expect(w.emitted('update:modelValue')).toBeUndefined()
    expect(w.find('.json-error').exists()).toBe(true)
  })

  it('marks the textarea invalid via aria and announces the error', async () => {
    const w = mount(JsonField, { props: { field: field({ interface: 'json' }), modelValue: { a: 1 } } })
    await w.get('textarea').setValue('{ not json')
    expect(w.get('textarea').attributes('aria-invalid')).toBe('true')
    // The error must be announced, not just coloured — colour alone is not an accessible error signal.
    expect(w.get('.json-error').attributes('role')).toBe('alert')
  })

  // aria-invalid is the only signal an assistive-tech user gets that the buffer is malformed;
  // nothing pins that it also clears once the buffer is fixed, so a regression that leaves it
  // stuck on "true" forever would read as a permanent, unexplained error.
  it('clears aria-invalid once the buffer becomes valid JSON again', async () => {
    const w = mount(JsonField, { props: { field: field({ interface: 'json' }), modelValue: { a: 1 } } })
    await w.get('textarea').setValue('{ not json')
    expect(w.get('textarea').attributes('aria-invalid')).toBe('true')
    await w.get('textarea').setValue('{"a": 2}')
    expect(w.get('textarea').attributes('aria-invalid')).toBe('false')
  })

  // The root element is a wrapper <div>, not the control itself, so ItemForm's <label for>
  // lands on the wrapper and never reaches the textarea unless the textarea carries its own
  // accessible name matching the visible FieldLabel text.
  it('gives the textarea an accessible name matching the field label', () => {
    const w = mount(JsonField, { props: { field: field({ interface: 'json', label: 'Payload' }), modelValue: null } })
    expect(w.get('textarea').attributes('aria-label')).toBe('Payload')
  })

  it('renders the vendored textarea data-slot hook', () => {
    const w = mount(JsonField, { props: { field: field({ interface: 'json' }), modelValue: { a: 1 } } })
    expect(w.find('[data-slot="textarea"]').exists()).toBe(true)
  })

  it('genuinely disables the textarea', () => {
    const w = mount(JsonField, { props: { field: field({ interface: 'json' }), modelValue: { a: 1 }, disabled: true } })
    expect(w.get('textarea').attributes('disabled')).toBe('')
  })

  // A post-mount prop change is the only assertion that distinguishes a prop-driven control from
  // one seeded once and then left alone; ItemFormView's "Reload latest" and the revisions drawer's
  // revert both replace the whole model after mount, so the buffer must follow a model swap too.
  it('reflects a post-mount model replacement', async () => {
    const w = mount(JsonField, { props: { field: field({ interface: 'json' }), modelValue: { a: 1 } } })
    expect((w.get('textarea').element as HTMLTextAreaElement).value).toContain('"a": 1')
    await w.setProps({ modelValue: { b: 2 } })
    expect((w.get('textarea').element as HTMLTextAreaElement).value).toContain('"b": 2')
  })

  describe('draft reporting', () => {
    const jsonField = field({ interface: 'json' })

    it('reports the unparsable text as a draft and leaves the model untouched', async () => {
      const w = mount(JsonField, { props: { field: jsonField, modelValue: { a: 1 } } })
      await w.get('textarea').setValue('{"a":1,}')
      expect(w.emitted('update:modelValue')).toBeUndefined()
      const draft = w.emitted('update:draft')?.at(-1)?.[0] as { text: string; error: string }
      expect(draft.text).toBe('{"a":1,}')
      expect(draft.error).not.toBe('')
    })

    it('withdraws the draft once the text parses again', async () => {
      const w = mount(JsonField, { props: { field: jsonField, modelValue: { a: 1 } } })
      await w.get('textarea').setValue('{"a":1,}')
      await w.get('textarea').setValue('{"a":2}')
      expect(w.emitted('update:draft')?.at(-1)).toEqual([null])
      expect(w.emitted('update:modelValue')?.at(-1)).toEqual([{ a: 2 }])
    })

    it('withdraws the draft when the text is cleared', async () => {
      const w = mount(JsonField, { props: { field: jsonField, modelValue: { a: 1 } } })
      await w.get('textarea').setValue('{')
      await w.get('textarea').setValue('')
      expect(w.emitted('update:draft')?.at(-1)).toEqual([null])
      expect(w.emitted('update:modelValue')?.at(-1)).toEqual([null])
    })

    it('mounts showing the draft text and its error instead of the model', () => {
      const draft = { text: '{"a":1,}', error: 'Unexpected token } in JSON' }
      const w = mount(JsonField, { props: { field: jsonField, modelValue: { a: 1 }, draft } })
      expect((w.get('textarea').element as HTMLTextAreaElement).value).toBe('{"a":1,}')
      expect(w.get('.json-error').text()).toBe('Unexpected token } in JSON')
      expect(w.get('textarea').attributes('aria-invalid')).toBe('true')
    })

    it('shows its own error once, not beside an error the form reports on the field', () => {
      const draft = { text: '{', error: 'Unexpected end of JSON input' }
      const w = mount(JsonField, {
        props: { field: jsonField, modelValue: null, draft },
        attrs: { 'aria-invalid': 'true', 'aria-describedby': 'form-error-id' },
      })
      expect(w.find('.json-error').exists()).toBe(false)
      expect(w.get('textarea').attributes('aria-describedby')).toBe('form-error-id')
    })

    it('points aria-describedby at its own error when the form reports none', async () => {
      const w = mount(JsonField, { props: { field: jsonField, modelValue: null } })
      await w.get('textarea').setValue('{')
      const id = w.get('.json-error').attributes('id')
      expect(w.get('textarea').attributes('aria-describedby')).toBe(id)
    })

    it('drops an unparsable buffer when the form withdraws its draft', async () => {
      const draft = { text: '{', error: 'Unexpected end of JSON input' }
      const w = mount(JsonField, { props: { field: jsonField, modelValue: { a: 1 }, draft } })
      await w.setProps({ draft: null })
      expect((w.get('textarea').element as HTMLTextAreaElement).value).toContain('"a": 1')
      expect(w.find('.json-error').exists()).toBe(false)
    })

    it('keeps a valid buffer when the draft prop stays empty', async () => {
      const w = mount(JsonField, { props: { field: jsonField, modelValue: { a: 1 } } })
      await w.get('textarea').setValue('{"a": 2}')
      await w.setProps({ draft: null })
      expect((w.get('textarea').element as HTMLTextAreaElement).value).toBe('{"a": 2}')
    })

    it('replaces an unparsable buffer when the model is swapped from outside', async () => {
      const w = mount(JsonField, { props: { field: jsonField, modelValue: { a: 1 } } })
      await w.get('textarea').setValue('{')
      await w.setProps({ modelValue: { b: 2 } })
      expect((w.get('textarea').element as HTMLTextAreaElement).value).toContain('"b": 2')
      expect(w.emitted('update:draft')?.at(-1)).toEqual([null])
    })
  })
})
