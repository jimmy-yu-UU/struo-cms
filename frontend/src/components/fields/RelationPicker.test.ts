import { describe, it, expect, vi, beforeEach } from 'vitest'
import { nextTick } from 'vue'
import { mount, flushPromises } from '@vue/test-utils'
import { setActivePinia, createPinia } from 'pinia'
import { createI18n } from 'vue-i18n'
import RelationPicker from './RelationPicker.vue'
import { TREE_PAGE_SIZE, TREE_NODE_CAP, LABEL_BATCH_SIZE } from '../../lib/relationLoad'
import { itemsApi } from '../../api/itemsApi'
import { ApiError } from '../../api/apiClient'
import { useSchemaStore } from '../../stores/schemaStore'
import { useLanguageStore } from '../../stores/languageStore'
import en from '../../locales/en'
import zhTW from '../../locales/zh-TW'
import type { RelationMeta, CollectionMeta } from '../../types/schema'

// The real packs, not a hand-picked subset: the migrated template now calls several `fields.*`
// keys (searchOptions, noOptions, selectedCount, removeOption, clear) that a minimal fixture
// would silently fall back to raw key paths for, defeating the zh-TW assertions below.
const i18n = createI18n({ legacy: false, locale: 'en', fallbackLocale: 'en', messages: { en } })
const i18nZh = createI18n({ legacy: false, locale: 'zh-TW', fallbackLocale: 'zh-TW', messages: { 'zh-TW': zhTW } })

const targetMeta: CollectionMeta = {
  name: 'category',
  label: 'Category',
  defaultDisplayField: 'name',
  fields: [
    { name: 'name', label: 'Name', interface: 'text', required: false, searchable: false, sortable: false,
      readOnly: false, hidden: false, translatable: false, sort: 0, isSystem: false },
  ],
  relations: [],
}

const relation: RelationMeta = {
  name: 'category',
  label: 'Category',
  kind: 'manyToOne',
  targetCollection: 'category',
  interface: 'dropdown',
  foreignKey: 'CategoryId',
  displayTemplate: null,
  editable: true,
  selfReferencing: false,
}

const stubs = {
  Combobox: true,
  TreeSelect: true,
}

// reka's own portal is itself named Teleport, colliding with VTU's `stubs: { teleport: true }`
// and dropping slot content unless renderStubDefaultSlot is also set. Used by the tests below that
// need the real combobox/tree subtree mounted (child-emit assertions, real clicks, zh-TW text).
const live = { plugins: [i18n], stubs: { teleport: true }, renderStubDefaultSlot: true }
const liveZh = { plugins: [i18nZh], stubs: { teleport: true }, renderStubDefaultSlot: true }

function setupStores() {
  const schema = useSchemaStore()
  schema.get = vi.fn().mockReturnValue(targetMeta) as never
  const lang = useLanguageStore()
  lang.languages = [{ code: 'en', name: 'English', isDefault: true }]
  return { schema, lang }
}

function mountPicker(
  props: Partial<{ modelValue: unknown; multiple: boolean; tree: boolean; disabled: boolean }> = {},
  global: Record<string, unknown> = { plugins: [i18n], stubs },
) {
  return mount(RelationPicker, { props: { relation, modelValue: null, ...props }, global })
}

async function open(w: ReturnType<typeof mount>): Promise<void> {
  await w.get('[data-slot="combobox-trigger"]').trigger('click')
  await w.vm.$nextTick()
  await w.vm.$nextTick()
}

