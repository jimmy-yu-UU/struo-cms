import { filesApi } from '../api/filesApi'

// The server reports a managed brand logo as the relative path /api/files/{id}/content (the optional
// query is kept); any other URL, including an absolute one, is not a managed file.
const SERVED_LOGO = /^\/api\/files\/([^/?#]+)\/content(\?.*)?$/

/** The file id behind a logo URL, or null when the URL is not a managed file. */
export function brandLogoFileId(url: string | null): string | null {
  const m = url ? SERVED_LOGO.exec(url) : null
  return m ? m[1] : null
}

/** The src to load a logo from: a managed file goes through the API client's base, anything else is kept. */
export function brandLogoSrc(url: string | null): string | null {
  const m = url ? SERVED_LOGO.exec(url) : null
  return m ? `${filesApi.contentUrl(m[1])}${m[2] ?? ''}` : url
}
