import { MEDIA_FOLDER_COLLECTION } from './frameworkCollections'
import { itemsApi } from '../api/itemsApi'
import { canMoveFolder, type MovePayload } from './mediaMove'
import type { FolderRow } from './folderTree'

export type MoveResult = { moved: number; skipped: number }

/** Some writes went through and some were refused; the message is the first refusal's reason. */
export class PartialMoveError extends Error {
  readonly moved: number
  readonly failed: number
  constructor(moved: number, failed: number, reason: unknown) {
    super(reason instanceof Error ? reason.message : String(reason))
    this.name = 'PartialMoveError'
    this.moved = moved
    this.failed = failed
  }
}

/**
 * Re-parents every item in `payload` under `targetFolderId` (null = root).
 *
 * Folders that would form a cycle are skipped rather than attempted, and counted in `skipped` so the
 * caller can tell the user something was refused. Writes run concurrently and are awaited together,
 * so one failure does not leave the others unissued — the rejection surfaces only after every write
 * has settled, and the caller reloads regardless.
 */
export async function performMove(
  payload: MovePayload,
  targetFolderId: string | null,
  folders: FolderRow[],
): Promise<MoveResult> {
  const movableFolders = payload.folders.filter((id) => canMoveFolder(folders, id, targetFolderId))
  const skipped = payload.folders.length - movableFolders.length

  const writes: Promise<unknown>[] = [
    ...payload.files.map((id) => itemsApi.update('file', id, { folderId: targetFolderId })),
    ...movableFolders.map((id) => itemsApi.update(MEDIA_FOLDER_COLLECTION, id, { parentId: targetFolderId })),
  ]

  const settled = await Promise.allSettled(writes)
  const failure = settled.find((s) => s.status === 'rejected')
  if (failure?.status === 'rejected') {
    const failed = settled.filter((s) => s.status === 'rejected').length
    if (failed === writes.length) throw failure.reason
    throw new PartialMoveError(writes.length - failed, failed, failure.reason)
  }

  return { moved: writes.length, skipped }
}
