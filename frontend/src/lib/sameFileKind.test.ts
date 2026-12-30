import { describe, it, expect } from 'vitest'
import { isSameFileKind } from './sameFileKind'

const OCTET = 'application/octet-stream'

function next(name: string, type: string): File {
  return new File(['x'], name, { type })
}

describe('isSameFileKind', () => {
  it.each([
    ['a.zip', 'application/x-zip-compressed', 'b.ZIP', 'application/zip'],
    ['a.csv', 'text/csv', 'b.csv', 'application/vnd.ms-excel'],
    ['a.md', 'text/markdown', 'b.md', ''],
    ['a.jpg', 'image/jpeg', 'b.jpeg', 'image/jpeg'],
    ['a', OCTET, 'b', OCTET],
    ['a', OCTET, 'b', ''],
    ['a.jpg', 'image/jpeg', 'b.JPEG', 'IMAGE/JPEG; charset=x'],
    ['a.', OCTET, 'b.', OCTET],
    ['.env', 'text/plain', 'x.env', 'text/plain'],
  ])('accepts %s (%s) <- %s (%s)', (name, type, nextName, nextType) => {
    expect(isSameFileKind({ fileName: name, contentType: type }, next(nextName, nextType))).toBe(true)
  })

  it.each([
    ['a.jpg', 'image/jpeg', 'b.webp', 'image/webp'],
    ['a.pdf', 'application/pdf', 'b.docx', 'application/vnd.openxmlformats-officedocument.wordprocessingml.document'],
    ['a.dwg', OCTET, 'b.psd', OCTET],
    ['a.png', 'image/png', 'b', OCTET],
    ['a.', 'text/plain', 'b.', 'text/csv'],
    ['.env', 'text/plain', 'b.txt', 'text/csv'],
  ])('refuses %s (%s) <- %s (%s)', (name, type, nextName, nextType) => {
    expect(isSameFileKind({ fileName: name, contentType: type }, next(nextName, nextType))).toBe(false)
  })

  it('does not mutate its inputs', () => {
    const current = Object.freeze({ fileName: 'a.png', contentType: 'image/png' })
    expect(() => isSameFileKind(current, next('b.png', 'image/png'))).not.toThrow()
  })
})
