import { describe, it, expect, beforeEach, vi } from 'vitest'
import { mount, flushPromises } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import UiLanguageSwitcher from './UiLanguageSwitcher.vue'
import { useUiLocaleStore } from '../../stores/uiLocaleStore'
import { i18n } from '../../i18n'

// reka-ui's Select portal is itself named "Teleport"; SelectTrigger/SelectItem also respond to
// pointer events, not click -- see vitest.setup.ts for why both matter here.
function mountSwitcher() {
  return mount(UiLanguageSwitcher, {
    global: { plugins: [i18n], stubs: { teleport: true }, renderStubDefaultSlot: true },
  })
}

async function openSelect(wrapper: ReturnType<typeof mountSwitcher>) {
  await wrapper.find('[role="combobox"]').trigger('pointerdown')
  await flushPromises()
}

describe('UiLanguageSwitcher', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    localStorage.clear()
    i18n.global.locale.value = 'zh-TW'
    useUiLocaleStore().apply('zh-TW')
  })

  it('renders both locale options and reflects the current locale', async () => {
    const wrapper = mountSwitcher()
    // SelectValue's label lookup depends on SelectItem registration, which — while the
    // dropdown is closed — happens inside a detached document fragment mounted in onMounted,
    // one tick after the initial synchronous render.
    await flushPromises()
    expect(wrapper.find('[role="combobox"]').text()).toContain('繁體中文')

    await openSelect(wrapper)
    const options = wrapper.findAll('[role="option"]').map((o) => o.text())
    expect(options).toEqual(['繁體中文', 'English'])
  })

  it('changing the select calls uiLocaleStore.set', async () => {
    const store = useUiLocaleStore()
    const spy = vi.spyOn(store, 'set')
    const wrapper = mountSwitcher()

    await openSelect(wrapper)
    const enOption = wrapper.findAll('[role="option"]').find((o) => o.text() === 'English')
    expect(enOption).toBeDefined()
    await enOption!.trigger('pointerup')
    await flushPromises()

    expect(spy).toHaveBeenCalledWith('en')
  })

  it('renders nothing when only one locale is enabled', () => {
    useUiLocaleStore().enabled = ['zh-TW']
    const wrapper = mountSwitcher()
    expect(wrapper.find('[role="combobox"]').exists()).toBe(false)
  })

  it('offers the enabled locales in order', async () => {
    useUiLocaleStore().enabled = ['en', 'zh-TW']
    const wrapper = mountSwitcher()
    await openSelect(wrapper)
    expect(wrapper.findAll('[role="option"]').map((o) => o.text())).toEqual(['English', '繁體中文'])
  })
})

describe('UiLanguageSwitcher width', () => {
  it('is hidden at 520px and below, where the account menu offers the choice', () => {
    setActivePinia(createPinia())
    const wrapper = mountSwitcher()
    expect(wrapper.find('[role="combobox"]').classes()).toContain('[@media(max-width:520px)]:hidden')
  })

  it('is shown at every width when asked to', () => {
    setActivePinia(createPinia())
    const wrapper = mount(UiLanguageSwitcher, {
      props: { always: true },
      global: { plugins: [i18n], stubs: { teleport: true }, renderStubDefaultSlot: true },
    })
    expect(wrapper.find('[role="combobox"]').classes()).not.toContain('[@media(max-width:520px)]:hidden')
  })
})
