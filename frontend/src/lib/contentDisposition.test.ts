import { describe, it, expect } from 'vitest'
import { fileNameFromContentDisposition } from './contentDisposition'

describe('fileNameFromContentDisposition', () => {
  const cases: Array<[string | null, string | undefined]> = [
    [null, undefined],
    ['attachment', undefined],
    ['attachment; filename="report.xlsx"', 'report.xlsx'],
    ['attachment; filename=report.xlsx', 'report.xlsx'],
    [`attachment; filename="=?utf-8?B?eA==?="; filename*=UTF-8''%E7%94%A2%E5%93%81.xlsx`, '產品.xlsx'],
    [`attachment; filename*=utf-8'zh-TW'%E7%94%A2.xlsx`, '產.xlsx'],
    [`attachment; filename="fallback.xlsx"; filename*=UTF-8''%E7%9`, 'fallback.xlsx'],
    ['attachment; filename="a;b \\"c\\".xlsx"', 'a;b "c".xlsx'],
    ['attachment; filename="..\\\\..\\\\a.xlsx"', 'a.xlsx'],
    ['attachment; filename="../x/b.xlsx"', 'b.xlsx'],
    ['attachment; filename=""', undefined],
    ['ATTACHMENT; FILENAME="A.csv"', 'A.csv'],
    ['attachment; filename="x; filename=evil.exe"; filename=real.csv', 'x; filename=evil.exe'],
    ['attachment; note="a; filename=evil.exe"; filename=real.csv', 'real.csv'],
    [`attachment; filename="fb.csv"; filename*=iso-8859-1''%E9.csv`, 'fb.csv'],
    ['attachment; filename=".."', undefined],
    ['attachment; filename="."', undefined],
    ['attachment; filename="a\u0000b\nc.csv"', 'abc.csv'],
    [`attachment; filename*=UTF-8''a%00b.csv`, 'ab.csv'],
    ['attachment; filename="unterminated', 'unterminated'],
    [`attachment; filename*=UTF-8''a%C2%85b.csv`, 'ab.csv'],
    ['attachment; filename="a\u0085b.csv"', 'ab.csv'],
  ]
  it.each(cases)('%j -> %j', (header, expected) => {
    expect(fileNameFromContentDisposition(header)).toBe(expected)
  })

  it('stays fast on a long hostile header', () => {
    const header = `attachment; ${';'.repeat(200000)}filename="${'\\'.repeat(200000)}`
    expect(fileNameFromContentDisposition(header)).toBeUndefined()
  })
})
