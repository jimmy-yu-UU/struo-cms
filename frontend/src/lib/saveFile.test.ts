import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest'
import { saveFile } from './saveFile'

describe('saveFile', () => {
  const originalCreate = URL.createObjectURL
  const originalRevoke = URL.revokeObjectURL
  let create: ReturnType<typeof vi.fn>
  let revoke: ReturnType<typeof vi.fn>
  let clicked: Array<{ download: string; href: string; attached: boolean }>

  beforeEach(() => {
    vi.useFakeTimers()
    create = vi.fn(() => 'blob:mock')
    revoke = vi.fn()
    URL.createObjectURL = create as typeof URL.createObjectURL
    URL.revokeObjectURL = revoke as typeof URL.revokeObjectURL
    clicked = []
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) {
      clicked.push({ download: this.download, href: this.href, attached: document.body.contains(this) })
    })
  })
  afterEach(() => {
    vi.useRealTimers()
    vi.restoreAllMocks()
    URL.createObjectURL = originalCreate
    URL.revokeObjectURL = originalRevoke
  })

  it('clicks an attached link with the file name, removes it, and revokes the URL after 60 s', () => {
    saveFile({ blob: new Blob(['x']), fileName: 'a.xlsx' }, 'fallback.xlsx')
    expect(clicked).toEqual([{ download: 'a.xlsx', href: 'blob:mock', attached: true }])
    expect(document.querySelector('a[download]')).toBeNull()
    vi.advanceTimersByTime(59_999)
    expect(revoke).not.toHaveBeenCalled()
    vi.advanceTimersByTime(1)
    expect(revoke).toHaveBeenCalledExactlyOnceWith('blob:mock')
  })

  it('uses the fallback name when the file has none', () => {
    saveFile({ blob: new Blob(['x']), fileName: undefined }, 'fallback.xlsx')
    expect(clicked[0].download).toBe('fallback.xlsx')
  })

  it('still removes the link and revokes the URL when the click throws', () => {
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => { throw new Error('blocked') })
    expect(() => saveFile({ blob: new Blob(['x']), fileName: 'a.csv' }, 'f.csv')).toThrow('blocked')
    expect(document.querySelector('a[download]')).toBeNull()
    vi.advanceTimersByTime(60_000)
    expect(revoke).toHaveBeenCalledExactlyOnceWith('blob:mock')
  })
})
