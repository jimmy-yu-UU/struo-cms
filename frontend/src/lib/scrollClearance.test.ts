import { describe, it, expect, afterEach, vi } from 'vitest'
import { scrollClearance } from './scrollClearance'

afterEach(() => {
  vi.unstubAllGlobals()
  document.documentElement.style.scrollPaddingTop = ''
  document.documentElement.style.scrollPaddingBottom = ''
})

describe('scrollClearance', () => {
  it('reads the page scroll padding at the moment it is asked', () => {
    document.documentElement.style.scrollPaddingTop = '72px'
    expect(scrollClearance.top).toBe(72)
    expect(scrollClearance.bottom).toBe(0)
    document.documentElement.style.scrollPaddingBottom = '76px'
    expect(scrollClearance.bottom).toBe(76)
  })

  it('keeps a line of the window free of clearance in a window too short for both paddings', () => {
    document.documentElement.style.scrollPaddingTop = '72px'
    document.documentElement.style.scrollPaddingBottom = '76px'
    vi.stubGlobal('visualViewport', { height: 150 })
    expect(scrollClearance.top).toBe(72)
    expect(scrollClearance.bottom).toBe(30)
    vi.stubGlobal('visualViewport', { height: 100 })
    expect(scrollClearance.bottom).toBe(0)
  })

  it('leaves the bottom as it is when the window is tall enough', () => {
    document.documentElement.style.scrollPaddingTop = '72px'
    document.documentElement.style.scrollPaddingBottom = '76px'
    vi.stubGlobal('visualViewport', { height: 600 })
    expect(scrollClearance.bottom).toBe(76)
  })

  it('has no sideways clearance', () => {
    expect(scrollClearance.left).toBe(0)
    expect(scrollClearance.right).toBe(0)
  })
})