describe('RelationPicker', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.restoreAllMocks()
  })

  it('lazy-loads options via itemsApi.list and resolves labels', async () => {
    setupStores()
    const listSpy = vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [{ id: 'c1', name: 'Tech' }], total: 1 })
    const w = mount(RelationPicker, { props: { relation, modelValue: null }, global: { plugins: [i18n], stubs } })
    await (w.vm as any).loadOptions()
    expect(listSpy).toHaveBeenCalledWith('category', expect.objectContaining({ page: 0 }))
    expect((w.vm as any).options).toHaveLength(1)
    expect((w.vm as any).options[0].label).toBe('Tech')
  })

  it('debounces search-driven reloads into a single request', async () => {
    setupStores()
    const listSpy = vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [], total: 0 })
    const w = mount(RelationPicker, { props: { relation, modelValue: null }, global: { plugins: [i18n], stubs } })
    await flushPromises() // mount load settles under real timers
    listSpy.mockClear()
    vi.useFakeTimers()
    try {
      ;(w.vm as any).search = 'a'
      await nextTick()
      ;(w.vm as any).search = 'ab'
      await nextTick()
      ;(w.vm as any).search = 'abc'
      await nextTick()
      expect(listSpy).not.toHaveBeenCalled()
      await vi.advanceTimersByTimeAsync(300)
      expect(listSpy).toHaveBeenCalledTimes(1)
    } finally {
      vi.useRealTimers()
    }
  })

  it('merges a preselected-but-absent id into displayOptions using labelById', async () => {
    setupStores()
    const list = vi.spyOn(itemsApi, 'list').mockImplementation(async (_c, o) => (
      o.filter ? { data: [{ id: 'c9', name: 'Archived' }], total: 1 } : { data: [], total: 0 }))
    const w = mount(RelationPicker, { props: { relation, modelValue: 'c9' }, global: { plugins: [i18n], stubs } })
    await flushPromises() // mount: loadOptions (empty) + ensureSelectedLabels settle
    expect(list).toHaveBeenCalledWith('category', expect.objectContaining({ filter: { id: { op: '_in', value: 'c9' } } }))
    const disp = (w.vm as any).displayOptions
    expect(disp).toHaveLength(1)
    expect(disp[0]).toEqual({ id: 'c9', label: 'Archived', raw: { id: 'c9', name: 'Archived' } })
  })

  it('ignores a stale load that resolves after a newer one (latest-wins)', async () => {
    setupStores()
    const listSpy = vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [], total: 0 })
    const w = mount(RelationPicker, { props: { relation, modelValue: null }, global: { plugins: [i18n], stubs } })
    await flushPromises() // let the mount load settle first
    let resolveStale!: (v: { data: Record<string, unknown>[]; total: number }) => void
    let resolveFresh!: (v: { data: Record<string, unknown>[]; total: number }) => void
    const stale = new Promise<{ data: Record<string, unknown>[]; total: number }>((r) => (resolveStale = r))
    const fresh = new Promise<{ data: Record<string, unknown>[]; total: number }>((r) => (resolveFresh = r))
    listSpy.mockReturnValueOnce(stale as never).mockReturnValueOnce(fresh as never)
    const pStale = (w.vm as any).loadOptions() // older token
    const pFresh = (w.vm as any).loadOptions() // newer token supersedes
    resolveFresh({ data: [{ id: 'new', name: 'New' }], total: 1 })
    await pFresh
    resolveStale({ data: [{ id: 'old', name: 'Old' }], total: 1 }) // stale resolves last
    await pStale
    await flushPromises()
    expect((w.vm as any).options).toHaveLength(1)
    expect((w.vm as any).options[0].id).toBe('new')
  })

  // ui/select has no clear affordance of its own, so the ability to unset a relation only survives
  // if we render the control ourselves.
  it('offers a clear control on the single-select branch', () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [], total: 0 })
    const w = mountPicker({ modelValue: 'x' })
    expect(w.find('[data-testid="relation-clear"]').exists()).toBe(true)
  })

  it('offers no clear control when nothing is selected', () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [], total: 0 })
    const w = mountPicker({ modelValue: null })
    expect(w.find('[data-testid="relation-clear"]').exists()).toBe(false)
  })

  it('clearing emits null', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [], total: 0 })
    const w = mountPicker({ modelValue: 'x' })
    await w.get('[data-testid="relation-clear"]').trigger('click')
    expect(w.emitted('update:modelValue')?.[0]).toEqual([null])
  })

  it('gives the clear button an explicit type="button" so it cannot submit ItemForm.vue\'s <form>', () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [], total: 0 })
    const w = mountPicker({ modelValue: 'x' })
    expect(w.get('[data-testid="relation-clear"]').attributes('type')).toBe('button')
  })

  // jsdom cannot drive reka's TreeItem selection directly (Popover content is teleported and its
  // own selection path is exercised by TreeSelect.test.ts already), but VTU can emit from the real
  // vendored child, which runs RelationPicker's actual template listener rather than a call
  // straight into the handler function.
  it("wires TreeSelect's real update:modelValue emit through to the picker's own emit", async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [], total: 0 })
    const w = mountPicker({ tree: true, modelValue: null }, live)
    await flushPromises()
    await w.findComponent({ name: 'TreeSelect' }).vm.$emit('update:modelValue', 'n1')
    expect(w.emitted('update:modelValue')?.[0]).toEqual(['n1'])
  })

  it('passes a plain key (not a keyed-object) as the tree model-value, including through a later prop change', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [], total: 0 })
    const w = mountPicker({ tree: true, modelValue: 'n1' }, live)
    await flushPromises()
    expect(w.findComponent({ name: 'TreeSelect' }).props('modelValue')).toBe('n1')
    await w.setProps({ modelValue: 'n2' })
    expect(w.findComponent({ name: 'TreeSelect' }).props('modelValue')).toBe('n2')
  })

  it('passes null (not an empty keyed-object) as the tree model-value when nothing is selected', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [], total: 0 })
    const w = mountPicker({ tree: true, modelValue: null }, live)
    await flushPromises()
    expect(w.findComponent({ name: 'TreeSelect' }).props('modelValue')).toBeNull()
  })

  it('passes disabled through to the tree branch', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [], total: 0 })
    const w = mountPicker({ tree: true, modelValue: null, disabled: true }, live)
    await flushPromises()
    expect(w.findComponent({ name: 'TreeSelect' }).props('disabled')).toBe(true)
  })

  // TreeSelect has no `field` of its own to read a label from (form/TreeSelect.vue takes a plain
  // `label` prop for exactly this reason) — without passing the relation's own label, two tree
  // relation fields on the same form would announce identically.
  it("gives the tree branch's TreeSelect the relation's own label, and no placeholder override", async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [], total: 0 })
    const w = mountPicker({ tree: true, modelValue: null }, live)
    await flushPromises()
    const tree = w.findComponent({ name: 'TreeSelect' })
    expect(tree.props('label')).toBe(relation.label)
    expect(tree.props('placeholder')).toBeUndefined()
  })

  // Real click-driven: reka's ComboboxItem selects on a genuine `click` (unlike ui/select's
  // SelectItem, which only responds to pointerdown/pointerup), so jsdom can drive the actual
  // production interaction on the rendered option directly.
  it('emits the clicked option value through the real combobox on the single-select branch', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [{ id: 'c1', name: 'Tech' }], total: 1 })
    const w = mountPicker({ modelValue: null }, live)
    await flushPromises()
    await open(w)
    await w.get('[role="option"]').trigger('click')
    expect(w.emitted('update:modelValue')?.[0]).toEqual(['c1'])
  })

  it('reflects the incoming single-select model on the trigger, including after the model changes', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue({
      data: [{ id: 'c1', name: 'Tech' }, { id: 'c2', name: 'Widget' }], total: 2,
    })
    const w = mountPicker({ modelValue: 'c1' }, live)
    await flushPromises()
    expect(w.get('[data-slot="combobox-trigger"]').text()).toContain('Tech')
    await w.setProps({ modelValue: 'c2' })
    expect(w.get('[data-slot="combobox-trigger"]').text()).toContain('Widget')
    expect(w.get('[data-slot="combobox-trigger"]').text()).not.toContain('Tech')
  })

  // The chip/trigger-text assertions above read this component's own computed, not reka's
  // internal Combobox state, so they cannot tell controlled apart from reka's non-reactive
  // `passive` (uncontrolled) mode — `aria-selected` is set from the root's own model instead, and
  // is checked again after `setProps` because reka reads `passive: props.modelValue === void 0`
  // once at setup, so an initial-render-only assertion cannot distinguish a live prop from a value
  // that only happened to be right at mount.
  it('reflects the incoming single-select model as aria-selected on the options, including after the model changes', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue({
      data: [{ id: 'c1', name: 'Tech' }, { id: 'c2', name: 'Widget' }], total: 2,
    })
    const w = mountPicker({ modelValue: 'c1' }, live)
    await flushPromises()
    await open(w)
    const items = w.findAll('[role="option"]')
    expect(items[0].attributes('aria-selected')).toBe('true')
    expect(items[1].attributes('aria-selected')).toBe('false')

    await w.setProps({ modelValue: 'c2' })
    expect(items[0].attributes('aria-selected')).toBe('false')
    expect(items[1].attributes('aria-selected')).toBe('true')
  })

  // reka's ComboboxRoot defaults `resetSearchTermOnSelect`/`resetSearchTermOnBlur` to true, and
  // ComboboxInput seeds its own value from the *root's* modelValue the moment it mounts (its
  // Presence-gated content only exists once the popup opens) — with no `displayValue` override, a
  // scalar single-select model gets stringified straight into the search box. Because that box is
  // bound to this component's own `search` ref, the stringified id flows back through
  // `@update:model-value`, poisoning `search` with a raw id and firing a bogus server query that
  // filters the option list down to just the already-selected row — making it impossible to pick
  // anything else until the user notices and manually clears it.
  it('does not poison search with the selected id when the popup opens with a value already selected', async () => {
    setupStores()
    const listSpy = vi.spyOn(itemsApi, 'list').mockResolvedValue({
      data: [{ id: 'c1', name: 'Tech' }, { id: 'c2', name: 'Widget' }], total: 2,
    })
    const w = mountPicker({ modelValue: 'c1' }, live)
    await flushPromises() // mount load settles under real timers
    listSpy.mockClear()
    vi.useFakeTimers()
    try {
      await open(w)
      await vi.advanceTimersByTimeAsync(300) // past the debounce that a poisoned `search` would trigger
      expect((w.vm as any).search).toBe('')
      expect(listSpy).not.toHaveBeenCalled()
    } finally {
      vi.useRealTimers()
    }
  })

  // Pins the one line this task actually had to change: the debounce/latest-wins tests above only
  // ever assign `(w.vm as any).search = ...` directly, which would stay green even if
  // `@update:model-value` were deleted from `<ComboboxInput>` entirely. This drives a real `input`
  // event on the rendered search box instead.
  it('wires a real input event on the single-select search box through to search, debounced into one request', async () => {
    setupStores()
    const listSpy = vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [{ id: 'c1', name: 'Tech' }], total: 1 })
    const w = mountPicker({ modelValue: null }, live)
    await flushPromises()
    listSpy.mockClear()
    await open(w)
    vi.useFakeTimers()
    try {
      const input = w.get('[data-slot="command-input"]')
      ;(input.element as HTMLInputElement).value = 'tec'
      await input.trigger('input')
      expect((w.vm as any).search).toBe('tec')
      expect(listSpy).not.toHaveBeenCalled()
      await vi.advanceTimersByTimeAsync(300)
      expect(listSpy).toHaveBeenCalledTimes(1)
      expect(listSpy).toHaveBeenCalledWith('category', expect.objectContaining({ search: 'tec' }))
    } finally {
      vi.useRealTimers()
    }
  })

  it('folds the current value into the single-select trigger\'s accessible name', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [{ id: 'c1', name: 'Tech' }], total: 1 })
    const w = mountPicker({ modelValue: 'c1' }, live)
    await flushPromises()
    expect(w.get('[data-slot="combobox-trigger"]').attributes('aria-label')).toBe(`${relation.label}: Tech`)
  })

  it('uses the CJK pair separator in zh-TW for the single-select accessible name', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [{ id: 'c1', name: 'Tech' }], total: 1 })
    const w = mountPicker({ modelValue: 'c1' }, liveZh)
    await flushPromises()
    expect(w.get('[data-slot="combobox-trigger"]').attributes('aria-label'))
      .toBe(`${relation.label}${zhTW.fields.namePairSeparator}Tech`)
  })

  it('genuinely disables the single-select trigger and its clear button', () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [], total: 0 })
    const w = mountPicker({ modelValue: 'x', disabled: true }, live)
    expect(w.get('[data-slot="combobox-trigger"]').attributes('disabled')).toBe('')
    expect(w.get('[data-testid="relation-clear"]').attributes('disabled')).toBeDefined()
  })

  it('shows the real localized clear label under zh-TW', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [], total: 0 })
    const w = mountPicker({ modelValue: 'x' }, liveZh)
    await flushPromises()
    expect(w.get('[data-testid="relation-clear"]').attributes('aria-label')).toBe(zhTW.fields.clear)
  })

  // No selected value here (unlike the clear-label test above): a selected id with no matching
  // real option is itself merged into displayOptions as a fallback row, which would always leave
  // one item present and never trigger ComboboxEmpty.
  it('shows the real localized search placeholder and empty-state text under zh-TW', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [], total: 0 })
    const w = mountPicker({ modelValue: null }, liveZh)
    await flushPromises()
    await open(w)
    expect(w.get('[data-slot="command-input"]').attributes('placeholder')).toBe(zhTW.fields.searchOptions)
    expect(w.get('[data-slot="combobox-empty"]').text()).toBe(zhTW.fields.noOptions)
  })

  // `loading` is part of the exposed contract (defineExpose) precisely because it is real state a
  // consumer could act on — it must not become write-only. While a load is in flight and no
  // options are rendered yet, the combobox's own empty-state area is the only place with room to
  // say so without adding new markup.
  it('shows loading text in the empty-state area while options are in flight, under zh-TW', async () => {
    setupStores()
    let resolveList!: (v: { data: Record<string, unknown>[]; total: number }) => void
    const pending = new Promise<{ data: Record<string, unknown>[]; total: number }>((r) => (resolveList = r))
    vi.spyOn(itemsApi, 'list').mockReturnValue(pending as never)
    const w = mountPicker({ modelValue: null }, liveZh)
    await open(w)
    expect(w.get('[data-slot="combobox-empty"]').text()).toBe(zhTW.common.loading)
    resolveList({ data: [], total: 0 })
    await flushPromises()
    expect(w.get('[data-slot="combobox-empty"]').text()).toBe(zhTW.fields.noOptions)
  })

  it('appends a clicked option immutably on the multi-select branch', async () => {
    setupStores()
    const before = ['c1']
    vi.spyOn(itemsApi, 'list').mockResolvedValue({
      data: [{ id: 'c1', name: 'Tech' }, { id: 'c2', name: 'Widget' }], total: 2,
    })
    const w = mountPicker({ multiple: true, modelValue: before }, live)
    await flushPromises()
    await open(w)
    const options = w.findAll('[role="option"]')
    await options[1].trigger('click') // Widget
    expect(w.emitted('update:modelValue')?.[0]).toEqual([['c1', 'c2']])
    expect(before).toEqual(['c1'])
  })

  it('disables an option the hint refuses, with the reason as its tooltip, and still selects the others', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue({
      data: [{ id: 'c1', name: 'Tech' }, { id: 'c2', name: 'Root' }], total: 2,
    })
    const w = mount(RelationPicker, {
      props: {
        relation, modelValue: [], multiple: true,
        optionHint: (raw: Record<string, unknown>) => (raw.name === 'Root' ? 'Not for you' : null),
      },
      global: live,
    })
    await flushPromises()
    await open(w)
    const options = w.findAll('[role="option"]')
    expect(options[0].attributes('data-disabled')).toBeUndefined()
    expect(options[1].attributes('data-disabled')).toBeDefined()
    expect(options[1].attributes('title')).toBe('Not for you')

    await options[0].trigger('click')
    expect(w.emitted('update:modelValue')?.[0]).toEqual([['c1']])
  })

  // ---- chips live inside the field box, one trigger, one menu ----

  const twoTags = { data: [{ id: 'c1', name: 'Tech' }, { id: 'c2', name: 'Widget' }, { id: 'c3', name: 'Root' }], total: 3 }
  const multiple = (props: Record<string, unknown> = {}) => mount(RelationPicker, {
    props: { relation: { ...relation, interface: 'tagSelect', kind: 'manyToMany' }, modelValue: [], multiple: true, ...props },
    global: live,
  })

  it('renders the selected values as chips inside the field box, beside the one trigger', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue(twoTags)
    const w = multiple({ modelValue: ['c1', 'c2'] })
    await flushPromises()

    const box = w.get('[data-slot="combobox-anchor"]')
    const chips = box.findAll('[data-testid="relation-chip"]')
    expect(chips.map((c) => c.text())).toEqual(['Tech', 'Widget'])
    expect(box.findAll('[data-slot="combobox-trigger"]')).toHaveLength(1)
    expect(w.findAll('[data-testid="relation-chip"]')).toHaveLength(2)
    // The chips wrap and the box grows with them, instead of a fixed-height one-line trigger.
    expect(box.classes()).toContain('flex-wrap')
  })

  it('shows the placeholder only while nothing is selected', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue(twoTags)
    const w = multiple({ modelValue: [] })
    await flushPromises()
    expect(w.get('[data-slot="combobox-trigger"]').text()).toBe(relation.label)

    await w.setProps({ modelValue: ['c1'] })
    expect(w.get('[data-slot="combobox-trigger"]').text()).not.toContain(relation.label)
    expect(w.get('[data-slot="combobox-anchor"]').text()).toContain('Tech')
  })

  it('removes only the clicked chip, emits the remaining model, and does not open the menu', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue(twoTags)
    const w = multiple({ modelValue: ['c1', 'c2'] })
    await flushPromises()

    const removeTech = w.get('[aria-label="Remove Tech"]')
    expect(removeTech.attributes('type')).toBe('button')
    await removeTech.trigger('click')
    await flushPromises()

    expect(w.emitted('update:modelValue')?.at(-1)).toEqual([['c2']])
    expect(w.get('[data-slot="combobox-trigger"]').attributes('data-state')).toBe('closed')
    expect(w.find('[role="option"]').exists()).toBe(false)
  })

  it('opens the menu from the empty space of the box and from the keyboard', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue(twoTags)
    const w = multiple({ modelValue: ['c1'] })
    await flushPromises()

    await w.get('[data-slot="combobox-anchor"]').trigger('click')
    await flushPromises()
    expect(w.get('[data-slot="combobox-trigger"]').attributes('data-state')).toBe('open')
    expect(w.findAll('[role="option"]').length).toBeGreaterThan(0)

    await w.get('[data-slot="combobox-anchor"]').trigger('click')
    await flushPromises()
    expect(w.get('[data-slot="combobox-trigger"]').attributes('data-state')).toBe('closed')

    await w.get('[data-slot="combobox-trigger"]').trigger('keydown', { key: 'ArrowDown' })
    await flushPromises()
    expect(w.get('[data-slot="combobox-trigger"]').attributes('data-state')).toBe('open')
  })

  it('still toggles a value from the menu, and marks the selected ones', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue(twoTags)
    const w = multiple({ modelValue: ['c1'] })
    await flushPromises()
    await open(w)

    const items = w.findAll('[role="option"]')
    expect(items[0].attributes('aria-selected')).toBe('true')
    await items[1].trigger('click')
    expect(w.emitted('update:modelValue')?.at(-1)).toEqual([['c1', 'c2']])
    await items[0].trigger('click')
    expect(w.emitted('update:modelValue')?.at(-1)).toEqual([[]])
  })

  it('shows a locked chip without a remove button, with the hint as its tooltip, and cannot toggle it in the menu', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue(twoTags)
    const w = multiple({
      modelValue: ['c1', 'c3'],
      optionHint: (raw: Record<string, unknown>) => (raw.name === 'Root' ? 'Not for you' : null),
    })
    await flushPromises()

    const chips = w.findAll('[data-testid="relation-chip"]')
    expect(chips[0].find('[aria-label="Remove Tech"]').exists()).toBe(true)
    expect(chips[1].find('button').exists()).toBe(false)
    expect(chips[1].attributes('title')).toBe('Not for you')

    await open(w)
    const root = w.findAll('[role="option"]').find((o) => o.text().includes('Root'))!
    await root.trigger('click')
    expect(w.emitted('update:modelValue')).toBeUndefined()
  })

  it('shows the chips of a disabled field without remove buttons, and its menu does not open', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue(twoTags)
    const w = multiple({ modelValue: ['c1'], disabled: true })
    await flushPromises()

    expect(w.findAll('[data-testid="relation-chip"]').map((c) => c.text())).toEqual(['Tech'])
    expect(w.find('[aria-label="Remove Tech"]').exists()).toBe(false)
    await w.get('[data-slot="combobox-anchor"]').trigger('click')
    await flushPromises()
    expect(w.get('[data-slot="combobox-trigger"]').attributes('data-state')).toBe('closed')
  })

  it('reflects the incoming multi-select model on the chip row, including after the model changes', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue({
      data: [{ id: 'c1', name: 'Tech' }, { id: 'c2', name: 'Widget' }], total: 2,
    })
    const w = mountPicker({ multiple: true, modelValue: ['c1'] }, live)
    await flushPromises()
    expect(w.text()).toContain('Tech')
    expect(w.text()).not.toContain('Widget')
    await w.setProps({ modelValue: ['c2'] })
    expect(w.text()).not.toContain('Tech')
    expect(w.text()).toContain('Widget')
  })

  // Same mode-check as the single-select branch: the chip row above reads this component's own
  // computed, never reka's internal Combobox state, so it cannot distinguish controlled from
  // `passive` mode. `aria-selected` is reka's own render, driven by the root's `multiple`
  // model-value via its array-aware `valueComparator`.
  it('reflects the incoming multi-select model as aria-selected on the options, including after the model changes', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue({
      data: [{ id: 'c1', name: 'Tech' }, { id: 'c2', name: 'Widget' }], total: 2,
    })
    const w = mountPicker({ multiple: true, modelValue: ['c1'] }, live)
    await flushPromises()
    await open(w)
    const items = w.findAll('[role="option"]')
    expect(items[0].attributes('aria-selected')).toBe('true')
    expect(items[1].attributes('aria-selected')).toBe('false')

    await w.setProps({ modelValue: ['c2'] })
    expect(items[0].attributes('aria-selected')).toBe('false')
    expect(items[1].attributes('aria-selected')).toBe('true')
  })

  // "live" (not the plain "stubs") so the trigger's own count text actually renders: Combobox is
  // itself named "Combobox" and auto-stubbed by "stubs", and an auto-stub does not render its
  // default slot (renderStubDefaultSlot defaults to false) -- with the plain "stubs" global this
  // assertion would see an empty trigger regardless of showChips. The chip assertion is
  // unaffected either way, since the chip row sits outside <Combobox>, as a sibling.
  it('multiple: showChips=false renders no chips but keeps the trigger count', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [{ id: 'c1', name: 'One' }, { id: 'c2', name: 'Two' }], total: 2 })
    const w = mount(RelationPicker, {
      props: { relation: { ...relation, interface: 'tagSelect', kind: 'manyToMany' }, modelValue: ['c1'], multiple: true, showChips: false },
      global: live,
    })
    await flushPromises()
    expect(w.findAll('[data-slot="badge"]')).toHaveLength(0)
    expect(w.text()).toContain('1 selected')
  })

  it('folds the selected count into the multi-select trigger\'s accessible name', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue({
      data: [{ id: 'c1', name: 'Tech' }, { id: 'c2', name: 'Widget' }], total: 2,
    })
    const w = mountPicker({ multiple: true, modelValue: ['c1', 'c2'] }, live)
    await flushPromises()
    expect(w.get('[data-slot="combobox-trigger"]').attributes('aria-label'))
      .toBe(`${relation.label}, ${en.fields.selectedCount.replace('{n}', '2')}`)
  })

  it('uses the CJK list separator in zh-TW for the multi-select accessible name', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue({
      data: [{ id: 'c1', name: 'Tech' }, { id: 'c2', name: 'Widget' }], total: 2,
    })
    const w = mountPicker({ multiple: true, modelValue: ['c1', 'c2'] }, liveZh)
    await flushPromises()
    expect(w.get('[data-slot="combobox-trigger"]').attributes('aria-label'))
      .toBe(`${relation.label}${zhTW.fields.nameListSeparator}${zhTW.fields.selectedCount.replace('{n}', '2')}`)
  })

  it('genuinely disables the multi-select trigger and offers no chip remove button', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue({
      data: [{ id: 'c1', name: 'Tech' }], total: 1,
    })
    const w = mountPicker({ multiple: true, modelValue: ['c1'], disabled: true }, live)
    await flushPromises()
    expect(w.get('[data-slot="combobox-trigger"]').attributes('disabled')).toBe('')
    expect(w.find('[aria-label="Remove Tech"]').exists()).toBe(false)
  })

  // reka's resetSearchTerm() takes the `multiple` branch here (rootContext.multiple.value is true
  // because <Combobox multiple> is set), which unconditionally resets to '' regardless of what the
  // model holds — the single-select id-stringification bug above cannot occur on this branch.
  // Asserted with a preselected value, mirroring the single-select reproduction above, so this
  // isn't just "never tested the failing shape".
  it('does not poison search when the popup opens with values already selected on the multi-select branch', async () => {
    setupStores()
    const listSpy = vi.spyOn(itemsApi, 'list').mockResolvedValue({
      data: [{ id: 'c1', name: 'Tech' }, { id: 'c2', name: 'Widget' }], total: 2,
    })
    const w = mountPicker({ multiple: true, modelValue: ['c1', 'c2'] }, live)
    await flushPromises()
    listSpy.mockClear()
    vi.useFakeTimers()
    try {
      await open(w)
      await vi.advanceTimersByTimeAsync(300)
      expect((w.vm as any).search).toBe('')
      expect(listSpy).not.toHaveBeenCalled()
    } finally {
      vi.useRealTimers()
    }
  })

  it('wires a real input event on the multi-select search box through to search, debounced into one request', async () => {
    setupStores()
    const listSpy = vi.spyOn(itemsApi, 'list').mockResolvedValue({
      data: [{ id: 'c1', name: 'Tech' }, { id: 'c2', name: 'Widget' }], total: 2,
    })
    const w = mountPicker({ multiple: true, modelValue: [] }, live)
    await flushPromises()
    listSpy.mockClear()
    await open(w)
    vi.useFakeTimers()
    try {
      const input = w.get('[data-slot="command-input"]')
      ;(input.element as HTMLInputElement).value = 'wid'
      await input.trigger('input')
      expect((w.vm as any).search).toBe('wid')
      expect(listSpy).not.toHaveBeenCalled()
      await vi.advanceTimersByTimeAsync(300)
      expect(listSpy).toHaveBeenCalledTimes(1)
      expect(listSpy).toHaveBeenCalledWith('category', expect.objectContaining({ search: 'wid' }))
    } finally {
      vi.useRealTimers()
    }
  })

  // ---- the inline add row of the junction links editor (addLabel) ----

  it('renders the add control as a normal outline button, auto width, with a plus and the label and no chips or chevron', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue(twoTags)
    const w = multiple({ modelValue: ['c1'], showChips: false, addLabel: 'Add Tag' })
    await flushPromises()

    const box = w.get('[data-slot="combobox-anchor"]')
    expect(box.classes()).not.toContain('border')
    expect(box.classes()).not.toContain('w-full')
    const button = w.get('[data-testid="relation-add"]')
    expect(button.element.tagName).toBe('BUTTON')
    expect(button.attributes('type')).toBe('button')
    expect(button.attributes('aria-label')).toBe('Add Tag')
    expect(button.classes()).toContain('border')
    expect(button.classes()).toContain('h-9')
    expect(button.text()).toBe('Add Tag')
    expect(button.find('svg.lucide-plus').exists()).toBe(true)
    expect(button.find('svg.lucide-chevrons-up-down').exists()).toBe(false)
    expect(w.findAll('[data-testid="relation-chip"]')).toHaveLength(0)
  })

  it('opens the add row from a click and from the keyboard, and toggles targets from the menu', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue(twoTags)
    const w = multiple({ modelValue: [], showChips: false, addLabel: 'Add Tag' })
    await flushPromises()

    const button = () => w.get('[data-testid="relation-add"]')
    await button().trigger('click')
    await flushPromises()
    expect(button().attributes('data-state')).toBe('open')
    await w.findAll('[role="option"]')[1].trigger('click')
    expect(w.emitted('update:modelValue')?.at(-1)).toEqual([['c2']])

    await button().trigger('click')
    await flushPromises()
    await button().trigger('keydown', { key: 'ArrowDown' })
    await flushPromises()
    expect(button().attributes('data-state')).toBe('open')
  })
})

