// @vitest-environment node
/// <reference types="node" />
import { readFileSync } from 'node:fs'
import { describe, it, expect } from 'vitest'

const css = readFileSync(new URL('./tokens.css', import.meta.url), 'utf8')

describe('tokens.css dialog track', () => {
  it('shrinks the single track of every dialog box, including one with no data-slot', () => {
    const rule = /(\[role="dialog"\][^{]*)\{[^}]*grid-template-columns:\s*minmax\(0,\s*1fr\)/.exec(css)
    expect(rule?.[1]).toContain('[role="alertdialog"]')
    expect(rule?.[1]).not.toContain('data-slot="dialog-content"')
  })
})
