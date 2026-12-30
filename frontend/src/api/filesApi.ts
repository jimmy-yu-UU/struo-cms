import { apiClient } from './apiClient'
import { apiPath, withQuery } from './apiPath'

export type FileMeta = {
  id: string
  fileName: string
  contentType: string
  size: number
  width: number | null
  height: number | null
  status: string
  folderId: string | null
}

// The upload's metadata plus the row version the replacement produced.
export type ReplacedFile = FileMeta & { version: number }

export const filesApi = {
  async upload(file: File, folderId?: string | null): Promise<FileMeta> {
    const form = new FormData()
    form.append('file', file)
    if (folderId) form.append('folderId', folderId)
    return apiClient.postForm<FileMeta>('/files', form)
  },
  async remove(id: string, opts?: { purge?: boolean }): Promise<void> {
    const params = new URLSearchParams()
    if (opts?.purge) params.set('purge', 'true')
    await apiClient.delete<void>(withQuery(apiPath('files', id), params))
  },
  async restore(id: string): Promise<void> {
    await apiClient.post<void>(apiPath('files', id, 'restore'))
  },
  // `version` is the row version the replacement is based on; omitted, the server skips the check.
  async replaceContent(id: string, file: File, version?: number): Promise<ReplacedFile> {
    const form = new FormData()
    form.append('file', file)
    if (version !== undefined) form.append('version', String(version))
    return apiClient.putForm<ReplacedFile>(apiPath('files', id, 'content'), form)
  },
  // With a version the URL changes when the content does, so the browser fetches a replaced image again.
  contentUrl(id: string, version?: number): string {
    const params = new URLSearchParams()
    if (version !== undefined) params.set('v', String(version))
    return apiClient.urlFor(withQuery(apiPath('files', id, 'content'), params))
  },
}