describe('RelationPicker load failures', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.restoreAllMocks()
  })

  async function mountFailing(error: Error) {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockRejectedValue(error)
    const w = mountPicker({}, liveZh)
    await flushPromises()
    return w
  }

  it('maps a FORBIDDEN response to the localized no-permission sentence, not the server prose', async () => {
    const w = await mountFailing(new ApiError(403, 'Read not permitted.', 'FORBIDDEN'))
    expect(zhTW.fields.loadForbidden).toBe('無權讀取此關聯')
    expect(w.get('[role="alert"]').text()).toBe(zhTW.fields.loadForbidden)
    expect(w.text()).not.toContain('Read not permitted.')
  })

  it('maps any other API error to the generic localized sentence', async () => {
    const w = await mountFailing(new ApiError(500, 'Boom from the server.', 'INTERNAL_ERROR'))
    expect(w.get('[role="alert"]').text()).toBe(zhTW.fields.loadOptionsFailed)
    expect(w.text()).not.toContain('Boom from the server.')
  })

  it('maps a network failure to the generic localized sentence', async () => {
    const w = await mountFailing(new Error('Failed to fetch'))
    expect(w.get('[role="alert"]').text()).toBe(zhTW.fields.loadOptionsFailed)
  })
})

describe('RelationPicker single mode model values', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.restoreAllMocks()
  })

  it('treats an object model value as nothing selected', async () => {
    setupStores()
    const list = vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [], total: 0 })
    const w = mount(RelationPicker, { props: { relation, modelValue: { id: 1 } }, global: { plugins: [i18n], stubs } })
    await flushPromises()
    expect(list.mock.calls.filter(([, o]) => o.filter)).toEqual([])
    expect((w.vm as any).displayOptions).toEqual([])
  })

  it('selects a numeric model value by its text, including 0', async () => {
    setupStores()
    const get = vi.spyOn(itemsApi, 'list').mockImplementation(async (_c, o) => (
      o.filter ? { data: o.filter.id.value.split(',').map((id) => ({ id, name: `Row ${id}` })), total: 1 } : { data: [], total: 0 }))
    const five = mount(RelationPicker, { props: { relation, modelValue: 5 }, global: { plugins: [i18n], stubs } })
    await flushPromises()
    expect(get).toHaveBeenCalledWith('category', expect.objectContaining({ filter: { id: { op: '_in', value: '5' } } }))
    expect((five.vm as any).displayOptions.map((o: { id: string }) => o.id)).toEqual(['5'])
    get.mockClear()
    mount(RelationPicker, { props: { relation, modelValue: 0 }, global: { plugins: [i18n], stubs } })
    await flushPromises()
    expect(get).toHaveBeenCalledWith('category', expect.objectContaining({ filter: { id: { op: '_in', value: '0' } } }))
  })
})

