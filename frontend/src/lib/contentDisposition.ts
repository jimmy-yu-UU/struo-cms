type Param = { name: string; value: string }

function isControl(code: number): boolean {
  return code < 0x20 || (code >= 0x7f && code <= 0x9f)
}

// Reads a quoted string starting after its opening quote; a backslash escapes the next character.
// An unterminated string runs to the end of the header.
function readQuoted(text: string, start: number): { value: string; next: number } {
  let value = ''
  let i = start
  while (i < text.length && text[i] !== '"') {
    if (text[i] === '\\' && i + 1 < text.length) i += 1
    value += text[i]
    i += 1
  }
  return { value, next: i + 1 }
}

function skipSpaces(text: string, start: number): number {
  let i = start
  while (i < text.length && (text[i] === ' ' || text[i] === '\t')) i += 1
  return i
}

// Reads one `name=value` parameter (or a bare token) and returns the position after its `;`.
function readParam(text: string, start: number): { param: Param; next: number } {
  let i = start
  while (i < text.length && text[i] !== '=' && text[i] !== ';') i += 1
  const name = text.slice(start, i).trim().toLowerCase()
  if (text[i] !== '=') return { param: { name, value: '' }, next: i + 1 }
  i = skipSpaces(text, i + 1)
  if (text[i] === '"') {
    const quoted = readQuoted(text, i + 1)
    let next = quoted.next
    while (next < text.length && text[next] !== ';') next += 1
    return { param: { name, value: quoted.value }, next: next + 1 }
  }
  const end = text.indexOf(';', i)
  const stop = end === -1 ? text.length : end
  return { param: { name, value: text.slice(i, stop).trim() }, next: stop + 1 }
}

// The parameters after the disposition type, in order.
function parseParams(header: string): Param[] {
  const params: Param[] = []
  const typeEnd = header.indexOf(';')
  let i = typeEnd === -1 ? header.length : typeEnd + 1
  while (i < header.length) {
    const { param, next } = readParam(header, i)
    if (param.name) params.push(param)
    i = next
  }
  return params
}

// A usable file name: no control characters, no directories; undefined when nothing is left.
function cleanName(raw: string): string | undefined {
  const printable = Array.from(raw).filter((c) => !isControl(c.codePointAt(0) ?? 0)).join('')
  const base = printable.split(/[\\/]/).at(-1)?.trim() ?? ''
  return base === '' || base === '.' || base === '..' ? undefined : base
}

// RFC 5987 `charset'language'percent-encoded`; only UTF-8 is decoded.
function decodeExtended(value: string): string | undefined {
  const first = value.indexOf("'")
  const second = first === -1 ? -1 : value.indexOf("'", first + 1)
  if (second === -1 || value.slice(0, first).toLowerCase() !== 'utf-8') return undefined
  try {
    return decodeURIComponent(value.slice(second + 1))
  } catch {
    return undefined
  }
}

function firstValue(params: Param[], name: string): string | undefined {
  return params.find((p) => p.name === name)?.value
}

export function fileNameFromContentDisposition(header: string | null): string | undefined {
  if (!header) return undefined
  const params = parseParams(header)
  const extended = firstValue(params, 'filename*')
  const decoded = extended === undefined ? undefined : decodeExtended(extended)
  const fromExtended = decoded === undefined ? undefined : cleanName(decoded)
  if (fromExtended !== undefined) return fromExtended
  const plain = firstValue(params, 'filename')
  return plain === undefined ? undefined : cleanName(plain)
}
