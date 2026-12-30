// Mirrors the server's SameFileKind rule so the dialog refuses a different kind of file before uploading it.
// Any one is enough: the same non-empty extension; the same content type other than
// application/octet-stream; or no extension on either side and the same content type.

const UNKNOWN = 'application/octet-stream'

// From the last dot; empty without a dot or when the dot is the last character.
function extensionOf(fileName: string): string {
  const dot = fileName.lastIndexOf('.')
  return dot < 0 || dot === fileName.length - 1 ? '' : fileName.slice(dot).toLowerCase()
}

// Lower-cased, without parameters; an empty or unreadable type is an unknown binary.
function mediaType(declared: string): string {
  const type = declared.split(';')[0].trim().toLowerCase()
  return type.includes('/') ? type : UNKNOWN
}

export function isSameFileKind(current: { fileName: string; contentType: string }, next: File): boolean {
  const currentExtension = extensionOf(current.fileName)
  const nextExtension = extensionOf(next.name)
  if (currentExtension !== '' && currentExtension === nextExtension) return true

  const currentType = mediaType(current.contentType)
  if (currentType !== mediaType(next.type)) return false
  return currentType !== UNKNOWN || (currentExtension === '' && nextExtension === '')
}