describe('RelationPicker tree mode loads every page', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.restoreAllMocks()
  })

  const rowsOf = (from: number, count: number) =>
    Array.from({ length: count }, (_, i) => ({ id: `n${from + i}`, name: `Node ${from + i}` }))

  it('pages through the list until every row is loaded', async () => {
    setupStores()
    const all = rowsOf(0, 230)
    const list = vi.spyOn(itemsApi, 'list').mockImplementation(async (_c, o) => (
      { data: all.slice(o.page * o.rows, (o.page + 1) * o.rows), total: all.length }))
    const w = mountPicker({ tree: true, modelValue: null }, live)
    await flushPromises()
    expect(list.mock.calls.map(([, o]) => [o.page, o.rows])).toEqual([[0, TREE_PAGE_SIZE], [1, TREE_PAGE_SIZE], [2, TREE_PAGE_SIZE]])
    expect((w.vm as any).options).toHaveLength(230)
    expect(w.find('[data-testid="relation-tree-truncated"]').exists()).toBe(false)
  })

  it('follows the page size the server actually returned', async () => {
    setupStores()
    const all = rowsOf(0, 120)
    const list = vi.spyOn(itemsApi, 'list').mockImplementation(async (_c, o) => {
      const size = Math.min(o.rows, 50)
      return { data: all.slice(o.page * size, (o.page + 1) * size), total: all.length }
    })
    const w = mountPicker({ tree: true, modelValue: null }, live)
    await flushPromises()
    expect(list.mock.calls.map(([, o]) => [o.page, o.rows])).toEqual([[0, TREE_PAGE_SIZE], [1, 50], [2, 50]])
    expect((w.vm as any).options.map((o: { id: string }) => o.id)).toEqual(all.map((r) => r.id))
  })

  it('stops at the node cap and shows the translated hint', async () => {
    setupStores()
    const total = TREE_NODE_CAP + 500
    const list = vi.spyOn(itemsApi, 'list').mockImplementation(async (_c, o) => (
      { data: rowsOf(o.page * o.rows, o.rows), total }))
    const w = mountPicker({ tree: true, modelValue: null }, live)
    await flushPromises()
    expect(list).toHaveBeenCalledTimes(TREE_NODE_CAP / TREE_PAGE_SIZE)
    expect((w.vm as any).options).toHaveLength(TREE_NODE_CAP)
    const hint = w.get('[data-testid="relation-tree-truncated"]')
    expect(hint.text()).toBe(en.fields.treeTruncated.replace('{n}', String(TREE_NODE_CAP)))
  })

  it('words the cap hint without an action the tree cannot offer', () => {
    expect(en.fields.treeTruncated).toBe('Only the first {n} items are shown; the rest cannot be chosen here.')
    expect(zhTW.fields.treeTruncated).toBe('僅顯示前 {n} 筆項目，無法選擇其餘項目。')
  })

  it('shows the cap hint in zh-TW', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockImplementation(async (_c, o) => (
      { data: rowsOf(o.page * o.rows, o.rows), total: TREE_NODE_CAP + 1 }))
    const w = mountPicker({ tree: true, modelValue: null }, liveZh)
    await flushPromises()
    expect(w.get('[data-testid="relation-tree-truncated"]').text())
      .toBe(zhTW.fields.treeTruncated.replace('{n}', String(TREE_NODE_CAP)))
  })

  it('reports a failure on a later page instead of showing a partial tree silently', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list')
      .mockResolvedValueOnce({ data: rowsOf(0, 100), total: 300 })
      .mockRejectedValueOnce(new Error('boom'))
    const w = mountPicker({ tree: true, modelValue: null }, live)
    await flushPromises()
    expect(w.get('[role="alert"]').text()).toBe(en.fields.loadOptionsFailed)
  })

  it('leaves the dropdown mode on a single searchable page of 25', async () => {
    setupStores()
    const list = vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: rowsOf(0, 25), total: 80 })
    mountPicker({ modelValue: null }, live)
    await flushPromises()
    expect(list).toHaveBeenCalledTimes(1)
    expect(list).toHaveBeenCalledWith('category', expect.objectContaining({ page: 0, rows: 25 }))
  })
})

