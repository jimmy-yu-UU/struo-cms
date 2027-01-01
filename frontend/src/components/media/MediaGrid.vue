<script setup lang="ts">
import { computed, useId } from 'vue'
import FileThumbnail, { type FileRow } from './FileThumbnail.vue'
import MediaContextMenu from './MediaContextMenu.vue'
import { Checkbox } from '@/components/ui/checkbox'
import { setDragPayload } from '../../lib/mediaDnd'
import { selectionCount } from '../../lib/mediaSelection'
import type { MovePayload } from '../../lib/mediaMove'

const props = withDefaults(defineProps<{
  files: FileRow[]
  selectable?: boolean
  selectedId?: string | null
  multiple?: boolean
  selectedIds?: string[]
  canMove?: boolean
  canDelete?: boolean
  // Trash tiles already carry restore/purge as slot actions -- the right-click menu must not
  // duplicate that (or worse, offer Open, which MediaLibraryView deliberately refuses in trash
  // mode). true forwards straight to reka's own ContextMenuTrigger `disabled`, which also
  // restores the native browser menu.
  trashMode?: boolean
  // Batch selection: a single MovePayload the view shares across all four media surfaces.
  // Defaults to empty so MediaGrid's other callers (FilePicker/FilesField/RichTextInput -- all
  // selectable/multiple pickers, never the batch-move browse mode) don't have to pass one.
  selection?: MovePayload
  // Selection mode: a tap toggles the file in the batch selection instead of opening it, and the
  // checkboxes show before anything is selected. Picker modes (selectable, multiple) ignore it.
  selecting?: boolean
}>(), { selection: () => ({ files: [], folders: [] }), selecting: false })
const emit = defineEmits<{
  (e: 'select', id: string): void
  (e: 'toggle', id: string): void
  (e: 'open', id: string): void
  (e: 'requestMove', payload: MovePayload): void
  (e: 'remove', id: string): void
  (e: 'toggleSelect', kind: 'file' | 'folder', id: string): void
}>()

function onClick(ev: MouseEvent, id: string): void {
  if (props.multiple) { emit('toggle', id); return }
  if (props.selectable) { emit('select', id); return }
  if (props.selecting) { toggleBatchSelect(id); return }
  // Ctrl/⌘-click and Shift-click enter/extend the batch selection instead of opening. Only
  // reachable here (not in selectable/multiple picker mode), matching showContextMenu's own gate.
  if (ev.ctrlKey || ev.metaKey || ev.shiftKey) { toggleBatchSelect(id); return }
  emit('open', id)
}
function isSelected(id: string): boolean {
  return props.multiple
    ? !!props.selectedIds?.includes(id)
    : props.selectable === true && props.selectedId === id
}
// One id per grid and item, so that two grids on a page never share one.
const uid = useId()
const checkId = (id: string): string => `${uid}-check-${id}`

function isPicked(id: string): boolean {
  return props.selection.files.includes(id)
}
const hasSelection = computed(() => selectionCount(props.selection) > 0)
const picking = computed(() => props.selecting && !props.selectable && !props.multiple)
const showChecks = computed(() => (picking.value || hasSelection.value) && props.canMove === true)
// In the mode a file the user may not move is greyed and ignores a tap.
const unavailable = computed(() => picking.value && !props.canMove)
// The tile is a toggle while picking: a screen reader hears whether it is selected.
function pressed(id: string): 'true' | 'false' | undefined {
  return picking.value && props.canMove ? String(isPicked(id)) as 'true' | 'false' : undefined
}
// The real guard against adding a file to the batch selection without the write grant that
// already gates dragging it -- reachable from both the checkbox and the ctrl/shift-click path
// above, not just whichever one happens to be rendered. Same reasoning as MediaContextMenu's own
// onMove/onRemove re-checking their grant despite the entry already being hidden by a v-if.
function toggleBatchSelect(id: string): void {
  if (!props.canMove) return
  emit('toggleSelect', 'file', id)
}
// Tiles are drag sources only -- a file is not a drop target, so there is no dragover/drop
// handling here (unlike MediaFolderCards).
//
// The `draggable` attribute on the wrapper is NOT sufficient to gate this on its own: a child
// <img> (FileThumbnail) is draggable by default in every browser, and its native dragstart
// bubbles up to this same handler regardless of the wrapper's own attribute. Refuse here too,
// so the permission check cannot be bypassed by dragging the thumbnail image itself.
//
// Dragging a tile that is already part of the batch selection carries the WHOLE selection (which
// may include files and folders picked from the other three surfaces too, since `selection` is
// the same shared object); dragging an unselected tile carries only that one file.
function onDragStart(ev: DragEvent, f: FileRow): void {
  if (!props.canMove) return
  setDragPayload(ev, isPicked(f.id) ? props.selection : { files: [f.id], folders: [] })
}

