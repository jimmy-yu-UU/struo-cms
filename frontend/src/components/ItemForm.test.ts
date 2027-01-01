import { describe, it, expect, vi } from 'vitest'
import { mount, flushPromises } from '@vue/test-utils'
import { createI18n } from 'vue-i18n'
import ItemForm from './ItemForm.vue'
import RelationInput from './fields/RelationInput.vue'
import type { CollectionMeta, FieldMeta, LanguageInfo } from '../types/schema'
import type { FormModel } from '../types/itemForm'

// A failed save asks the form to bring its errors into view; setting the error props alone does not.
async function reveal(w: { vm: unknown }): Promise<void> {
  await (w.vm as { revealErrors: () => Promise<void> }).revealErrors()
}

const i18n = createI18n({
  legacy: false, locale: 'en', fallbackLocale: 'en',
  messages: { en: { itemForm: {
    translatableBadge: 'Per language',
    translatableBadgeHint: 'One value per language.',
    targetUnreadable: 'No read on {target}',
    writeOnlyKeepHint: 'Leave blank to keep the stored value.',
    localeComplete: 'Has content', localeIncomplete: 'No content yet', tabHasErrors: 'has errors',
  } } },
})
type ItemFormProps = InstanceType<typeof ItemForm>['$props']
function mountForm(props: Record<string, unknown>, extraStubs: Record<string, unknown> = {}) {
  return mount(ItemForm, { props: props as unknown as ItemFormProps, global: { plugins: [i18n], stubs: { ...stubs, ...extraStubs } } })
}

function field(name: string, over: Partial<FieldMeta> = {}): FieldMeta {
  return { name, label: name, interface: 'text', required: false, searchable: false, sortable: false,
    readOnly: false, hidden: false, translatable: false, sort: 0, isSystem: false, ...over }
}
const meta: CollectionMeta = { name: 'article', label: 'Article', fields: [
  field('status', { sort: 1 }),
  field('title', { translatable: true, sort: 2 }),
], relations: [] }
const locales: LanguageInfo[] = [
  { code: 'en', name: 'English', isDefault: true },
  { code: 'zh-TW', name: '繁中', isDefault: false },
]
const model: FormModel = { shared: { status: 'draft' }, translations: { en: { title: '' }, 'zh-TW': { title: '' } }, relations: {} }
// Tabs/TabsList/TabsTrigger/TabsContent are thin reka wrappers with no portal, so they mount as
// their real selves rather than stubs. The tests below that exercise the v-model binding and the
// mount/unmount behaviour do so by actually triggering reka's activation event, not merely by
// mounting the real component.
const stubs = {
  FieldInput: { name: 'FieldInputStub', props: ['field', 'modelValue', 'disabled', 'id'], template: '<div class="field-input" :id="id" :data-name="field.name" />' },
}