describe('RelationPicker tree mode clear control', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.restoreAllMocks()
  })

  it('offers a clear button only while a value is selected, and it emits null', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [], total: 0 })
    const none = mountPicker({ tree: true, modelValue: null }, live)
    await flushPromises()
    expect(none.find('[data-testid="relation-clear"]').exists()).toBe(false)
    const some = mountPicker({ tree: true, modelValue: 'n1' }, live)
    await flushPromises()
    const clear = some.get('[data-testid="relation-clear"]')
    expect(clear.attributes('type')).toBe('button')
    expect(clear.attributes('aria-label')).toBe(en.fields.clear)
    await clear.trigger('click')
    expect(some.emitted('update:modelValue')?.[0]).toEqual([null])
  })

  it('names the clear button in zh-TW', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [], total: 0 })
    const w = mountPicker({ tree: true, modelValue: 'n1' }, liveZh)
    await flushPromises()
    expect(w.get('[data-testid="relation-clear"]').attributes('aria-label')).toBe(zhTW.fields.clear)
  })

  it('genuinely disables the clear button when the picker is disabled', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [], total: 0 })
    const w = mountPicker({ tree: true, modelValue: 'n1', disabled: true }, live)
    await flushPromises()
    expect(w.get('[data-testid="relation-clear"]').attributes('disabled')).toBeDefined()
    await w.get('[data-testid="relation-clear"]').trigger('click')
    expect(w.emitted('update:modelValue')).toBeUndefined()
  })
})