// MediaGrid has three other callers besides MediaLibraryView -- FilePicker (selectable),
// FilesField (multiple) and RichTextInput (selectable) -- none of which listens for `open`, and
// "Open" is meaningless in picker mode anyway (a click there means select/toggle, not navigate).
// Rendering the context menu unconditionally in those dialogs would silently do nothing on
// select AND eat the native browser context menu (reka's own trigger calls
// event.preventDefault() as soon as it opens) -- so the menu only exists in plain browse mode.
const showContextMenu = computed(() => !props.selectable && !props.multiple)

defineExpose({ toggleBatchSelect })
</script>

<template>
  <div class="media-grid">
    <div v-for="f in files" :key="f.id" class="media-tile-wrap relative"
         :draggable="canMove ? 'true' : undefined"
         @dragstart="onDragStart($event, f)">
      <MediaContextMenu
        v-if="showContextMenu"
        kind="file" :can-move="canMove" :can-delete="canDelete" :disabled="trashMode"
        @open="emit('open', f.id)"
        @move="emit('requestMove', { files: [f.id], folders: [] })"
        @remove="emit('remove', f.id)"
      >
        <button
          type="button"
          class="media-tile w-full rounded-xl border border-border hover:border-primary"
          :class="{ 'is-selected outline-2 -outline-offset-1 outline-primary': isSelected(f.id), 'is-unavailable': unavailable }"
          :aria-disabled="unavailable ? 'true' : undefined"
          :aria-pressed="pressed(f.id)"
          @click="onClick($event, f.id)"
          @contextmenu.stop
          @pointerdown.stop
        >
          <FileThumbnail :file="f" />
          <span class="media-tile__name">{{ f.fileName }}</span>
        </button>
      </MediaContextMenu>
      <button
        v-else
        type="button"
        class="media-tile w-full rounded-xl border border-border hover:border-primary"
        :class="{ 'is-selected outline-2 -outline-offset-1 outline-primary': isSelected(f.id), 'is-unavailable': unavailable }"
        :aria-disabled="unavailable ? 'true' : undefined"
        :aria-pressed="pressed(f.id)"
        @click="onClick($event, f.id)"
      >
        <FileThumbnail :file="f" />
        <span class="media-tile__name">{{ f.fileName }}</span>
      </button>
      <!-- A sibling of the tile button, not a child of it, so a checkbox click never bubbles
           into the tile's own onClick and needs no .stop. The label passes a tap on the padding
           around the checkbox to the checkbox itself. -->
      <label v-if="showChecks" :for="checkId(f.id)" class="media-tile__check absolute left-1 top-1">
        <span class="sr-only">{{ f.fileName }}{{ $t('fields.namePairSeparator') }}{{ $t('media.selectItem') }}</span>
        <Checkbox
          :id="checkId(f.id)"
          :model-value="isPicked(f.id)"
          @update:model-value="toggleBatchSelect(f.id)"
        />
      </label>
      <div v-if="$slots.actions" class="media-tile__actions absolute right-1 top-1 flex gap-1">
        <slot name="actions" :file="f" />
      </div>
    </div>
  </div>
</template>

<style scoped>
.media-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(160px, 1fr));
  gap: 16px;
}
.media-tile {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 8px;
  background: var(--surface);
  cursor: pointer;
  font: inherit;
  color: inherit;
  text-align: left;
  overflow: hidden;
  transition: border-color var(--speed, .15s), box-shadow var(--speed, .15s);
}
.media-tile:hover { box-shadow: var(--shadow-1); }
.media-tile.is-unavailable,
.media-tile.is-unavailable:hover {
  opacity: 0.5;
  cursor: default;
  border-color: var(--border);
  box-shadow: none;
}
.media-tile__name {
  font-size: 13px;
  color: var(--fg);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.media-tile__check {
  display: flex;
  padding: 4px;
  border-radius: 6px;
  background: var(--surface);
  box-shadow: var(--shadow-1);
}
</style>
