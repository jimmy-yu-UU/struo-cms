// The connection-error screen is shown from inside bootSession(), so the saved UI language has to be
// applied before it runs. main.ts executes on import: it is imported here with the router, the root
// component and bootSession replaced, and the locale active at the moment bootSession is called is recorded.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest'
import { UI_LOCALE_STORAGE_KEY } from '../src/theme/resolveInitialUiLocale'

const { seen } = vi.hoisted(() => ({ seen: { locale: null as string | null, calls: 0 } }))

vi.mock('../src/boot/bootSession', async () => {
  const { i18n } = await import('../src/i18n')
  return {
    bootSession: vi.fn(async () => {
      seen.calls += 1
      seen.locale = i18n.global.locale.value
    }),
  }
})
vi.mock('../src/router', () => ({ default: { install() {} } }))
vi.mock('../src/router/chunkLoadRecovery', () => ({ installChunkLoadRecovery: vi.fn() }))
vi.mock('../src/App.vue', () => ({ default: { render: () => null } }))

describe('main.ts boot order', () => {
  beforeEach(() => {
    seen.locale = null
    seen.calls = 0
    document.body.innerHTML = '<div id="app"></div>'
    localStorage.setItem(UI_LOCALE_STORAGE_KEY, 'zh-TW')
    vi.resetModules()
  })

  afterEach(() => localStorage.removeItem(UI_LOCALE_STORAGE_KEY))

  it('has applied the saved UI locale when bootSession runs', async () => {
    await import('../src/main')
    expect(seen.calls).toBe(1)
    expect(seen.locale).toBe('zh-TW')
  })
})