describe('RelationPicker selected labels', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.restoreAllMocks()
  })

  // A list mock that answers an `id _in` lookup from `known` and every other request with no rows.
  function labelLookup(known: Record<string, string>) {
    return vi.spyOn(itemsApi, 'list').mockImplementation(async (_c, o) => {
      const ids = o.filter?.id?.value.split(',')
      if (!ids) return { data: [], total: 0 }
      return { data: ids.filter((id) => id in known).reverse().map((id) => ({ id, name: known[id] })), total: ids.length }
    })
  }
  const labelCalls = (list: ReturnType<typeof labelLookup>) => list.mock.calls.filter(([, o]) => o.filter?.id)

  it('resolves every selected label in one _in request and never fetches a row by id', async () => {
    setupStores()
    const list = labelLookup({ a: 'Alpha', b: 'Beta', c: 'Gamma' })
    const get = vi.spyOn(itemsApi, 'get')
    const w = mountPicker({ multiple: true, modelValue: ['a', 'b', 'c'] }, live)
    await flushPromises()
    expect(get).not.toHaveBeenCalled()
    const calls = labelCalls(list)
    expect(calls).toHaveLength(1)
    expect(calls[0][1]).toEqual(expect.objectContaining({ page: 0, rows: 3, filter: { id: { op: '_in', value: 'a,b,c' } } }))
    expect(w.findAll('[data-testid="relation-chip"]').map((c) => c.text())).toEqual(['Alpha', 'Beta', 'Gamma'])
  })

  it('splits more ids than one lookup holds into several requests', async () => {
    setupStores()
    const ids = Array.from({ length: LABEL_BATCH_SIZE + 20 }, (_, i) => `i${i}`)
    const list = labelLookup(Object.fromEntries(ids.map((id) => [id, id.toUpperCase()])))
    mountPicker({ multiple: true, modelValue: ids }, live)
    await flushPromises()
    expect(labelCalls(list).map(([, o]) => o.rows)).toEqual([LABEL_BATCH_SIZE, 20])
  })

  it('shows the id for a selected row the lookup did not return', async () => {
    setupStores()
    labelLookup({ a: 'Alpha' })
    const w = mountPicker({ multiple: true, modelValue: ['a', 'gone'] }, live)
    await flushPromises()
    expect(w.findAll('[data-testid="relation-chip"]').map((c) => c.text())).toEqual(['Alpha', 'gone'])
  })

  it('shows the ids when the lookup fails', async () => {
    setupStores()
    vi.spyOn(itemsApi, 'list').mockImplementation(async (_c, o) => {
      if (o.filter?.id) throw new Error('boom')
      return { data: [], total: 0 }
    })
    const w = mountPicker({ multiple: true, modelValue: ['a', 'b'] }, live)
    await flushPromises()
    expect(w.findAll('[data-testid="relation-chip"]').map((c) => c.text())).toEqual(['a', 'b'])
  })

  it('does not look up a label it already has', async () => {
    setupStores()
    const list = vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [{ id: 'a', name: 'Alpha' }], total: 1 })
    mountPicker({ multiple: true, modelValue: ['a'] }, live)
    await flushPromises()
    expect(labelCalls(list)).toHaveLength(0)
  })

  it('looks up the label of a value that arrives after the picker mounted', async () => {
    setupStores()
    const list = labelLookup({ c9: 'Archived' })
    const w = mountPicker({ modelValue: null }, live)
    await flushPromises()
    expect(labelCalls(list)).toHaveLength(0)
    await w.setProps({ modelValue: 'c9' })
    await flushPromises()
    expect(labelCalls(list)).toHaveLength(1)
    expect(w.get('[data-slot="combobox-trigger"]').text()).toContain('Archived')
  })

  it('labels the selected node of a tree relation that arrives after the picker mounted', async () => {
    setupStores()
    labelLookup({ c9: 'Archived' })
    const w = mountPicker({ tree: true, modelValue: null }, live)
    await flushPromises()
    await w.setProps({ modelValue: 'c9' })
    await flushPromises()
    const nodes = w.findComponent({ name: 'TreeSelect' }).props('nodes') as { key: string; label: string }[]
    expect(nodes.find((n) => n.key === 'c9')?.label).toBe('Archived')
  })
})