describe('ItemForm', () => {
  it('renders a tab per locale but mounts only the active locale panel body', () => {
    const w = mountForm({ meta, model, locales, errors: {} })
    expect(w.findAll('[role="tab"]')).toHaveLength(2)
    // 1 shared (status) + translatable title for the ACTIVE locale only (1) = 2 FieldInputs
    expect(w.findAll('.field-input')).toHaveLength(2)
  })
  it('jumps the active tab to the default locale when the parent asks to reveal the errors', async () => {
    const w = mountForm({ meta, model, locales, errors: {} })
    // move off the default locale, then surface an error
    ;(w.vm as unknown as { activeLocale: string }).activeLocale = 'zh-TW'
    await w.setProps({ errors: { title: 'Title is required.' } })
    expect((w.vm as unknown as { activeLocale: string }).activeLocale).toBe('zh-TW')
    await reveal(w)
    expect((w.vm as unknown as { activeLocale: string }).activeLocale).toBe('en')
  })
  it('activates the clicked locale tab and mounts that locale\'s field body', async () => {
    const w = mountForm({ meta, model, locales, errors: {} })
    // reka's TabsTrigger activates on `mousedown` (activationMode defaults to 'automatic'), not
    // `click` — a click-based trigger would pass this test while exercising nothing.
    await w.findAll('[role="tab"]')[1].trigger('mousedown')
    expect((w.vm as unknown as { activeLocale: string }).activeLocale).toBe('zh-TW')
    // TabsContent's Presence settles `hidden`/data-state one microtask flush after the
    // v-model change (usePresence awaits nextTick before dispatching its state transition).
    await flushPromises()
    expect(w.findAll('.field-input')).toHaveLength(2) // shared status + zh-TW's translatable title
  })
  it('renders each locale tab as an explicit type="button", the only <button>s inside this <form> besides field controls', () => {
    const w = mountForm({ meta, model, locales, errors: {} })
    for (const tab of w.findAll('[role="tab"]')) {
      expect(tab.attributes('type')).toBe('button')
    }
  })
  it('shows a server error banner', () => {
    const w = mountForm({ meta, model, locales, errors: {}, serverError: 'boom' })
    expect(w.find('.error').text()).toContain('boom')
  })
  it('emits submit on form submit (Enter/submit still works with no internal buttons)', async () => {
    const w = mountForm({ meta, model, locales, errors: {} })
    await w.find('form').trigger('submit')
    expect(w.emitted('submit')).toBeTruthy()
  })
  it('shows a filled dot for locales with content and a hollow dot for empty locales', () => {
    const withContent: FormModel = { shared: { status: 'draft' },
      translations: { en: { title: 'Hi' }, 'zh-TW': { title: '' } }, relations: {} }
    const w = mountForm({ meta, model: withContent, locales, errors: {} })
    const dots = w.findAll('.dot')
    expect(dots).toHaveLength(2)          // one per locale
    expect(dots[0].classes()).not.toContain('off') // en has content
    expect(dots[1].classes()).toContain('off')     // zh-TW empty
  })
  it('gives each completeness dot an accessible label instead of hiding it', () => {
    const withContent: FormModel = { shared: { status: 'draft' },
      translations: { en: { title: 'Hi' }, 'zh-TW': { title: '' } }, relations: {} }
    const w = mountForm({ meta, model: withContent, locales, errors: {} })
    const dots = w.findAll('.dot')
    expect(dots[0].attributes('aria-hidden')).toBeUndefined()
    expect(dots[0].attributes('aria-label')).toBe('Has content')
    expect(dots[1].attributes('aria-label')).toBe('No content yet')
  })
  it('renders no dots when there is only one locale', () => {
    const w = mountForm({ meta, model, locales: [{ code: 'en', name: 'English', isDefault: true }], errors: {} })
    expect(w.findAll('.dot')).toHaveLength(0)
  })
  it('shows a relation\'s help text under its input, and nothing when the relation has none', () => {
    const rel = { label: 'Tags', kind: 'manyToMany', targetCollection: 'tag', interface: 'tagSelect', editable: true, selfReferencing: false }
    const relMeta: CollectionMeta = {
      name: 'article', label: 'Article', defaultDisplayField: null,
      fields: [field('status', { sort: 1 })],
      relations: [
        { ...rel, name: 'tags', helpText: 'Pick the tags.' },
        { ...rel, name: 'topics', label: 'Topics', helpText: null },
        { ...rel, name: 'authors', label: 'Authors' },
      ],
    }
    const relModel: FormModel = { shared: { status: 'draft' }, translations: {}, relations: { tags: [], topics: [], authors: [] } }
    const w = mountForm({ meta: relMeta, model: relModel, locales: [], errors: {} }, { RelationInput: true })
    const fields = w.findAll('.relations .field')
    expect(fields).toHaveLength(3)
    expect(fields[0].get('[data-slot="field-description"]').text()).toBe('Pick the tags.')
    expect(fields[1].find('[data-slot="field-description"]').exists()).toBe(false)
    expect(fields[2].find('[data-slot="field-description"]').exists()).toBe(false)
  })
  it('renders a RelationInput per relation in the shared section', () => {
    const relMeta: CollectionMeta = {
      name: 'article', label: 'Article', defaultDisplayField: null,
      fields: [field('status', { sort: 1 })],
      relations: [{ name: 'category', label: 'Category', kind: 'manyToOne', targetCollection: 'category', interface: 'dropdown', foreignKey: 'CategoryId', displayTemplate: '{Name}', editable: true, selfReferencing: false }],
    }
    const relModel: FormModel = { shared: { status: 'draft' }, translations: {}, relations: { category: null } }
    const w = mountForm({ meta: relMeta, model: relModel, locales: [], errors: {} }, { RelationInput: true })
    expect(w.findComponent(RelationInput).exists()).toBe(true)
    // The relation lives in its own `.field` wrapper too (a THIRD call site, distinct from the
    // shared- and translatable-field wrappers covered below) — pinned here rather than folded into
    // an aggregate count, since this is the only test that mounts a relation at all.
    expect(w.find('.relations .field').exists()).toBe(true)
    expect(w.find('.relations h3').exists()).toBe(false)
  })
  it('shows a FieldError under a relation when errors carry its name', () => {
    const relMeta: CollectionMeta = { ...meta, relations: [{ name: 'tags', label: 'Tags', kind: 'manyToMany', targetCollection: 'tag',
      interface: 'tagSelect', foreignKey: null, displayTemplate: null, editable: true, selfReferencing: false }] }
    const w = mountForm({ meta: relMeta, model: { ...model, relations: { tags: [] } }, locales, errors: { tags: 'Tags › Note is required (row 1).' } },
      { RelationInput: { props: ['relation', 'modelValue'], template: '<div class="relation-input" />' } })
    expect(w.text()).toContain('Tags › Note is required (row 1).')
  })
  it('keeps the .field wrapper class on each of the three call sites the e2e suite locates fields by', () => {
    const w = mountForm({ meta, model, locales, errors: {} })
    // Six e2e specs find a field by label inside `.field` / `.field:visible`. This is a contract,
    // not a styling detail — dropping the class on any ONE wrapper breaks that wrapper's fields
    // silently at the Playwright layer. An aggregate `length > 0` cannot detect a single dropped
    // wrapper (the other two still match), so each call site is pinned by its actual content
    // instead of trusting the total.
    expect(w.findAll('.field')).toHaveLength(2) // 1 shared (status) + 1 active-locale translatable (title)
    expect(w.find('.field .field-input[data-name="status"]').exists()).toBe(true) // shared
    expect(w.find('.field .field-input[data-name="title"]').exists()).toBe(true)  // translatable
  })
  // A boolean field lays out exactly like every other field — label above, control below,
  // left-aligned — and ItemForm carries no special case to make that happen. The width-forcing
  // rule that would otherwise need one is absorbed by a wrapper inside BooleanField itself (see
  // BooleanField.vue and fieldComponents.test.ts).
  it('lays a boolean field out the same vertical shape as every other field', () => {
    const boolMeta: CollectionMeta = { ...meta, fields: [
      ...meta.fields,
      field('isActive', { label: 'Active', interface: 'boolean', sort: 9 }),
    ] }
    const boolModel: FormModel = { ...model, shared: { ...model.shared, isActive: true } }
    const w = mountForm({ meta: boolMeta, model: boolModel, locales, errors: {} })

    const boolField = w.findAll('[data-slot="field"]').find((f) => f.text().includes('Active'))!
    const textField = w.findAll('[data-slot="field"]').find((f) => f.text().includes('status'))!
    for (const f of [boolField, textField]) {
      expect(f.attributes('data-orientation')).toBeUndefined()
      expect(f.find('[data-slot="field-content"]').exists()).toBe(false)
    }
  })

  // Every FieldLabel here has always dangled: `for="f.name"` in the shared branch pointed at
  // nothing (no element ever carried that literal id), and the translatable/relations branches
  // carried no `for` at all. Asserted non-empty AND equal so the check cannot pass with both sides
  // blanked out — a prior draft of this fix could satisfy "the two attributes are equal" with
  // `for=""` next to a control with no id attribute at all.
  describe('field label association', () => {
    it('associates the shared field label with its control via explicit for/id', () => {
      const w = mountForm({ meta, model, locales, errors: {} })
      const control = w.get('.field .field-input[data-name="status"]')
      const fieldEl = control.element.closest('.field') as HTMLElement
      const label = fieldEl.querySelector('label') as HTMLLabelElement
      expect(label).toBeTruthy()
      const forAttr = label.getAttribute('for')
      expect(forAttr).toBeTruthy()
      expect(forAttr).toBe(control.attributes('id'))
    })

    // The translatable branch renders one control per locale (gated by the active-tab v-if), so
    // switching locales re-renders a DIFFERENT physical control under the same field name. If the
    // id were keyed only on the field name, both locales would resolve to the identical id.
    it('gives each locale of a translatable field its own distinct id', async () => {
      const w = mountForm({ meta, model, locales, errors: {} })
      const enId = w.get('.field .field-input[data-name="title"]').attributes('id')
      expect(enId).toBeTruthy()

      ;(w.vm as unknown as { activeLocale: string }).activeLocale = 'zh-TW'
      await flushPromises()
      const zhId = w.get('.field .field-input[data-name="title"]').attributes('id')
      expect(zhId).toBeTruthy()
      expect(zhId).not.toBe(enId)
    })

    it('associates the relation field label with its control via explicit for/id', () => {
      const relMeta: CollectionMeta = {
        name: 'article', label: 'Article', defaultDisplayField: null,
        fields: [field('status', { sort: 1 })],
        relations: [{ name: 'category', label: 'Category', kind: 'manyToOne', targetCollection: 'category', interface: 'dropdown', foreignKey: 'CategoryId', displayTemplate: '{Name}', editable: true, selfReferencing: false }],
      }
      const relModel: FormModel = { shared: { status: 'draft' }, translations: {}, relations: { category: null } }
      const w = mountForm({ meta: relMeta, model: relModel, locales: [], errors: {} }, { RelationInput: true })
      const label = w.get('.relations .field label')
      const control = w.findComponent(RelationInput)
      const forAttr = label.attributes('for')
      expect(forAttr).toBeTruthy()
      expect(forAttr).toBe(control.attributes('id'))
    })
  })

  it('edits the shared value on the parent-owned model object in place', async () => {
    const own: FormModel = { shared: { status: 'draft' }, translations: { en: { title: '' }, 'zh-TW': { title: '' } }, relations: {} }
    const w = mountForm({ meta, model: own, locales, errors: {} })
    // A CSS-selector find() returns a DOMWrapper, which has no `.vm`; findAllComponents by the
    // stub's registered name is the one that resolves to its VueWrapper.
    const status = w.findAllComponents({ name: 'FieldInputStub' }).find((c) => c.props('field').name === 'status')!
    await status.vm.$emit('update:modelValue', 'published')
    expect(own.shared.status).toBe('published')
    expect(w.emitted('update:model')).toBeUndefined()
  })
})

