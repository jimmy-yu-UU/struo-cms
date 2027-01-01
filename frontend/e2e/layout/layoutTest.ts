import { test as base, expect } from '@playwright/test'

export type Size = { width: number; height: number; touch: boolean }

// Phones and tablets are touch devices; the laptop size is not. The last size is a wide monitor.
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

// The page is sized and touch-enabled per test. Firefox has no mobile emulation, so `isMobile`
// stays off there and only its touch support is switched on.
export const test = base.extend<{ size: Size }>({
  size: [SIZES[0], { option: true }],
  viewport: async ({ size }, use) => {
    await use({ width: size.width, height: size.height })
  },
  hasTouch: async ({ size }, use) => {
    await use(size.touch)
  },
  isMobile: async ({ size, browserName }, use) => {
    await use(size.touch && browserName !== 'firefox')
  },
})

export { expect }
