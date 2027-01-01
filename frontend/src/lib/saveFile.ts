import type { DownloadedFile } from '../api/apiClient'

// Safari reads the object URL after the click, so it is released later.
const REVOKE_DELAY_MS = 60_000

// Hands a downloaded file to the browser as a file save.
export function saveFile(file: DownloadedFile, fallbackName: string): void {
  const url = URL.createObjectURL(file.blob)
  const link = document.createElement('a')
  link.href = url
  link.download = file.fileName ?? fallbackName
  link.hidden = true
  document.body.append(link)
  try {
    link.click()
  } finally {
    link.remove()
    setTimeout(() => URL.revokeObjectURL(url), REVOKE_DELAY_MS)
  }
}
