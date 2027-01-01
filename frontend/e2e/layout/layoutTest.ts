import { test as base, expect } from '@playwright/test'
import { mockApi, type MockHandle, type MockOptions } from './mockApi'

export type Size = { width: number; height: number; touch: boolean }

// Phones and tablets are touch devices; the 1280 size is a laptop without touch. WIDE is a larger
// screen without touch, for the list and the sidebar.
export const SIZES: Size[] = [
  { width: 320, height: 640, touch: true },
  { width: 375, height: 667, touch: true },
  { width: 667, height: 375, touch: true },
  { width: 768, height: 1024, touch: true },
  { width: 1024, height: 768, touch: true },
  { width: 1280, height: 800, touch: false },
]
export const WIDE: Size = { width: 1440, height: 900, touch: false }

export const sizeName = (size: Size): string => `${size.width}x${size.height}`

// Signing out ends in a 401 from /auth/me, which the browser logs; that one is expected.
const isExpectedSignOut = (url: string, text: string): boolean => url.endsWith('/api/auth/me') && text.includes('401')

// Only what the admin itself logs counts: a browser extension or ad blocker logs its own requests.
const isOwnMessage = (url: string, baseURL: string | undefined): boolean => {
  try {
    return new URL(url).host === new URL(baseURL ?? '').host
  } catch {
    return url === ''
  }
}

// The page is sized and touch-enabled per test. Firefox has no mobile emulation, so `isMobile`
// stays off there and only its touch support is switched on. Every test runs behind the API mock,
// and fails when a request had no mock or the page raised an error.
export const test = base.extend<{ size: Size; mockOptions: MockOptions; mock: MockHandle }>({
  size: [SIZES[0], { option: true }],
  mockOptions: [{}, { option: true }],
  viewport: async ({ size }, use) => {
    await use({ width: size.width, height: size.height })
  },
  hasTouch: async ({ size }, use) => {
    await use(size.touch)
  },
  isMobile: async ({ size, browserName }, use) => {
    await use(size.touch && browserName !== 'firefox')
  },
  mock: [
    async ({ page, mockOptions, baseURL }, use) => {
      const handle = await mockApi(page, mockOptions)
      const raised: string[] = []
      page.on('pageerror', (error) => raised.push(`page error: ${error.message.slice(0, 120)}`))
      page.on('console', (message) => {
        const { url } = message.location()
        if (message.type() === 'error' && isOwnMessage(url, baseURL) && !isExpectedSignOut(url, message.text())) {
          raised.push(`console error: ${message.text().slice(0, 120)} (${url.slice(0, 120)})`)
        }
      })
      await use(handle)
      expect.soft(handle.unmatched, 'every /api request has a mock').toEqual([])
      expect.soft([...new Set(raised)], 'the page raised no errors').toEqual([])
    },
    { auto: true },
  ],
})

export { expect }
