import { describe, it, expect, vi, afterEach } from 'vitest'

const ID = '0b6f6a2e-7c1d-4f7e-9a53-0c5d2b1e9f10'
const SERVED = `/api/files/${ID}/content`

afterEach(() => {
  vi.unstubAllEnvs()
  vi.resetModules()
})

async function load(base?: string) {
  if (base !== undefined) vi.stubEnv('VITE_API_BASE_URL', base)
  vi.resetModules()
  return import('./brandLogo')
}

describe('brandLogoFileId', () => {
  it.each([undefined, 'https://api.example.com/api', 'https://api.example.com/api/'])(
    'extracts the id of the served logo path with base %s',
    async (base) => {
      const { brandLogoFileId } = await load(base)
      expect(brandLogoFileId(SERVED)).toBe(ID)
      expect(brandLogoFileId(`${SERVED}?v=2`)).toBe(ID)
    },
  )

  it('is null for no logo and for a URL that is not a managed file', async () => {
    const { brandLogoFileId } = await load()
    expect(brandLogoFileId(null)).toBeNull()
    expect(brandLogoFileId('https://cdn/logo.svg')).toBeNull()
  })
})

describe('brandLogoSrc', () => {
  it('stays the same-origin path for the default base', async () => {
    const { brandLogoSrc } = await load()
    expect(brandLogoSrc(SERVED)).toBe(SERVED)
  })

  it.each(['https://api.example.com/api', 'https://api.example.com/api/'])(
    'goes through the API origin for base %s',
    async (base) => {
      const { brandLogoSrc } = await load(base)
      expect(brandLogoSrc(SERVED)).toBe(`https://api.example.com/api/files/${ID}/content`)
      expect(brandLogoSrc(`${SERVED}?v=2`)).toBe(`https://api.example.com/api/files/${ID}/content?v=2`)
    },
  )

  it('leaves a foreign absolute URL that contains the managed path untouched, and yields no id for it', async () => {
    const { brandLogoSrc, brandLogoFileId } = await load('https://api.example.com/api')
    const foreign = `https://cdn.other.example/api/files/${ID}/content`
    expect(brandLogoSrc(foreign)).toBe(foreign)
    expect(brandLogoFileId(foreign)).toBeNull()
  })

  it('leaves a foreign URL and null untouched', async () => {
    const { brandLogoSrc } = await load('https://api.example.com/api')
    expect(brandLogoSrc('https://cdn/logo.svg')).toBe('https://cdn/logo.svg')
    expect(brandLogoSrc(null)).toBeNull()
  })
})