describe('ItemForm per-locale errors', () => {
  const reqMeta: CollectionMeta = { name: 'article', label: 'Article', fields: [
    field('status', { sort: 1 }),
    field('title', { translatable: true, required: true, sort: 2 }),
  ], relations: [] }
  const three: LanguageInfo[] = [
    { code: 'en', name: 'English', isDefault: true },
    { code: 'zh-TW', name: '繁中', isDefault: false },
    { code: 'fr', name: 'Français', isDefault: false },
  ]
  const m3: FormModel = { shared: { status: 'd' }, translations: { en: { title: 'a' }, 'zh-TW': { title: '' }, fr: { title: '' } }, relations: {} }
  const vmLocale = (w: ReturnType<typeof mountForm>) => (w.vm as unknown as { activeLocale: string }).activeLocale

  it('jumps to the first tab with an error, default first', async () => {
    const w = mountForm({ meta: reqMeta, model: m3, locales: three, errors: {} })
    await w.setProps({ errors: { 'fr:title': 'Title is required.' } })
    await reveal(w)
    expect(vmLocale(w)).toBe('fr')
    await w.setProps({ errors: { 'fr:title': 'x', 'zh-TW:title': 'y' } })
    await reveal(w)
    expect(vmLocale(w)).toBe('zh-TW')
    await w.setProps({ errors: { 'fr:title': 'x', title: 'z' } })
    await reveal(w)
    expect(vmLocale(w)).toBe('en')
  })
  it('shows a non-default locale error on its own tab only', async () => {
    const w = mountForm({ meta: reqMeta, model: m3, locales: three, errors: {} })
    await w.setProps({ errors: { 'fr:title': 'Title is required.' } })
    await reveal(w)
    await flushPromises()
    expect(w.text()).toContain('Title is required.')
    await w.findAll('[role="tab"]')[0].trigger('mousedown')
    await flushPromises()
    expect(w.text()).not.toContain('Title is required.')
  })
  it('marks tabs with errors with a visible marker and an accessible name', () => {
    const w = mountForm({ meta: reqMeta, model: m3, locales: three, errors: { 'fr:title': 'e' } })
    const tabs = w.findAll('[role="tab"]')
    expect(tabs[2].find('.tab-error').exists()).toBe(true)
    expect(tabs[2].find('.tab-error').attributes('aria-hidden')).toBe('true')
    expect(tabs[2].find('.tab-error-text').text()).toBe('has errors')
    expect(tabs[2].text()).toContain('Français')
    expect(tabs[0].find('.tab-error').exists()).toBe(false)
    expect(tabs[1].find('.tab-error').exists()).toBe(false)
  })
  it('puts the required asterisk on the default tab and not on an empty non-default tab', async () => {
    const w = mountForm({ meta: reqMeta, model: m3, locales: three, errors: {} })
    expect(w.find('.field label .text-destructive').exists()).toBe(true)
    await w.findAll('[role="tab"]')[1].trigger('mousedown')
    await flushPromises()
    expect(w.find('.field label .text-destructive').exists()).toBe(false)
  })
  it('puts the asterisk on a non-default tab once that locale holds content', async () => {
    const started: FormModel = { ...m3, translations: { ...m3.translations, fr: { title: 'bonjour' } } }
    const w = mountForm({ meta: reqMeta, model: started, locales: three, errors: {} })
    const tabs = w.findAll('[role="tab"]')
    await tabs[2].trigger('mousedown')
    await flushPromises()
    expect(w.find('.field label .text-destructive').exists()).toBe(true)
    await tabs[1].trigger('mousedown')
    await flushPromises()
    expect(w.find('.field label .text-destructive').exists()).toBe(false)
  })
  it('marks every required field on a started tab, and none that are not required', async () => {
    const meta: CollectionMeta = { name: 'article', label: 'Article', fields: [
      field('title', { translatable: true, required: true, sort: 1 }),
      field('summary', { translatable: true, required: true, sort: 2 }),
      field('note', { translatable: true, sort: 3 }),
    ], relations: [] }
    const model: FormModel = { shared: {}, translations: { en: {}, 'zh-TW': { note: 'n' }, fr: {} }, relations: {} }
    const w = mountForm({ meta, model, locales: three, errors: {} })
    await w.findAll('[role="tab"]')[1].trigger('mousedown')
    await flushPromises()
    const stars = w.findAll('.field').map((f) => f.find('label .text-destructive').exists())
    expect(stars).toEqual([true, true, false])
  })
  it('shows a server translation MaxLength error on its non-default tab', async () => {
    const { splitServerErrors } = await import('../lib/applyServerErrors')
    const { fieldErrors } = splitServerErrors(
      [{ field: 'title', locale: 'fr', message: "Field 'title' exceeds maximum length 255 for locale 'fr'." }],
      new Set(['status', 'title']), { defaultLocale: 'en', locales: new Set(['en', 'zh-TW', 'fr']) })
    const w = mountForm({ meta: reqMeta, model: m3, locales: three, errors: {} })
    await w.setProps({ errors: fieldErrors })
    await reveal(w)
    await flushPromises()
    expect(vmLocale(w)).toBe('fr')
    expect(w.text()).toContain('exceeds maximum length 255 for locale')
    expect(w.findAll('[role="tab"]')[2].find('.tab-error').exists()).toBe(true)
  })
  it('labels a translatable field with a per-language badge that carries its explanation as a tooltip', () => {
    const w = mountForm({ meta, locales, model, errors: {} })

    const badge = w.get('.tr-badge')
    expect(badge.text()).toBe('Per language')
    expect(badge.attributes('title')).toBe('One value per language.')
  })

  describe('a translatable file field the caller cannot read', () => {
    const fileMeta: CollectionMeta = { name: 'article', label: 'Article', relations: [], fields: [
      field('cover', { interface: 'image', translatable: true, sort: 1 }),
      field('title', { translatable: true, sort: 2 }),
    ] }
    const fileModel: FormModel = { shared: {}, translations: { en: { cover: 'f1', title: '' }, 'zh-TW': { cover: null, title: '' } }, relations: {} }
    const props = { meta: fileMeta, model: fileModel, locales, errors: {}, canReadCollection: (n: string) => n !== 'file', collectionLabel: () => 'Files' }

    it('shows a disabled input and the note instead of the field input, wired with aria-describedby', () => {
      const w = mountForm(props)

      expect(w.findAll('.field-input')).toHaveLength(1) // title only
      const input = w.get('input[disabled]')
      const note = w.get(`#${input.attributes('aria-describedby')}`)
      expect(note.text()).toBe('No read on Files')
    })
    it('gives the note an id of its own in each locale', async () => {
      const w = mountForm(props)
      const first = w.get('input[disabled]').attributes('aria-describedby')

      await w.findAll('[role="tab"]')[1].trigger('mousedown')
      await flushPromises()

      const second = w.get('input[disabled]').attributes('aria-describedby')
      expect(second).not.toBe(first)
      expect(w.get(`[id="${second}"]`).text()).toBe('No read on Files')
    })
    it('renders the field input when the caller can read files', () => {
      const w = mountForm({ ...props, canReadCollection: () => true })

      expect(w.findAll('.field-input')).toHaveLength(2)
      expect(w.find('input[disabled]').exists()).toBe(false)
    })
  })
})