describe('RelationPicker label lookup against server limits', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.restoreAllMocks()
  })

  const idsOf = (n: number) => Array.from({ length: n }, (_, i) => `i${i}`)
  const labelCalls = (list: { mock: { calls: unknown[][] } }) =>
    (list.mock.calls as [string, { page: number; rows: number; filter?: { id: { value: string } } }][])
      .filter(([, o]) => o.filter?.id)
  const chipTexts = (w: ReturnType<typeof mount>) => w.findAll('[data-testid="relation-chip"]').map((c) => c.text())

  // Answers an `id _in` request from every id it is given, clamping the page to `maxLimit` and refusing more
  // than `maxIn` values with a 400, as the server does.
  function serverWith(opts: { maxLimit?: number; maxIn?: number; unknown?: string[] }) {
    return vi.spyOn(itemsApi, 'list').mockImplementation(async (_c, o) => {
      const ids = o.filter?.id?.value.split(',')
      if (!ids) return { data: [], total: 0 }
      if (opts.maxIn !== undefined && ids.length > opts.maxIn) throw new ApiError(400, `Too many values in _in/_nin filters (max ${opts.maxIn}, Query:MaxInValues).`, 'BAD_USER_INPUT')
      const known = ids.filter((id) => !opts.unknown?.includes(id))
      const size = Math.min(o.rows, opts.maxLimit ?? o.rows)
      return { data: known.slice(o.page * size, (o.page + 1) * size).map((id) => ({ id, name: id.toUpperCase() })), total: known.length }
    })
  }

  it('continues from the next offset when the server clamps the page size', async () => {
    setupStores()
    const ids = idsOf(80)
    const list = serverWith({ maxLimit: 50 })
    const w = mountPicker({ multiple: true, modelValue: ids }, live)
    await flushPromises()
    expect(labelCalls(list).map(([, o]) => [o.page, o.rows])).toEqual([[0, 80], [1, 50]])
    expect(chipTexts(w)).toEqual(ids.map((id) => id.toUpperCase()))
  })

  it('re-batches an oversized _in list at the maximum the server names', async () => {
    setupStores()
    const ids = idsOf(100)
    const list = serverWith({ maxIn: 30 })
    const w = mountPicker({ multiple: true, modelValue: ids }, live)
    await flushPromises()
    expect(labelCalls(list).map(([, o]) => o.filter!.id.value.split(',').length)).toEqual([100, 30, 30, 30, 10])
    expect(chipTexts(w)).toEqual(ids.map((id) => id.toUpperCase()))
  })

  it('halves the list when the size-limit error does not name a maximum', async () => {
    setupStores()
    const ids = idsOf(4)
    const list = vi.spyOn(itemsApi, 'list').mockImplementation(async (_c, o) => {
      const sent = o.filter?.id?.value.split(',')
      if (!sent) return { data: [], total: 0 }
      if (sent.length > 2) throw new ApiError(400, 'Too many values in _in/_nin filters (Query:MaxInValues).', 'BAD_USER_INPUT')
      return { data: sent.map((id) => ({ id, name: id.toUpperCase() })), total: sent.length }
    })
    const w = mountPicker({ multiple: true, modelValue: ids }, live)
    await flushPromises()
    expect(labelCalls(list).map(([, o]) => o.filter!.id.value.split(',').length)).toEqual([4, 2, 2])
    expect(chipTexts(w)).toEqual(['I0', 'I1', 'I2', 'I3'])
  })

  it('sends a lookup refused for another reason once, and not again for an unrelated selection change', async () => {
    setupStores()
    const list = vi.spyOn(itemsApi, 'list').mockImplementation(async (_c, o) => {
      if (o.filter?.id) throw new ApiError(400, 'Locale not supported.', 'BAD_USER_INPUT')
      return { data: [{ id: 'c', name: 'C' }], total: 1 }
    })
    const w = mountPicker({ multiple: true, modelValue: ['a', 'b'] }, live)
    await flushPromises()
    expect(labelCalls(list)).toHaveLength(1)
    await w.setProps({ modelValue: ['a', 'b', 'c'] })
    await flushPromises()
    expect(labelCalls(list)).toHaveLength(1)
    expect(chipTexts(w)).toEqual(['a', 'b', 'C'])
  })

  it('still labels a row the server does not have with its id', async () => {
    setupStores()
    serverWith({ maxIn: 1, unknown: ['i1'] })
    const w = mountPicker({ multiple: true, modelValue: ['i0', 'i1', 'i2'] }, live)
    await flushPromises()
    expect(chipTexts(w)).toEqual(['I0', 'i1', 'I2'])
  })

  it('retries the lookup of an id whose lookup failed on the next selection change', async () => {
    setupStores()
    let failing = true
    const list = vi.spyOn(itemsApi, 'list').mockImplementation(async (_c, o) => {
      const ids = o.filter?.id?.value.split(',')
      if (!ids) return { data: [], total: 0 }
      if (failing) throw new Error('offline')
      return { data: ids.map((id) => ({ id, name: id.toUpperCase() })), total: ids.length }
    })
    const w = mountPicker({ multiple: true, modelValue: ['a'] }, live)
    await flushPromises()
    expect(chipTexts(w)).toEqual(['a'])
    failing = false
    await w.setProps({ modelValue: ['a', 'b'] })
    await flushPromises()
    expect(labelCalls(list).at(-1)![1].filter!.id.value).toBe('a,b')
    expect(chipTexts(w)).toEqual(['A', 'B'])
  })

  it('looks an id up once when the value arrives while the options are still loading', async () => {
    setupStores()
    let release: () => void = () => {}
    let releaseLookup: () => void = () => {}
    const gate = new Promise<void>((resolve) => { release = resolve })
    const lookupGate = new Promise<void>((resolve) => { releaseLookup = resolve })
    const list = vi.spyOn(itemsApi, 'list').mockImplementation(async (_c, o) => {
      const ids = o.filter?.id?.value.split(',')
      if (!ids) { await gate; return { data: [], total: 0 } }
      await lookupGate
      return { data: ids.map((id) => ({ id, name: id.toUpperCase() })), total: ids.length }
    })
    const w = mountPicker({ multiple: true, modelValue: [] }, live)
    await w.setProps({ modelValue: ['x'] })
    await flushPromises()
    release()
    await flushPromises()
    releaseLookup()
    await flushPromises()
    expect(labelCalls(list)).toHaveLength(1)
    expect(chipTexts(w)).toEqual(['X'])
  })
})
