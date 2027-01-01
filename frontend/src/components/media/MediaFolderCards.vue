<script setup lang="ts">
import { computed, ref, onMounted, onUnmounted, useId } from 'vue'
import { Folder, Pencil, Trash2 } from '@lucide/vue'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import MediaContextMenu from './MediaContextMenu.vue'
import type { FolderRow } from '../../lib/folderTree'
import { setDragPayload, isMediaDrag, readDragPayload } from '../../lib/mediaDnd'
import { selectionCount } from '../../lib/mediaSelection'
import type { MovePayload } from '../../lib/mediaMove'

const props = withDefaults(defineProps<{
  folders: FolderRow[]
  canManage: boolean
  canMove?: boolean
  // Right-click menu grants -- kept separate from `canManage` (which gates the existing
  // always-together rename+delete icon buttons) so the context menu can gate Rename and Delete
  // independently, per their own RBAC grants.
  canRename?: boolean
  canDelete?: boolean
  // Batch selection: the same MovePayload the view shares across all four media surfaces.
  selection?: MovePayload
  // Selection mode: a tap toggles the folder in the batch selection instead of opening it, and
  // the checkboxes show before anything is selected.
  selecting?: boolean
}>(), { selection: () => ({ files: [], folders: [] }), selecting: false })
const emit = defineEmits<{
  (e: 'open', id: string): void
  (e: 'rename', folder: FolderRow): void
  (e: 'remove', folder: FolderRow): void
  (e: 'dropOn', targetFolderId: string, payload: MovePayload): void
  (e: 'requestMove', payload: MovePayload): void
  (e: 'toggleSelect', kind: 'file' | 'folder', id: string): void
}>()

const droppingId = ref<string | null>(null)

// The checkbox and the label around it toggle the folder by themselves.
const isCheckboxClick = (ev: MouseEvent): boolean => ev.target instanceof Element && ev.target.closest('label, [data-slot=checkbox]') !== null

function onCardClick(ev: MouseEvent, id: string): void {
  if (isCheckboxClick(ev)) return
  // Ctrl/⌘-click and Shift-click enter/extend the batch selection instead of opening, and so does
  // any click in selection mode.
  if (props.selecting || ev.ctrlKey || ev.metaKey || ev.shiftKey) { toggleBatchSelect(id); return }
  emit('open', id)
}
// One id per list and folder, so that two lists on a page never share one.
const uid = useId()
const checkId = (id: string): string => `${uid}-check-${id}`

function isPicked(id: string): boolean {
  return props.selection.folders.includes(id)
}
const hasSelection = computed(() => selectionCount(props.selection) > 0)
const showChecks = computed(() => (props.selecting || hasSelection.value) && props.canMove === true)
// In the mode a folder the user may not move is greyed and ignores a tap.
const unavailable = computed(() => props.selecting && !props.canMove)
function pressed(id: string): 'true' | 'false' | undefined {
  return props.selecting && props.canMove ? String(isPicked(id)) as 'true' | 'false' : undefined
}
function openLabel(f: FolderRow, t: (key: string, named?: Record<string, unknown>) => string): string {
  return props.selecting ? selectLabel(f.name, t) : t('media.folderOpen', { name: f.name })
}
function selectLabel(name: string, t: (key: string) => string): string {
  return `${name}${t('fields.namePairSeparator')}${t('media.selectItem')}`
}
// The real guard -- reachable from both the checkbox and the ctrl/shift-click path above, not
// just whichever one happens to be rendered. Same reasoning as MediaGrid's own toggleBatchSelect.
function toggleBatchSelect(id: string): void {
  if (!props.canMove) return
  emit('toggleSelect', 'folder', id)
}

