import { describe, it, expect, vi, beforeEach } from 'vitest'
import { filesApi } from './filesApi'
import { apiClient } from './apiClient'

describe('filesApi', () => {
  beforeEach(() => vi.restoreAllMocks())

  it('upload posts multipart with part name "file" and returns metadata', async () => {
    const spy = vi.spyOn(apiClient, 'postForm').mockResolvedValue({
      id: 'f1', fileName: 'a.png', contentType: 'image/png', size: 10, width: 2, height: 2, status: 'published',
    } as never)
    const file = new File(['x'], 'a.png', { type: 'image/png' })
    const meta = await filesApi.upload(file)
    expect(meta.id).toBe('f1')
    const [path, form] = spy.mock.calls[0]
    expect(path).toBe('/files')
    expect((form as FormData).get('file')).toBe(file)
  })

  it('upload appends folderId when provided', async () => {
    const spy = vi.spyOn(apiClient, 'postForm').mockResolvedValue({
      id: 'f1', fileName: 'a.png', contentType: 'image/png', size: 10, width: 2, height: 2, status: 'published', folderId: 'fid',
    } as never)
    const file = new File(['x'], 'a.png', { type: 'image/png' })
    await filesApi.upload(file, 'fid')
    const [, form] = spy.mock.calls[0]
    expect((form as FormData).get('folderId')).toBe('fid')
  })

  it('upload omits folderId when not provided or null', async () => {
    const spy = vi.spyOn(apiClient, 'postForm').mockResolvedValue({
      id: 'f1', fileName: 'a.png', contentType: 'image/png', size: 10, width: 2, height: 2, status: 'published', folderId: null,
    } as never)
    const file = new File(['x'], 'a.png', { type: 'image/png' })
    await filesApi.upload(file)
    expect((spy.mock.calls[0][1] as FormData).get('folderId')).toBeNull()
    await filesApi.upload(file, null)
    expect((spy.mock.calls[1][1] as FormData).get('folderId')).toBeNull()
  })

  it('remove deletes by id', async () => {
    const spy = vi.spyOn(apiClient, 'delete').mockResolvedValue(undefined as never)
    await filesApi.remove('f1')
    expect(spy).toHaveBeenCalledWith('/files/f1')
  })

  it('remove({purge:true}) appends ?purge=true', async () => {
    const spy = vi.spyOn(apiClient, 'delete').mockResolvedValue(undefined as never)
    await filesApi.remove('f1', { purge: true })
    expect(spy).toHaveBeenCalledWith('/files/f1?purge=true')
  })

  it('restore() posts to the restore route', async () => {
    const spy = vi.spyOn(apiClient, 'post').mockResolvedValue(undefined as never)
    await filesApi.restore('f1')
    expect(spy).toHaveBeenCalledWith('/files/f1/restore')
  })

  it('contentUrl builds the content path', () => {
    expect(filesApi.contentUrl('f1')).toMatch(/\/files\/f1\/content$/)
    expect(filesApi.contentUrl('f1', 3)).toMatch(/\/files\/f1\/content\?v=3$/)
  })

  it('contentUrl carries version 0', () => {
    expect(filesApi.contentUrl('f1', 0)).toMatch(/\/files\/f1\/content\?v=0$/)
  })

  it('replaceContent puts the file and the version', async () => {
    const spy = vi.spyOn(apiClient, 'putForm').mockResolvedValue({ id: 'f1', version: 4 } as never)
    const file = new File(['x'], 'a.png', { type: 'image/png' })
    const res = await filesApi.replaceContent('f1', file, 3)
    expect(res.version).toBe(4)
    const [path, form] = spy.mock.calls[0]
    expect(path).toBe('/files/f1/content')
    expect((form as FormData).get('file')).toBe(file)
    expect((form as FormData).get('version')).toBe('3')
  })

  it('replaceContent sends version 0', async () => {
    const spy = vi.spyOn(apiClient, 'putForm').mockResolvedValue({ id: 'f1', version: 1 } as never)
    await filesApi.replaceContent('f1', new File(['x'], 'a.png'), 0)
    expect((spy.mock.calls[0][1] as FormData).get('version')).toBe('0')
  })

  it('replaceContent omits the version when none is given', async () => {
    const spy = vi.spyOn(apiClient, 'putForm').mockResolvedValue({ id: 'f1', version: 1 } as never)
    await filesApi.replaceContent('f1', new File(['x'], 'a.png'))
    expect((spy.mock.calls[0][1] as FormData).has('version')).toBe(false)
  })
})
