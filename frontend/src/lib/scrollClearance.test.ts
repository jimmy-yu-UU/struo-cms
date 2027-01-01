import { describe, it, expect, afterEach } from 'vitest'
import { scrollClearance } from './scrollClearance'

afterEach(() => {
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

  it('has no sideways clearance', () => {
    expect(scrollClearance.left).toBe(0)
    expect(scrollClearance.right).toBe(0)
  })
})
