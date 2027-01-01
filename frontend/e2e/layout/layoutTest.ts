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
  { width: 820, height: 1180, touch: true },
  { width: 1024, height: 768, touch: true },
  { width: 1280, height: 800, touch: false },
]
export const WIDE: Size = { width: 1440, height: 900, touch: false }
// A laptop window that is short: a navigation with many entries does not fit its height.
export const SHORT: Size = { width: 1280, height: 400, touch: false }

export const sizeName = (size: Size): string => `${size.width}x${size.height}`

// The login page asks /auth/me whether anybody is signed in and gets a 401, which the browser logs;
// that message is expected.
const isSignedOutCheck = (url: string, text: string): boolean => url.endsWith('/api/auth/me') && text.includes('401')

// A refused save or delete is answered with 400 or 422; the browser logs it as an error of its own.
const isExpectedRejection = (url: string, text: string): boolean => url.includes('/api/items/') && /status of (400|422)/.test(text)

// A refused sign-in is answered with 401; the browser logs it as an error of its own.
const isRefusedSignIn = (url: string, text: string): boolean => url.endsWith('/api/auth/login') && text.includes('401')

// Only what the admin itself logs counts: a browser extension or ad blocker logs its own requests.
const isOwnMessage = (url: string, baseURL: string | undefined): boolean => {
  try {
    return new URL(url).host === new URL(baseURL ?? '').host
  } catch {
    return url === ''
  }
}

// What the engines report for a request cut short because the page went elsewhere, which is not a
// failure of the page. Any other text, such as net::ERR_CONNECTION_ABORTED, is.
const NAVIGATION_ABORTS = new Set(['net::ERR_ABORTED', 'NS_BINDING_ABORTED', 'Load request cancelled'])
const isNavigationAbort = (errorText: string | undefined): boolean => NAVIGATION_ABORTS.has(errorText ?? '')

// The page is sized and touch-enabled per test. Firefox has no mobile emulation, so `isMobile`
// stays off there and only its touch support is switched on. Every test runs behind the API mock,
// and fails when an API request had no mock or went to another origin, or when the admin page raised
// an error, failed to load one of its own files or logged one to the console. Requests of the page to
// other origins cannot be told from those of a browser extension or ad blocker, so only the messages
// logged by the admin's own origin are judged.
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
      const origin = baseURL ? new URL(baseURL).origin : undefined
      const handle = await mockApi(page, mockOptions, origin)
      const raised: string[] = []
      page.on('pageerror', (error) => raised.push(`page error: ${error.message.slice(0, 120)}`))
      page.on('console', (message) => {
        const { url } = message.location()
        if (message.type() === 'error' && isOwnMessage(url, baseURL) && !isSignedOutCheck(url, message.text()) && !isExpectedRejection(url, message.text()) && !isRefusedSignIn(url, message.text())) {
          raised.push(`console error: ${message.text().slice(0, 120)} (${url.slice(0, 120)})`)
        }
      })
      page.on('requestfailed', (request) => {
        if (origin && request.url().startsWith(origin) && !isNavigationAbort(request.failure()?.errorText)) {
          raised.push(`request failed: ${request.url().slice(0, 120)} ${request.failure()?.errorText}`)
        }
      })
      page.on('response', (response) => {
        if (origin && response.url().startsWith(origin) && response.status() >= 400 && !response.url().startsWith(`${origin}/api/`)) {
          raised.push(`${response.status()} for ${response.url().slice(0, 120)}`)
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
