import { describe, it, expect, vi } from 'vitest'
import { mount } from '@vue/test-utils'
import { createI18n } from 'vue-i18n'
import NotFoundView from './NotFoundView.vue'
import { catalogs } from '../locales'

const push = vi.fn()
vi.mock('vue-router', () => ({ useRouter: () => ({ push }) }))

const i18n = createI18n({ legacy: false, locale: 'en', fallbackLocale: 'en', messages: catalogs as never })

describe('NotFoundView', () => {
  it('says the page does not exist and goes back to the dashboard', async () => {
    const w = mount(NotFoundView, { global: { plugins: [i18n] } })
    expect(w.get('h1').text()).toBe(catalogs.en.notFound.title)
    await w.get('button').trigger('click')
    expect(push).toHaveBeenCalledWith({ name: 'dashboard' })
  })
})
