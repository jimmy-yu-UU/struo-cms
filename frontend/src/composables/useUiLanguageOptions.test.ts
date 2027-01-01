import { describe, it, expect, beforeEach, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { defineComponent } from 'vue'
import { mount } from '@vue/test-utils'
import { useUiLanguageOptions } from './useUiLanguageOptions'
import { useUiLocaleStore } from '../stores/uiLocaleStore'
import { i18n } from '../i18n'

function inSetup(): ReturnType<typeof useUiLanguageOptions> {
  let result: ReturnType<typeof useUiLanguageOptions> | undefined
  mount(
    defineComponent({ setup() { result = useUiLanguageOptions(); return () => null } }),
    { global: { plugins: [i18n] } },
  )
  return result!
}

describe('useUiLanguageOptions', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    localStorage.clear()
    i18n.global.locale.value = 'en'
    useUiLocaleStore().apply('en')
  })

  it('lists the enabled locales in order with their language names', () => {
    useUiLocaleStore().enabled = ['zh-TW', 'en']
    expect(inSetup().options.value).toEqual([
      { value: 'zh-TW', label: '繁體中文' },
      { value: 'en', label: 'English' },
    ])
  })

  it('is switchable only with more than one enabled locale', () => {
    const store = useUiLocaleStore()
    store.enabled = ['en']
    expect(inSetup().switchable.value).toBe(false)
    store.enabled = ['zh-TW', 'en']
    expect(inSetup().switchable.value).toBe(true)
  })

  it('choose sets a known locale and ignores anything else', () => {
    const store = useUiLocaleStore()
    const spy = vi.spyOn(store, 'set')
    const { choose } = inSetup()
    choose('zh-TW')
    expect(spy).toHaveBeenCalledWith('zh-TW')
    expect(store.locale).toBe('zh-TW')
    choose('fr')
    expect(spy).toHaveBeenCalledTimes(1)
    choose(undefined)
    expect(spy).toHaveBeenCalledTimes(1)
  })
})
