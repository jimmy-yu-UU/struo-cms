import { describe, it, expect, vi, afterEach } from 'vitest'
import { ApiClient, apiBaseUrl } from './apiClient'

describe('apiBaseUrl', () => {
  it('defaults to /api when no env override is set', () => {
    expect(apiBaseUrl).toBe('/api')
  })
})

describe('ApiClient base URL', () => {
  it.each([
    ['https://x.example/api', 'https://x.example/api'],
    ['https://x.example/api/', 'https://x.example/api'],
    ['https://x.example/api///', 'https://x.example/api'],
    ['/api/', '/api'],
  ])('joins %s and a path with exactly one slash', (base, expected) => {
    const client = new ApiClient(base)
    expect(client.urlFor('/files/1/content')).toBe(`${expected}/files/1/content`)
    expect(client.urlFor('')).toBe(expected)
  })
})

describe('a configured cross-origin base URL', () => {
  afterEach(() => {
    vi.unstubAllEnvs()
    vi.resetModules()
  })

  it.each(['https://api.example.com/api', 'https://api.example.com/api/'])(
    'keeps managed image src recognition working for %s',
    async (base) => {
      vi.stubEnv('VITE_API_BASE_URL', base)
      vi.resetModules()
      const { fileContentDisplayUrl, fileContentPath, normalizeForStorage } = await import('../lib/richTextImages')
      const id = '0b6f6a2e-7c1d-4f7e-9a53-0c5d2b1e9f10'
      expect(fileContentDisplayUrl(id)).toBe(`https://api.example.com/api/files/${id}/content`)
      const out = normalizeForStorage(`<img src="${fileContentDisplayUrl(id)}?width=3" alt="a">`)
      expect(out).toContain(`src="${fileContentPath(id)}?width=3"`)
    },
  )
})