describe('ItemForm translatable fields', () => {
  const vmLocale = (w: ReturnType<typeof mountForm>) => (w.vm as unknown as { activeLocale: string }).activeLocale
  const helpMeta: CollectionMeta = { name: 'article', label: 'Article', relations: [], fields: [
    field('status', { sort: 1, helpText: 'Shared help.' }),
    field('title', { translatable: true, sort: 2, helpText: 'Title help.' }),
    field('summary', { translatable: true, sort: 3 }),
  ] }

  it('shows the help text of a translatable field under its input, and none for a field without one', () => {
    const w = mountForm({ meta: helpMeta, model, locales, errors: {} })
    const fields = w.findAll('.field')
    const title = fields.find((f) => f.attributes('data-field-key') === 'title')!
    const summary = fields.find((f) => f.attributes('data-field-key') === 'summary')!
    expect(title.get('[data-slot="field-description"]').text()).toBe('Title help.')
    expect(summary.find('[data-slot="field-description"]').exists()).toBe(false)
  })
  it('starts on the default locale when it is not the first in the list', () => {
    const reordered: LanguageInfo[] = [locales[1], locales[0]]
    const w = mountForm({ meta, model, locales: reordered, errors: {} })
    expect(vmLocale(w)).toBe('en')
  })
  it('moves to the default locale when the locale list arrives after the form mounted', async () => {
    const w = mountForm({ meta, model, locales: [], errors: {} })
    await w.setProps({ locales: [locales[1], locales[0]] })
    expect(vmLocale(w)).toBe('en')
  })
  it('keeps the locale the user chose when the list is replaced by one that still holds it', async () => {
    const w = mountForm({ meta, model, locales, errors: {} })
    ;(w.vm as unknown as { activeLocale: string }).activeLocale = 'zh-TW'
    await w.setProps({ locales: [...locales] })
    expect(vmLocale(w)).toBe('zh-TW')
  })
})

