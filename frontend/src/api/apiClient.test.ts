import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest'
import { ApiClient, ApiError, traceIdDetail } from './apiClient'
import { i18n } from '../i18n'

function mockFetch(status: number, body: unknown) {
  return vi.fn().mockResolvedValue({
    status,
    ok: status >= 200 && status < 300,
    headers: { get: () => null },
    json: async () => body,
    text: async () => JSON.stringify(body),
  } as unknown as Response)
}

describe('ApiClient', () => {
  beforeEach(() => vi.restoreAllMocks())

  it('putForm sends the form with the CSRF header and no Content-Type', async () => {
    const f = mockFetch(200, { success: true, data: { id: 'f1' } })
    vi.stubGlobal('fetch', f)
    const form = new FormData()
    form.append('file', new File(['x'], 'a.png'))
    const result = await new ApiClient('/api').putForm<{ id: string }>('/files/f1/content', form)
    expect(result).toEqual({ id: 'f1' })
    const [url, init] = f.mock.calls[0]
    expect(url).toBe('/api/files/f1/content')
    expect(init.method).toBe('PUT')
    expect(init.body).toBe(form)
    expect(init.headers).toEqual({ 'X-Struo-CSRF': '1' })
    expect(init.headers).not.toHaveProperty('Content-Type')
  })

  it('unwraps the data envelope on success', async () => {
    vi.stubGlobal('fetch', mockFetch(200, { success: true, data: { id: 'u1' } }))
    const c = new ApiClient('/api')
    const result = await c.get<{ id: string }>('/auth/me')
    expect(result).toEqual({ id: 'u1' })
  })

  it('putEnveloped returns the data and the meta of the envelope, with the CSRF header on the PUT', async () => {
    const f = mockFetch(200, { success: true, data: [1], meta: { version: 7 } })
    vi.stubGlobal('fetch', f)
    const result = await new ApiClient('/api').putEnveloped<number[], { version: number }>('/x?version=6', [2])
    expect(result).toEqual({ data: [1], meta: { version: 7 } })
    expect(f).toHaveBeenCalledWith('/api/x?version=6', expect.objectContaining({
      method: 'PUT', body: '[2]', headers: expect.objectContaining({ 'X-Struo-CSRF': '1' }),
    }))
  })

  it('putEnveloped reports an absent meta as undefined and still throws the ApiError of a failure', async () => {
    vi.stubGlobal('fetch', mockFetch(200, { success: true, data: [] }))
    expect(await new ApiClient('/api').putEnveloped('/x', [])).toEqual({ data: [], meta: undefined })
    vi.stubGlobal('fetch', mockFetch(409, { success: false, error: { code: 'VERSION_CONFLICT', message: 'm' } }))
    const err = await new ApiClient('/api').putEnveloped('/x', []).catch((e) => e) as ApiError
    expect(err).toBeInstanceOf(ApiError)
    expect(err.code).toBe('VERSION_CONFLICT')
  })

  it('putEnveloped answers an undefined data and meta for a 204 and for an empty body', async () => {
    const noContent = vi.fn().mockResolvedValue({ status: 204, ok: true, headers: { get: () => null } } as unknown as Response)
    vi.stubGlobal('fetch', noContent)
    expect(await new ApiClient('/api').putEnveloped('/x', [])).toEqual({ data: undefined, meta: undefined })
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({
      status: 200, ok: true, headers: { get: () => null }, text: async () => '',
    } as unknown as Response))
    expect(await new ApiClient('/api').putEnveloped('/x', [])).toEqual({ data: undefined, meta: undefined })
  })

  it('putEnveloped reads a body without an envelope as the data, with an undefined meta', async () => {
    vi.stubGlobal('fetch', mockFetch(200, [1, 2]))
    expect(await new ApiClient('/api').putEnveloped('/x', [])).toEqual({ data: [1, 2], meta: undefined })
    vi.stubGlobal('fetch', mockFetch(200, { data: [3] }))
    expect(await new ApiClient('/api').putEnveloped('/x', [])).toEqual({ data: [3], meta: undefined })
  })

  it('returns a null data payload as null (not the whole envelope)', async () => {
    vi.stubGlobal('fetch', mockFetch(200, { success: true, data: null }))
    const result = await new ApiClient('/api').get('/auth/me')
    expect(result).toBeNull()
  })

  it('falls back to data ?? payload for a non-enveloped JSON response', async () => {
    vi.stubGlobal('fetch', mockFetch(200, { data: { id: 'legacy' } }))
    const result = await new ApiClient('/api').get('/auth/me')
    expect(result).toEqual({ id: 'legacy' })
  })

  it('sends credentials: include', async () => {
    const f = mockFetch(200, { success: true, data: {} })
    vi.stubGlobal('fetch', f)
    await new ApiClient('/api').get('/auth/me')
    expect(f).toHaveBeenCalledWith('/api/auth/me', expect.objectContaining({ credentials: 'include' }))
  })

  it('throws an ApiError carrying status/code/message from the error envelope', async () => {
    vi.stubGlobal('fetch', mockFetch(401, { success: false, error: { code: 'UNAUTHORIZED', message: 'Invalid credentials.' } }))
    const c = new ApiClient('/api')
    const err = await c.get('/auth/me').catch((e) => e) as ApiError
    expect(err).toBeInstanceOf(ApiError)
    expect(err).toBeInstanceOf(Error)
    expect(err.status).toBe(401)
    expect(err.code).toBe('UNAUTHORIZED')
    expect(err.message).toBe('Invalid credentials.')
    expect(err.details).toBeUndefined()
  })

  it('carries VALIDATION details on the thrown ApiError', async () => {
    vi.stubGlobal('fetch', mockFetch(400, {
      success: false,
      error: { code: 'VALIDATION', message: 'One or more validation errors occurred.', details: [{ field: 'email', message: 'Email is required.' }] },
    }))
    const err = await new ApiClient('/api').post('/auth/login', {}).catch((e) => e) as ApiError
    expect(err).toBeInstanceOf(ApiError)
    expect(err.code).toBe('VALIDATION')
    expect(err.details).toEqual([{ field: 'email', message: 'Email is required.' }])
  })

  it('falls back to a default message on a non-JSON error body', async () => {
    const c = new ApiClient('/api')
    globalThis.fetch = vi.fn().mockResolvedValue({
      status: 500, ok: false,
      headers: { get: () => null },
      json: async () => { throw new Error('not json') },
      text: async () => 'oops',
    } as unknown as Response)
    const err = await c.get('/x').catch((e) => e) as ApiError
    expect(err).toBeInstanceOf(ApiError)
    expect(err.status).toBe(500)
    expect(err.message).toBe('Request failed (500)')
    expect(err.code).toBeUndefined()
  })

  it('turns a 413 with a non-JSON body into an ApiError carrying the status and no code', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({
      status: 413, ok: false, headers: { get: () => null },
      json: async () => { throw new Error('not json') }, text: async () => '<html>413 Request Entity Too Large</html>',
    } as unknown as Response))
    const err = await new ApiClient('/api').postForm('/files', new FormData()).catch((e) => e) as ApiError
    expect(err).toBeInstanceOf(ApiError)
    expect(err.status).toBe(413)
    expect(err.code).toBeUndefined()
    expect(err.details).toBeUndefined()
  })

  it('carries the limit detail of a PAYLOAD_TOO_LARGE envelope', async () => {
    vi.stubGlobal('fetch', mockFetch(413, {
      success: false,
      error: { code: 'PAYLOAD_TOO_LARGE', message: 'File exceeds the maximum size of 64 bytes.', details: [{ field: 'file', message: 'x', maxBytes: 64 }] },
    }))
    const err = await new ApiClient('/api').postForm('/files', new FormData()).catch((e) => e) as ApiError
    expect(err.status).toBe(413)
    expect(err.code).toBe('PAYLOAD_TOO_LARGE')
    expect(err.details?.[0].maxBytes).toBe(64)
  })

  it('words the generic failure message in the UI locale', async () => {
    i18n.global.locale.value = 'zh-TW'
    try {
      vi.stubGlobal('fetch', vi.fn().mockResolvedValue({
        status: 502, ok: false, headers: { get: () => null },
        json: async () => { throw new Error('not json') }, text: async () => '<html>',
      } as unknown as Response))
      const err = await new ApiClient('/api').get('/x').catch((e) => e) as ApiError
      expect(err.message).toBe('請求失敗（502）')
    } finally {
      i18n.global.locale.value = 'en'
    }
  })

  it('invokes the unauthorized handler on 401', async () => {
    vi.stubGlobal('fetch', mockFetch(401, { success: false, error: { code: 'UNAUTHORIZED', message: 'x' } }))
    const c = new ApiClient('/api')
    const onUnauth = vi.fn()
    c.setUnauthorizedHandler(onUnauth)
    await expect(c.get('/auth/me')).rejects.toThrow()
    expect(onUnauth).toHaveBeenCalledOnce()
  })

  it('getRaw returns the whole success envelope including meta', async () => {
    vi.stubGlobal('fetch', mockFetch(200, { success: true, data: [{ id: '1' }], meta: { total: 42, limit: 25, offset: 0 } }))
    const c = new ApiClient('/api')
    const result = await c.getRaw<{ data: unknown[]; meta: { total: number } }>('/items/article')
    expect(result).toEqual({ success: true, data: [{ id: '1' }], meta: { total: 42, limit: 25, offset: 0 } })
  })

  it('put unwraps the data envelope', async () => {
    globalThis.fetch = vi.fn().mockResolvedValue(
      new Response(JSON.stringify({ success: true, data: { id: '1' } }), { status: 200 }))
    const c = new ApiClient('/api')
    await expect(c.put('/items/article/1', { x: 1 })).resolves.toEqual({ id: '1' })
  })

  it('delete tolerates 204 no-content', async () => {
    globalThis.fetch = vi.fn().mockResolvedValue(new Response(null, { status: 204 }))
    const c = new ApiClient('/api')
    await expect(c.delete('/items/article/1')).resolves.toBeUndefined()
  })

  it('put throws an ApiError with the server code on non-2xx', async () => {
    globalThis.fetch = vi.fn().mockResolvedValue(
      new Response(JSON.stringify({ success: false, error: { code: 'BAD_USER_INPUT', message: 'nope' } }), { status: 400 }))
    const err = await new ApiClient('/api').put('/x', {}).catch((e) => e) as ApiError
    expect(err).toBeInstanceOf(ApiError)
    expect(err.code).toBe('BAD_USER_INPUT')
    expect(err.message).toBe('nope')
  })

  // Mutations carry the CSRF header; safe GETs do not.
  it('attaches the CSRF header on mutations', async () => {
    const f = mockFetch(200, { success: true, data: {} })
    vi.stubGlobal('fetch', f)
    await new ApiClient('/api').post('/items/article', { x: 1 })
    const headers = f.mock.calls[0][1].headers as Record<string, string>
    expect(headers['X-Struo-CSRF']).toBe('1')
  })

  it('does not attach the CSRF header on GET', async () => {
    const f = mockFetch(200, { success: true, data: {} })
    vi.stubGlobal('fetch', f)
    await new ApiClient('/api').get('/auth/me')
    const headers = (f.mock.calls[0][1].headers ?? {}) as Record<string, string>
    expect(headers['X-Struo-CSRF']).toBeUndefined()
  })

  it('exposes Retry-After as retryAfterSeconds on the thrown ApiError', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(
      new Response(JSON.stringify({ success: false, error: { code: 'TOO_MANY_REQUESTS', message: 'nope' } }), {
        status: 429,
        headers: { 'Content-Type': 'application/json', 'Retry-After': '42' },
      }),
    ))
    const c = new ApiClient('/api')

    await expect(c.get('/whatever')).rejects.toMatchObject({
      status: 429,
      code: 'TOO_MANY_REQUESTS',
      retryAfterSeconds: 42,
    })
  })

  it('leaves retryAfterSeconds undefined when Retry-After is absent', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(
      new Response(JSON.stringify({ success: false, error: { code: 'BAD_USER_INPUT', message: 'nope' } }), {
        status: 400,
        headers: { 'Content-Type': 'application/json' },
      }),
    ))
    const c = new ApiClient('/api')

    const err = await c.get('/whatever').catch((e) => e) as ApiError
    expect(err).toBeInstanceOf(ApiError)
    expect(err.retryAfterSeconds).toBeUndefined()
  })

  it('ignores a non-numeric Retry-After rather than storing NaN', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(
      new Response(JSON.stringify({ success: false, error: { code: 'TOO_MANY_REQUESTS', message: 'nope' } }), {
        status: 429,
        headers: { 'Content-Type': 'application/json', 'Retry-After': 'Wed, 21 Oct 2015 07:28:00 GMT' },
      }),
    ))
    const c = new ApiClient('/api')

    const err = await c.get('/whatever').catch((e) => e) as ApiError
    expect(err).toBeInstanceOf(ApiError)
    expect(err.retryAfterSeconds).toBeUndefined()
  })

  describe('trace id', () => {
    const serverFault = (status: number, traceId?: string) =>
      mockFetch(status, { success: false, error: { code: 'X', message: 'Server broke.', ...(traceId ? { traceId } : {}) } })

    it('keeps the trace id and appends it to the message of a 5xx', async () => {
      vi.stubGlobal('fetch', serverFault(500, 'abc123'))
      const err = await new ApiClient('/api').get('/x').catch((e) => e) as ApiError
      expect(err.traceId).toBe('abc123')
      expect(err.message).toBe('Server broke. (Trace ID: abc123)')
    })

    it('appends it to the fallback message when the 5xx body has none', async () => {
      vi.stubGlobal('fetch', mockFetch(503, { success: false, error: { traceId: 'abc123' } }))
      const err = await new ApiClient('/api').get('/x').catch((e) => e) as ApiError
      expect(err.message).toContain('abc123')
      expect(err.message).toContain('503')
    })

    it('leaves a 5xx without a trace id unchanged', async () => {
      vi.stubGlobal('fetch', serverFault(500))
      const err = await new ApiClient('/api').get('/x').catch((e) => e) as ApiError
      expect(err.traceId).toBeUndefined()
      expect(err.message).toBe('Server broke.')
    })

    it('leaves a 4xx message unchanged and does not show the id', async () => {
      vi.stubGlobal('fetch', serverFault(404, 'abc123'))
      const err = await new ApiClient('/api').get('/x').catch((e) => e) as ApiError
      expect(err.message).toBe('Server broke.')
      expect(traceIdDetail(err)).toBeUndefined()
    })

    it('traceIdDetail gives the localized line for a 5xx ApiError only', () => {
      expect(traceIdDetail(new ApiError(500, 'm', 'X', undefined, undefined, 'abc123'))).toBe('Trace ID: abc123')
      expect(traceIdDetail(new ApiError(500, 'm'))).toBeUndefined()
      expect(traceIdDetail(new ApiError(400, 'm', 'X', undefined, undefined, 'abc123'))).toBeUndefined()
      expect(traceIdDetail(new Error('boom'))).toBeUndefined()
      expect(traceIdDetail(undefined)).toBeUndefined()
    })
  })

  describe('fixed server sentences by error code', () => {
    const unavailable = (status: number, code: string, retryAfter?: string) =>
      vi.fn().mockResolvedValue(new Response(
        JSON.stringify({ success: false, error: { code, message: 'Server sentence.' } }),
        { status, headers: { 'Content-Type': 'application/json', ...(retryAfter ? { 'Retry-After': retryAfter } : {}) } },
      ))
    const failure = async () => await new ApiClient('/api').get('/x').catch((e) => e) as ApiError

    beforeEach(() => { i18n.global.locale.value = 'zh-TW' })
    afterEach(() => { i18n.global.locale.value = 'en' })

    it('words DATABASE_UNAVAILABLE in the interface language, with the wait when Retry-After came', async () => {
      vi.stubGlobal('fetch', unavailable(503, 'DATABASE_UNAVAILABLE', '5'))
      expect((await failure()).message).toBe('資料庫暫時無法使用，請於 5 秒後再試。')
    })

    it('words DATABASE_UNAVAILABLE without a wait when there is no Retry-After', async () => {
      vi.stubGlobal('fetch', unavailable(503, 'DATABASE_UNAVAILABLE'))
      expect((await failure()).message).toBe('資料庫暫時無法使用，請稍後再試。')
    })

    it('words SEARCH_UNAVAILABLE in the interface language', async () => {
      vi.stubGlobal('fetch', unavailable(503, 'SEARCH_UNAVAILABLE'))
      expect((await failure()).message).toBe('搜尋暫時無法使用，請稍後再試。')
    })

    it('words the same codes in English', async () => {
      i18n.global.locale.value = 'en'
      vi.stubGlobal('fetch', unavailable(503, 'DATABASE_UNAVAILABLE', '5'))
      expect((await failure()).message).toBe('The database is temporarily unavailable. Please try again in 5 seconds.')
      vi.stubGlobal('fetch', unavailable(503, 'SEARCH_UNAVAILABLE'))
      expect((await failure()).message).toBe('Search is temporarily unavailable. Please try again later.')
    })

    it('keeps the trace id suffix after the localized sentence', async () => {
      vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(
        JSON.stringify({ success: false, error: { code: 'DATABASE_UNAVAILABLE', message: 'Server sentence.', traceId: 'abc123' } }),
        { status: 503, headers: { 'Content-Type': 'application/json' } },
      )))
      const err = await failure()
      expect(err.message).toBe('資料庫暫時無法使用，請稍後再試。（追蹤碼：abc123）')
      expect(err.traceId).toBe('abc123')
    })

    it('shows the server sentence for a code it has no sentence for', async () => {
      vi.stubGlobal('fetch', unavailable(500, 'INTERNAL_SERVER_ERROR'))
      expect((await failure()).message).toBe('Server sentence.')
    })

    it('leaves the code, status and retryAfterSeconds of the error as the server sent them', async () => {
      vi.stubGlobal('fetch', unavailable(503, 'DATABASE_UNAVAILABLE', '5'))
      expect(await failure()).toMatchObject({ status: 503, code: 'DATABASE_UNAVAILABLE', retryAfterSeconds: 5 })
    })
  })
})

