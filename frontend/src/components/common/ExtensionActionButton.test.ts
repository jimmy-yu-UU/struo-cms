import { describe, it, expect } from 'vitest'
import { defineComponent, h, nextTick } from 'vue'
import { mount } from '@vue/test-utils'
import { createI18n } from 'vue-i18n'
import ExtensionActionButton from './ExtensionActionButton.vue'

const Icon = defineComponent({ render: () => h('svg', { class: 'probe-icon' }) })
const action = { id: 'sync', label: { en: 'Sync', 'zh-TW': '同步' }, icon: Icon }

function make(props: Record<string, unknown> = {}) {
  const i18n = createI18n({ legacy: false, locale: 'en', fallbackLocale: 'en', messages: { en: {}, 'zh-TW': {} } })
  const wrapper = mount(ExtensionActionButton, { props: { action, ...props }, global: { plugins: [i18n] } })
  return { wrapper, i18n }
}

describe('ExtensionActionButton', () => {
  it('renders an outline button with the icon and the label', () => {
    const { wrapper } = make()
    const button = wrapper.get('[data-testid="ext-sync"]')
    expect(button.text()).toBe('Sync')
    expect(button.attributes('data-variant')).toBe('outline')
    expect(button.find('.probe-icon').exists()).toBe(true)
  })

  it('follows a UI language switch', async () => {
    const { wrapper, i18n } = make()
    i18n.global.locale.value = 'zh-TW'
    await nextTick()
    expect(wrapper.get('[data-testid="ext-sync"]').text()).toBe('同步')
  })

  it('emits trigger on click', async () => {
    const { wrapper } = make()
    await wrapper.get('button').trigger('click')
    expect(wrapper.emitted('trigger')).toHaveLength(1)
  })

  it('icon-only shows the label as title and aria-label and no text', () => {
    const { wrapper } = make({ iconOnly: true })
    const button = wrapper.get('button')
    expect(button.attributes('data-variant')).toBe('ghost')
    expect(button.attributes('data-size')).toBe('icon')
    expect(button.attributes('title')).toBe('Sync')
    expect(button.attributes('aria-label')).toBe('Sync')
    expect(button.text()).toBe('')
  })

  it('busy stays focusable, announces itself and emits nothing', async () => {
    const { wrapper } = make({ busy: true })
    const button = wrapper.get('button')
    expect(button.attributes('disabled')).toBeUndefined()
    expect(button.attributes('aria-busy')).toBe('true')
    expect(button.attributes('aria-disabled')).toBe('true')
    expect(button.classes()).toContain('opacity-50')
    expect(button.classes()).toContain('cursor-default')
    await button.trigger('click')
    expect(wrapper.emitted('trigger')).toBeUndefined()
  })

  it.each([
    ['outline', false, 'hover:bg-background', 'hover:bg-accent'],
    ['ghost', true, 'hover:bg-transparent', 'hover:bg-accent'],
  ])('a busy %s button has no hover highlight', (_variant, iconOnly, neutral, highlight) => {
    const busy = make({ busy: true, iconOnly }).wrapper.get('button').classes()
    expect(busy).toContain(neutral)
    expect(busy).toContain('dark:hover:bg-' + (iconOnly ? 'transparent' : 'input/30'))
    expect(busy).not.toContain(highlight)
    const idle = make({ iconOnly }).wrapper.get('button').classes()
    expect(idle).toContain(highlight)
  })

  it('an idle button carries no busy attributes', () => {
    const button = make().wrapper.get('button')
    expect(button.attributes('aria-busy')).toBeUndefined()
    expect(button.attributes('aria-disabled')).toBeUndefined()
  })

  it('disabled sets the attribute and emits nothing', async () => {
    const { wrapper } = make({ disabled: true })
    expect(wrapper.get('button').attributes('disabled')).toBeDefined()
    await wrapper.get('button').trigger('click')
    expect(wrapper.emitted('trigger')).toBeUndefined()
    expect(wrapper.find('span.inline-flex').exists()).toBe(false)
  })

  it('disabled with a hint puts the hint on the wrapper and as a description', () => {
    const { wrapper } = make({ disabled: true, hint: 'Save first' })
    const wrap = wrapper.get('span.inline-flex')
    expect(wrap.attributes('title')).toBe('Save first')
    const describedBy = wrapper.get('button').attributes('aria-describedby')
    expect(describedBy).toBeTruthy()
    const note = wrapper.get(`#${describedBy}`)
    expect(note.classes()).toContain('sr-only')
    expect(note.text()).toBe('Save first')
  })

  it('a hint without disabled is ignored', () => {
    const { wrapper } = make({ hint: 'Save first' })
    expect(wrapper.find('span.inline-flex').exists()).toBe(false)
    expect(wrapper.get('button').attributes('aria-describedby')).toBeUndefined()
  })
})