// The `draggable` attribute alone does not gate this: a text-selection drag started anywhere
// inside a non-draggable card can still bubble a dragstart up to this handler. Refuse here too,
// so the permission check cannot be bypassed that way.
//
// Dragging a card that is already part of the batch selection carries the WHOLE selection
// (which may include files and folders picked from the other three surfaces too, since
// `selection` is the same shared object); dragging an unselected card carries only that folder.
function onDragStart(ev: DragEvent, f: FolderRow): void {
  if (!props.canMove) return
  setDragPayload(ev, isPicked(f.id) ? props.selection : { files: [], folders: [f.id] })
}
function onDragOver(ev: DragEvent, id: string): void {
  if (!isMediaDrag(ev)) return
  droppingId.value = id
}
function onDrop(ev: DragEvent, id: string): void {
  droppingId.value = null
  const payload = readDragPayload(ev)
  if (payload) emit('dropOn', id, payload)
}
// dragleave follows the mouseout model: it fires on every boundary crossing, not only as a
// bubbled child event. A card -> own-child crossing (icon/name) targets the CARD itself with
// relatedTarget still inside it -- the highlight must survive that. A child -> outside crossing
// fires AT the child and bubbles up, with relatedTarget outside the card -- that one must clear
// it. Neither `.self` nor "did this fire on a child" can express that distinction; only checking
// whether relatedTarget is still contained in the card can.
function onDragLeave(ev: DragEvent): void {
  const next = ev.relatedTarget
  if (next instanceof Node && (ev.currentTarget as Node).contains(next)) return
  droppingId.value = null
}
// A drag can end without ever reaching a drop (Esc, or a drop somewhere that isn't a registered
// target) -- nothing else resets the highlight in that case, and it would sit stale on a card the
// pointer has long left. The drag may have started on a DIFFERENT component's element entirely
// (a MediaGrid file tile), so this listens at the document level rather than on this card's own
// elements, and clears regardless of where the drag began.
function clearDropping(): void { droppingId.value = null }
onMounted(() => document.addEventListener('dragend', clearDropping))
onUnmounted(() => document.removeEventListener('dragend', clearDropping))

defineExpose({ toggleBatchSelect })
</script>

<template>
  <div v-if="folders.length" class="folder-grid">
    <MediaContextMenu
      v-for="f in folders" :key="f.id"
      kind="folder" :can-move="canMove" :can-delete="canDelete" :can-rename="canRename"
      @open="emit('open', f.id)"
      @rename="emit('rename', f)"
      @move="emit('requestMove', { files: [], folders: [f.id] })"
      @remove="emit('remove', f)"
    >
      <div class="folder-card rounded-xl border border-border hover:border-primary"
           :class="{ 'is-unavailable': unavailable }"
           :draggable="canMove ? 'true' : undefined"
           :data-dropping="droppingId === f.id ? 'true' : undefined"
           @click="onCardClick($event, f.id)"
           @contextmenu.stop
           @pointerdown.stop
           @dragstart="onDragStart($event, f)"
           @dragover.prevent="onDragOver($event, f.id)"
           @dragleave="onDragLeave"
           @drop.prevent="onDrop($event, f.id)">
        <label v-if="showChecks" :for="checkId(f.id)" class="relative">
          <span class="sr-only">{{ selectLabel(f.name, $t) }}</span>
          <Checkbox
            :id="checkId(f.id)"
            :model-value="isPicked(f.id)"
            @update:model-value="toggleBatchSelect(f.id)"
          />
        </label>
        <!-- A small control around the icon, not the name: Firefox does not start a drag of the
             draggable card from a pointer-down on a button, so the name stays plain text. A click
             on it bubbles to the card's handler, which serves every pointer click on the card. -->
        <button type="button" data-touch-target class="folder-card__open focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-primary"
                :aria-label="openLabel(f, $t)"
                :aria-disabled="unavailable ? 'true' : undefined"
                :aria-pressed="pressed(f.id)">
          <Folder class="size-4 shrink-0 text-primary" aria-hidden="true" />
        </button>
        <span class="folder-card__name">{{ f.name }}</span>
        <span v-if="canManage" class="folder-card__actions flex">
          <Button type="button" variant="ghost" size="icon-sm" :aria-label="$t('media.folderRename')"
                  @click.stop="emit('rename', f)">
            <Pencil aria-hidden="true" />
          </Button>
          <Button type="button" variant="ghost" size="icon-sm"
                  class="text-destructive hover:text-destructive"
                  :aria-label="$t('media.folderDelete')"
                  @click.stop="emit('remove', f)">
            <Trash2 aria-hidden="true" />
          </Button>
        </span>
      </div>
    </MediaContextMenu>
  </div>
</template>

<style scoped>
.folder-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(200px, 1fr)); gap: 12px; margin-bottom: 16px; }
.folder-card {
  display: flex; align-items: center; gap: 10px; padding: 10px 12px; cursor: pointer;
  background: var(--surface);
  transition: border-color var(--speed, .15s), box-shadow var(--speed, .15s);
}
.folder-card:hover { box-shadow: var(--shadow-1); }
.folder-card.is-unavailable,
.folder-card.is-unavailable:hover {
  opacity: 0.5;
  cursor: default;
  border-color: var(--border);
  box-shadow: none;
}
.folder-card.is-unavailable .folder-card__open { cursor: default; }
.folder-card__open { display: inline-flex; padding: 2px; border: 0; background: none; cursor: pointer; }
.folder-card__name { flex: 1; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-size: .9rem; }
.folder-card[data-dropping='true'] { outline: 2px solid var(--primary); outline-offset: -2px; }
</style>
