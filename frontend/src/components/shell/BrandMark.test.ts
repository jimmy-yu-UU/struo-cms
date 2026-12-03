import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest'
import { mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import BrandMark from './BrandMark.vue'
import { useAppConfigStore } from '../../stores/appConfigStore'

describe('BrandMark', () => {
  beforeEach(() => setActivePinia(createPinia()))
  afterEach(() => {
    vi.unstubAllEnvs()
    vi.resetModules()
  })

  it('renders the letter mark when no logo is configured', () => {
    const store = useAppConfigStore()
    store.brandName = 'Acme'
    store.brandLogoUrl = null
    const wrapper = mount(BrandMark)
    expect(wrapper.find('img').exists()).toBe(false)
    expect(wrapper.find('span').text()).toBe('A')
  })

  it('renders the logo image when a logo URL is configured', () => {
    const store = useAppConfigStore()
    store.brandName = 'Acme'
    store.brandLogoUrl = 'https://cdn/logo.svg'
    const wrapper = mount(BrandMark)
    const img = wrapper.find('img')
    expect(img.exists()).toBe(true)
    expect(img.attributes('src')).toBe('https://cdn/logo.svg')
    // Decorative: the brand name is always rendered as text beside the mark.
    expect(img.attributes('alt')).toBe('')
    expect(wrapper.find('span').exists()).toBe(false)
  })

  it('loads a managed logo through the API client base', async () => {
    vi.stubEnv('VITE_API_BASE_URL', 'https://api.example.com/api/')
    vi.resetModules()
    const { default: Mark } = await import('./BrandMark.vue')
    const { useAppConfigStore: useStore } = await import('../../stores/appConfigStore')
    const store = useStore()
    store.brandLogoUrl = '/api/files/abc-1/content'
    const wrapper = mount(Mark)
    expect(wrapper.find('img').attributes('src')).toBe('https://api.example.com/api/files/abc-1/content')
  })
})
