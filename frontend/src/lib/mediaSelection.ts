import type { MovePayload } from './mediaMove'

/**
 * Toggles `id` into or out of the `kind` bucket of `sel`, returning a NEW MovePayload.
 *
 * Files and folders are tracked in separate arrays, so the same id can independently be a
 * selected file AND a selected folder without either toggle affecting the other.
 *
 * Never mutates `sel` or either of its arrays -- both `files` and `folders` on the returned
 * object are fresh array references every call (not just the bucket that actually changed),
 * matching this repository's immutable-by-default rule.
 */
export function toggleSelection(sel: MovePayload, kind: 'file' | 'folder', id: string): MovePayload {
  const files = kind === 'file' ? toggled(sel.files, id) : [...sel.files]
  const folders = kind === 'folder' ? toggled(sel.folders, id) : [...sel.folders]
  return { files, folders }
}

function toggled(ids: string[], id: string): string[] {
  return ids.includes(id) ? ids.filter((x) => x !== id) : [...ids, id]
}

/**
 * Removes `id` from the `kind` bucket of `sel` if present, returning a NEW MovePayload -- a
 * no-op (still a fresh object/arrays) if `id` isn't there. Unlike `toggleSelection`, this never
 * ADDS: it is the surgical counterpart used when an item is deleted/purged/restored out from
 * under an active selection, where the correct outcome is dropping just that id, not clearing
 * the user's other, still-valid selected items.
 *
 * Never mutates `sel` or either of its arrays, for the same reason as `toggleSelection`.
 */
export function removeFromSelection(sel: MovePayload, kind: 'file' | 'folder', id: string): MovePayload {
  const files = kind === 'file' ? sel.files.filter((x) => x !== id) : [...sel.files]
  const folders = kind === 'folder' ? sel.folders.filter((x) => x !== id) : [...sel.folders]
  return { files, folders }
}

/** Total number of selected items across both buckets. */
export function selectionCount(sel: MovePayload): number {
  return sel.files.length + sel.folders.length
}

/**
 * The part of `sel` that is still listed: ids that left the page (a new search, a move, a reload)
 * are dropped so nothing out of sight stays selected. Returns `sel` itself when nothing drops out.
 */
export function retainListed(sel: MovePayload, fileIds: string[], folderIds: string[]): MovePayload {
  const files = sel.files.filter((id) => fileIds.includes(id))
  const folders = sel.folders.filter((id) => folderIds.includes(id))
  return files.length === sel.files.length && folders.length === sel.folders.length ? sel : { files, folders }
}

/** True when both hold the same, non-empty set of ids, in any order. */
export function sameSelection(a: MovePayload, b: MovePayload): boolean {
  const same = (x: string[], y: string[]): boolean => x.length === y.length && x.every((id) => y.includes(id))
  return selectionCount(a) > 0 && same(a.files, b.files) && same(a.folders, b.folders)
}
