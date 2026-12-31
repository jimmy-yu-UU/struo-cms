import { describe, it, expect, vi } from 'vitest'
import type { Extensions } from '@/lib/extensions'

describe('the fork-owned extension registry', () => {
  it('loads and holds the three action arrays', async () => {
    const actual = await vi.importActual<{ default: Extensions }>('@/extensions')
    expect(Object.keys(actual.default).sort()).toEqual(['formActions', 'listActions', 'rowActions'])
    for (const list of Object.values(actual.default)) expect(Array.isArray(list)).toBe(true)
  })

  it('is replaced by an empty registry in every test, by alias and by relative path', async () => {
    const actual = await vi.importActual<{ default: Extensions }>('@/extensions')
    const byAlias = (await import('@/extensions')).default
    const byPath = (await import('../src/extensions/index')).default
    for (const registry of [byAlias, byPath]) {
      expect(registry).not.toBe(actual.default)
      expect(registry).toEqual({ listActions: [], rowActions: [], formActions: [] })
    }
  })
})