describe('ItemForm required asterisk', () => {
  const reqMeta: CollectionMeta = { name: 'article', label: 'Article', relations: [], fields: [
    field('name', { required: true, sort: 1 }),
    field('code', { required: true, readOnly: true, sort: 2 }),
    field('ref', { required: true, interface: 'uuid', sort: 3 }),
    field('note', { required: true, interface: 'hidden', sort: 4 }),
  ] }
  const asterisk = (w: ReturnType<typeof mountForm>, key: string) =>
    w.findAll('.field').find((f) => f.attributes('data-field-key') === key)!.find('label .text-destructive').exists()

  it('marks an editable required field and none the user cannot edit', () => {
    const w = mountForm({ meta: reqMeta, model: { shared: {}, translations: {}, relations: {} }, locales: [], errors: {} })
    expect(asterisk(w, 'name')).toBe(true)
    expect(asterisk(w, 'code')).toBe(false)
    expect(asterisk(w, 'ref')).toBe(false)
    expect(asterisk(w, 'note')).toBe(false)
  })
})

describe('ItemForm required asterisk on a file field the caller cannot read', () => {
  const fileMeta: CollectionMeta = { name: 'article', label: 'Article', relations: [], fields: [
    field('name', { required: true, sort: 1 }),
    field('hero', { required: true, interface: 'image', sort: 2 }),
  ] }
  const asterisk = (w: ReturnType<typeof mountForm>, key: string) =>
    w.findAll('.field').find((f) => f.attributes('data-field-key') === key)!.find('label .text-destructive').exists()
  const props = { meta: fileMeta, model: { shared: {}, translations: {}, relations: {} }, locales: [], errors: {} }

  it('marks the file field only while the caller can read files', () => {
    expect(asterisk(mountForm({ ...props, canReadCollection: () => true }), 'hero')).toBe(true)
    const denied = mountForm({ ...props, canReadCollection: (c: string) => c !== 'file' })
    expect(asterisk(denied, 'hero')).toBe(false)
    expect(asterisk(denied, 'name')).toBe(true)
  })
})