describe('ApiClient 2xx body that is not JSON', () => {
  it('throws an ApiError that names an unexpected response, not a SyntaxError', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({
      status: 200, ok: true, headers: { get: () => null }, text: async () => '<html>proxy</html>',
    } as unknown as Response))
    const err = await new ApiClient('/api').get('/x').catch((e) => e)
    expect(err).toBeInstanceOf(ApiError)
    expect(err).toMatchObject({ status: 200, message: i18n.global.t('common.unexpectedResponse') })
  })
})

describe('ApiClient.getFile', () => {
  const fileResponse = (status: number, headers: Record<string, string>, bytes: Uint8Array = new Uint8Array([0, 1, 255])) =>
    new Response(bytes as BodyInit, { status, headers })

  it('returns the bytes unchanged and reads the name from Content-Disposition', async () => {
    const sent = new Uint8Array([0, 1, 2, 254, 255])
    const f = vi.fn().mockResolvedValue(fileResponse(200, { 'Content-Type': 'application/octet-stream', 'Content-Disposition': 'attachment; filename="r.xlsx"' }, sent))
    vi.stubGlobal('fetch', f)
    const file = await new ApiClient('/api').getFile('/export')
    expect(file.fileName).toBe('r.xlsx')
    expect(new Uint8Array(await file.blob.arrayBuffer())).toEqual(sent)
    expect(f).toHaveBeenCalledWith('/api/export', { method: 'GET', credentials: 'include', headers: undefined, body: undefined })
  })

  it('reports a missing name, an RFC 5987 name and a plain name', async () => {
    const run = async (cd?: string) => {
      vi.stubGlobal('fetch', vi.fn().mockResolvedValue(fileResponse(200, cd ? { 'Content-Disposition': cd } : {})))
      return (await new ApiClient('/api').getFile('/x')).fileName
    }
    expect(await run()).toBeUndefined()
    expect(await run("attachment; filename*=UTF-8''%E7%94%A2.xlsx")).toBe('產.xlsx')
    expect(await run('attachment; filename=a.csv')).toBe('a.csv')
  })

  it('throws an ApiError with code and message for 403 and with the trace id for 500', async () => {
    const body = (code: string, extra = {}) => JSON.stringify({ success: false, error: { code, message: 'Nope.', ...extra } })
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(body('FORBIDDEN'), { status: 403 })))
    const forbidden = await new ApiClient('/api').getFile('/x').catch((e) => e) as ApiError
    expect(forbidden).toBeInstanceOf(ApiError)
    expect(forbidden).toMatchObject({ status: 403, code: 'FORBIDDEN', message: 'Nope.' })
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(body('X', { traceId: 't1' }), { status: 500 })))
    const fault = await new ApiClient('/api').getFile('/x').catch((e) => e) as ApiError
    expect(fault).toMatchObject({ status: 500, code: 'X', traceId: 't1' })
    expect(fault.message).toContain('Nope.')
    expect(fault.message).toContain('t1')
  })

  it('calls the unauthorized handler once on 401 and rejects', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response('{}', { status: 401 })))
    const client = new ApiClient('/api')
    const handler = vi.fn()
    client.setUnauthorizedHandler(handler)
    await expect(client.getFile('/x')).rejects.toBeInstanceOf(ApiError)
    expect(handler).toHaveBeenCalledTimes(1)
  })

  it('rejects a text/html 200 without Content-Disposition as an unexpected response', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(fileResponse(200, { 'Content-Type': 'text/html; charset=utf-8' })))
    const err = await new ApiClient('/api').getFile('/x').catch((e) => e)
    expect(err).toBeInstanceOf(ApiError)
    expect(err).toMatchObject({ status: 200, message: i18n.global.t('common.unexpectedResponse') })
  })

  it('rejects a 204 as an unexpected response', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(null, { status: 204 })))
    const err = await new ApiClient('/api').getFile('/x').catch((e) => e)
    expect(err).toBeInstanceOf(ApiError)
    expect(err).toMatchObject({ status: 204, message: i18n.global.t('common.unexpectedResponse') })
  })

  it('returns a 200 with zero bytes as an empty file', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(fileResponse(200, { 'Content-Disposition': 'attachment; filename="e.csv"' }, new Uint8Array())))
    const file = await new ApiClient('/api').getFile('/x')
    expect(file.blob.size).toBe(0)
    expect(file.fileName).toBe('e.csv')
  })

  it('returns a text/html body that carries Content-Disposition', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(fileResponse(200, { 'Content-Type': 'text/html', 'Content-Disposition': 'attachment; filename="p.html"' })))
    expect((await new ApiClient('/api').getFile('/x')).fileName).toBe('p.html')
  })
})