describe('ItemForm password hint', () => {
  const pwMeta: CollectionMeta = { name: 'account', label: 'Account', relations: [], fields: [
    field('apiKey', { interface: 'password', sort: 1, helpText: 'Own help' }),
    field('phrase', { interface: 'password', translatable: true, sort: 2 }),
    field('note', { sort: 3 }),
  ] }
  const pwModel = (): FormModel => ({ shared: { apiKey: '', note: '' }, translations: { en: { phrase: '' }, 'zh-TW': { phrase: '' } }, relations: {} })
  const HINT = 'Leave blank to keep the stored value.'

  it('shows the keep-blank hint under a password input on update and wires it to the control', async () => {
    const w = mountForm({ meta: pwMeta, locales, errors: {}, model: pwModel(), itemId: '5' })
    await flushPromises()
    const input = w.get('[data-field-key="apiKey"] .field-input')
    const id = input.attributes('aria-describedby')!
    expect(id).toBeTruthy()
    expect(w.get(`#${id}`).text()).toBe(HINT)
    expect(w.get('[data-field-key="apiKey"]').text()).toContain('Own help')
    expect(w.get('[data-field-key="phrase"] .field-input').attributes('aria-describedby')).toBeTruthy()
    expect(w.get('[data-field-key="note"] .field-input').attributes('aria-describedby')).toBeUndefined()
  })

  it('keeps the error id on the control beside the hint', async () => {
    const w = mountForm({ meta: pwMeta, locales, errors: { apiKey: 'Too long' }, model: pwModel(), itemId: '5' })
    await reveal(w)
    const ids = w.get('[data-field-key="apiKey"] .field-input').attributes('aria-describedby')!.split(' ')
    expect(ids).toHaveLength(2)
    expect(ids.map((i) => w.get(`#${i}`).text())).toEqual(expect.arrayContaining([HINT, 'Too long']))
  })

  it('shows no hint on create', async () => {
    const w = mountForm({ meta: pwMeta, locales, errors: {}, model: pwModel() })
    await flushPromises()
    expect(w.text()).not.toContain(HINT)
    expect(w.get('[data-field-key="apiKey"] .field-input').attributes('aria-describedby')).toBeUndefined()
  })

  it('lets the tab strip shrink and scroll sideways', () => {
    const w = mountForm({ meta, model, locales, errors: {} })
    const list = w.get('[data-slot="tabs-list"]').classes()
    expect(list).toEqual(expect.arrayContaining(['max-w-full', 'overflow-x-auto', 'justify-start']))
  })
  it('gives the form and each panel a single shrinkable column', () => {
    const w = mountForm({ meta, model, locales, errors: {} })
    expect(w.get('form').classes()).toContain('grid-cols-[minmax(0,1fr)]')
    expect(w.get('[role="tabpanel"]').classes()).toContain('grid-cols-[minmax(0,1fr)]')
  })
  it('scrolls the strip itself to the newly active tab and never calls scrollIntoView', async () => {
    const w = mountForm({ meta, model, locales, errors: {} }, {})
    const spy = vi.spyOn(Element.prototype, 'scrollIntoView')
    const strip = w.get('[data-slot="tabs-list"]').element as HTMLElement
    const box = (left: number, right: number) => ({ left, right, top: 0, bottom: 0, width: right - left, height: 0, x: left, y: 0, toJSON: () => ({}) })
    strip.getBoundingClientRect = () => box(0, 100)
    for (const tab of w.findAll('[role="tab"]')) (tab.element as HTMLElement).getBoundingClientRect = () => box(150, 230)
    ;(w.vm as unknown as { activeLocale: string }).activeLocale = 'zh-TW'
    await flushPromises()
    expect(strip.scrollLeft).toBe(230 - 100 + 3)
    expect(spy).not.toHaveBeenCalled()
    spy.mockRestore()
  })
  it('keeps the tab-error text inside the strip, which is its containing block', () => {
    const w = mountForm({ meta, model, locales, errors: { 'zh-TW:title': 'bad' } })
    expect(w.get('[data-slot="tabs-list"]').classes()).toContain('relative')
  })
  it('moves between tabs with End and Home without the library focusing them', async () => {
    const w = mountForm({ meta, model, locales, errors: {} })
    const list = w.get('[data-slot="tabs-list"]')
    await list.trigger('keydown', { key: 'End' })
    await flushPromises()
    expect((w.vm as unknown as { activeLocale: string }).activeLocale).toBe('zh-TW')
    await list.trigger('keydown', { key: 'Home' })
    await flushPromises()
    expect((w.vm as unknown as { activeLocale: string }).activeLocale).toBe('en')
  })
})
