<script setup lang="ts">
import { ref, computed, watch, nextTick, onBeforeUnmount } from 'vue'
import { useConfirm } from '@/composables/useConfirm'
import { useToast } from '@/composables/useToast'
import { useI18n } from 'vue-i18n'
import { Copy, Trash2, Replace } from '@lucide/vue'
import { Dialog, DialogScrollContent, DialogHeader, DialogTitle, DialogDescription, DialogFooter } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Button } from '@/components/ui/button'
import { Switch } from '@/components/ui/switch'
import { ToggleGroup, ToggleGroupItem } from '@/components/ui/toggle-group'
import FileThumbnail, { type FileRow } from './FileThumbnail.vue'
import { itemsApi } from '../../api/itemsApi'
import { filesApi, type ReplacedFile } from '../../api/filesApi'
import { ApiError } from '../../api/apiClient'
import { useSchemaStore } from '../../stores/schemaStore'
import { useLanguageStore } from '../../stores/languageStore'
import { parseItemToForm } from '../../lib/parseItemToForm'
import { buildItemPayload } from '../../lib/buildItemPayload'
import { snapshotModel, baselineTranslations } from '../../lib/formDirty'
import { deleteConfirm } from '../../lib/deleteAction'
import { formatFileSize } from '../../lib/formatFileSize'
import { formatDateTime } from '../../lib/formatDateTime'
import { createLatestWins } from '../../lib/latestWins'
import { isSameFileKind } from '../../lib/sameFileKind'
import { toFileRow } from '../../lib/toFileRow'
import { fileTypeDisplay } from '../../lib/fileTypeDisplay'
import { uploadTooLargeMessage } from '../../lib/apiErrorMessage'
import type { FormModel } from '../../types/itemForm'

const props = defineProps<{ file: FileRow | null; canWrite: boolean; canDelete: boolean }>()
const emit = defineEmits<{ (e: 'close'): void; (e: 'saved'): void; (e: 'deleted'): void; (e: 'replaced', file: ReplacedFile): void }>()

const confirm = useConfirm()
const toast = useToast()
const { t } = useI18n()
const schema = useSchemaStore()
const langStore = useLanguageStore()

const visible = computed(() => props.file !== null)
const raw = ref<Record<string, unknown> | null>(null)
const model = ref<FormModel>({ shared: {}, translations: {}, relations: {} })
// Snapshot of the model as loaded; a non-default locale emptied since then is sent as null.
const baseline = ref(snapshotModel(model.value))
const activeLocale = ref('')
const loading = ref(false)
const saving = ref(false)
const conflict = ref(false)
// What the conflict notice says: a save raised it (`save`) or a content replacement did (`replace`).
const conflictKind = ref<'save' | 'replace'>('save')
// Ids of the files whose replacement request is running. Closing or switching the dialog does not stop a request,
// so it is tracked per file and the dialog only reads whether the file on screen is in it.
const replacingIds = ref<ReadonlySet<string>>(new Set())
const replacing = computed(() => props.file !== null && replacingIds.value.has(props.file.id))
// The conflict notice is an alert a save or a replace raises; it takes focus when the button that raised it is disabled.
const conflictNotice = ref<HTMLElement | null>(null)
const gridRoot = ref<HTMLElement | null>(null)
// A request outlives the component; once unmounted nothing on screen can show its outcome.
let unmounted = false
onBeforeUnmount(() => { unmounted = true })
const error = ref('')
const errorBlock = ref<HTMLElement | null>(null)
const fileInput = ref<HTMLInputElement | null>(null)
const replaceButton = ref<{ $el: HTMLElement } | null>(null)

const fileMeta = computed(() => schema.get('file'))
// Save is only offered for the item that is actually loaded: while a switch is loading, or when
// the loaded item is not the one the dialog now points at, the form belongs to a different file.
const canSave = computed(() => !loading.value && raw.value !== null && String(raw.value.id) === props.file?.id)
const locales = computed(() => langStore.languages)
const localeOptions = computed(() =>
  locales.value.map((l) => ({ label: l.name, value: l.code })),
)

// The preview is the only label of the file here: the alt text being edited, or the file name when it is empty.
const previewAlt = computed(() => {
  const alt = activeValues.value.alt
  return typeof alt === 'string' && alt.trim() !== '' ? alt : (props.file?.fileName ?? '')
})
const isImage = computed(() => (props.file?.contentType ?? '').startsWith('image/'))
// The loaded item's version keys the preview, so replaced content is fetched again; the row's version covers the
// moment before the item has loaded.
const previewVersion = computed(() => {
  const loaded = raw.value && String(raw.value.id) === props.file?.id ? raw.value.version : undefined
  return typeof loaded === 'number' ? loaded : props.file?.version
})
const previewSrc = computed(() => (props.file ? filesApi.contentUrl(props.file.id, previewVersion.value) : ''))
// The loaded file's extension and type, so the picker starts on files of the same kind.
const replaceAccept = computed(() => {
  const name = typeof raw.value?.fileName === 'string' ? raw.value.fileName : ''
  const dot = name.lastIndexOf('.')
  const type = typeof raw.value?.contentType === 'string' ? raw.value.contentType.trim().toLowerCase() : ''
  return [dot >= 0 && dot < name.length - 1 ? name.slice(dot).toLowerCase() : '', type === 'application/octet-stream' ? '' : type]
    .filter((v) => v !== '').join(',') || undefined
})
const dimensions = computed(() => {
  const w = raw.value?.width as number | undefined
  const h = raw.value?.height as number | undefined
  return w && h ? `${w}×${h}` : '—'
})
const typeText = computed(() =>
  typeof raw.value?.contentType === 'string' && raw.value.contentType !== '' ? raw.value.contentType : '—',
)
const sizeText = computed(() =>
  typeof raw.value?.size === 'number' ? formatFileSize(raw.value.size as number) : '—',
)
const uploadedText = computed(() =>
  typeof raw.value?.createdAt === 'string' ? formatDateTime(raw.value.createdAt as string) : '—',
)
// `published` = anyone holding the file id can read it; `draft` = file writers only. The switch
// edits the form's status and the existing Save persists it with the version guard.
const isPublished = computed(() => model.value.shared.status === 'published')
const statusUnsaved = computed(() => model.value.shared.status !== raw.value?.status)
const fileUrl = computed(() => (props.file ? filesApi.contentUrl(props.file.id) : ''))

const activeValues = computed<Record<string, unknown>>({
  get: () => model.value.translations[activeLocale.value] ?? {},
  set: (v) => { model.value = { ...model.value, translations: { ...model.value.translations, [activeLocale.value]: v } } },
})

function setField(name: 'title' | 'alt', value: string): void {
  activeValues.value = { ...activeValues.value, [name]: value }
}

function setPublished(published: boolean): void {
  model.value = { ...model.value, shared: { ...model.value.shared, status: published ? 'published' : 'draft' } }
}

function onLocaleToggle(value: unknown): void {
  // reka's single-type ToggleGroup emits undefined when the pressed item is clicked again, and a
  // locale switcher has no "no locale" state to fall into.
  if (typeof value === 'string' && value.length > 0) activeLocale.value = value
}

// ui/button has no `loading` prop, so the in-flight save state is surfaced through this label
// swap plus :disabled on the button.
const saveLabel = computed(() => (saving.value ? t('media.saving') : t('media.save')))
const replaceLabel = computed(() => (replacing.value ? t('media.replacing') : t('media.replace')))
const conflictText = computed(() => t(conflictKind.value === 'replace' ? 'media.replaceConflict' : 'media.saveConflict'))
const replaceDisabled = computed(() => !canSave.value || saving.value || replacing.value)

const loadGuard = createLatestWins()
const recoverGuard = createLatestWins()

// Parses a fetched item into the form; relations stay out of the model on purpose.
// relations: {} is deliberate, not an oversight: this dialog does not edit any relation, but
// `file`'s schema still declares the `folder` (manyToOne/treeSelect) relation, and
// parseItemToForm populates `relations` by iterating meta.relations dynamically -- it would set
// `relations.folder = null` from this non-deep response regardless (item.folder is simply
// undefined here). buildItemPayload only skips a relation's FK when its key is ABSENT from
// `model.relations` ("untouched -> partial update"); once parseItemToForm put the key there,
// buildItemPayload would emit `folderId: null` on every save and silently unfile the file.
// Forcing `relations: {}` keeps that key out entirely, so the "untouched" branch actually
// fires. Do not "simplify" this back to spreading parseItemToForm's own `relations` output.
function adoptItem(item: Record<string, unknown>): void {
  raw.value = item
  if (fileMeta.value) model.value = { ...parseItemToForm(fileMeta.value, item, locales.value), relations: {} }
  baseline.value = snapshotModel(model.value)
}

// This dialog does not edit folder assignment (that lives in the media library's
// drag-and-drop / "Move to…" context menu / batch move), so there is no need for `deep:
// ['folder']` here -- the items API only projects that relation FK under `deep` expansion, and
// nothing in this component reads item.folder or item.folderId.
async function fetchItem(fileId: string): Promise<Record<string, unknown>> {
  await Promise.all([schema.load(), langStore.load()])
  return itemsApi.get('file', fileId)
}

async function load(): Promise<void> {
  if (!props.file) return
  const token = loadGuard.next()
  // A pending conflict recovery belongs to the previous file; invalidate it.
  recoverGuard.next()
  const fileId = props.file.id
  // Drop the previous file's data first so it can never be shown or saved under the new file.
  raw.value = null
  model.value = { shared: {}, translations: {}, relations: {} }
  baseline.value = snapshotModel(model.value)
  loading.value = true
  conflict.value = false
  conflictKind.value = 'save'
  error.value = ''
  try {
    const item = await fetchItem(fileId)
    if (!loadGuard.isCurrent(token)) return
    activeLocale.value = langStore.defaultCode
    adoptItem(item)
  } catch (e) {
    if (!loadGuard.isCurrent(token)) return
    error.value = e instanceof Error ? e.message : t('media.loadFailed')
  } finally {
    if (loadGuard.isCurrent(token)) loading.value = false
  }
}

// "Reload latest" after a save or replace conflict: the draft stays in the form (inputs disabled) until the
// fresh copy arrives, which then replaces the model and the baseline in one step. A failure keeps the draft,
// the conflict notice and its reload button, so the user can retry.
async function reloadAfterConflict(): Promise<void> {
  if (!props.file) return
  const token = loadGuard.next()
  recoverGuard.next()
  const fileId = props.file.id
  loading.value = true
  error.value = ''
  try {
    const item = await fetchItem(fileId)
    if (!loadGuard.isCurrent(token)) return
    adoptItem(item)
    conflict.value = false
  } catch (e) {
    if (!loadGuard.isCurrent(token)) return
    error.value = e instanceof Error ? e.message : t('media.loadFailed')
  } finally {
    if (loadGuard.isCurrent(token)) loading.value = false
  }
}

// The Reload latest button is disabled while the fetch runs, which would drop its focus to <body>: the notice that
// holds it takes focus first, and the error block does when the fetch fails.
async function onReloadClick(): Promise<void> {
  conflictNotice.value?.focus()
  await reloadAfterConflict()
  if (!error.value) return
  await nextTick()
  errorBlock.value?.focus()
}

async function onSave(): Promise<void> {
  if (saving.value || replacing.value || !canSave.value || !fileMeta.value || !raw.value) return
  // The id of the LOADED item, so the update can only ever target the file whose data is in the form.
  const savedId = String(raw.value.id)
  saving.value = true
  conflict.value = false
  conflictKind.value = 'save'
  error.value = ''
  try {
    const payload = buildItemPayload(fileMeta.value, model.value, locales.value, 'update',
      { baselineTranslations: baselineTranslations(baseline.value) })
    await itemsApi.update('file', savedId, payload)
    baseline.value = snapshotModel(model.value)
    emit('saved')
    // Only close the dialog this save belongs to; the user may have moved on to another file.
    if (props.file?.id === savedId) emit('close')
  } catch (e) {
    if (e instanceof ApiError && e.status === 409 && e.code === 'VERSION_CONFLICT') {
      // Optimistic-lock clash: someone else changed the item since we loaded it. Recover by
      // refreshing only the concurrency token, preserving the user's in-progress edits, so the
      // next Save overwrites with the current version instead of 409-ing forever.
      if (raw.value !== null && String(raw.value.id) === savedId) {
        conflict.value = true
        await nextTick()
        conflictNotice.value?.focus()
        await recoverFromConflict(savedId)
      }
    } else {
      error.value = e instanceof Error ? e.message : t('media.saveFailed')
    }
  } finally {
    saving.value = false
  }
}

async function recoverFromConflict(fileId: string): Promise<void> {
  const token = recoverGuard.next()
  try {
    const fresh = await itemsApi.get('file', fileId)
    if (!recoverGuard.isCurrent(token)) return
    const version = typeof fresh.version === 'number' ? (fresh.version as number) : undefined
    model.value = { ...model.value, version }
  } catch (e) {
    if (!recoverGuard.isCurrent(token)) return
    // The file may have been deleted in the interim: surface via the existing error banner
    // rather than throwing uncaught. conflict stays true so the notice remains visible.
    error.value = e instanceof Error ? e.message : t('media.saveFailed')
  }
}

async function onDelete(): Promise<void> {
  if (!props.file || replacing.value) return
  const id = props.file.id
  if (!(await confirm.require(deleteConfirm(t, 'soft')))) return
  try {
    await filesApi.remove(id)
    emit('deleted')
    emit('close')
  } catch (e) {
    error.value = e instanceof Error ? e.message : t('media.deleteFailed')
  }
}

function typeLabel(contentType: string, fileName: string): string {
  return fileTypeDisplay(contentType, fileName).label
}

// Focus is left alone only on a control or field inside this dialog that the user moved on to and keeps typing in.
// Everything else counts as lost: the body, the dialog element itself, the Replace button that started the
// request, and the confirmation that is still closing and holds focus until its exit animation ends.
function focusIsKept(): boolean {
  const active = document.activeElement
  const own = gridRoot.value?.closest('[role="dialog"]') ?? gridRoot.value
  if (!(active instanceof HTMLElement) || !own?.contains(active)) return false
  return active !== own && active !== replaceButton.value?.$el
}

async function focusIfLost(target: () => HTMLElement | null | undefined): Promise<void> {
  await nextTick()
  if (!focusIsKept()) target()?.focus()
}

function setReplacing(fileId: string, on: boolean): void {
  const next = new Set(replacingIds.value)
  if (on) next.add(fileId)
  else next.delete(fileId)
  replacingIds.value = next
}

// Writes the replacement's metadata into the loaded item and its version into the form; the edits stay.
function applyReplaced(result: ReplacedFile): void {
  if (!raw.value) return
  const { fileName, contentType, size, width, height, version } = result
  raw.value = { ...raw.value, fileName, contentType, size, width, height, version }
  model.value = { ...model.value, version }
  conflict.value = false
  error.value = ''
}

function isConflict(e: unknown): boolean {
  return e instanceof ApiError && e.status === 409 && e.code === 'VERSION_CONFLICT'
}

function replaceErrorText(e: unknown): string {
  if (isConflict(e)) return t('media.replaceConflict')
  const tooLarge = uploadTooLargeMessage(e)
  if (tooLarge) return t(tooLarge.key, tooLarge.params ?? {})
  return e instanceof Error ? e.message : t('media.replaceFailed')
}

// Where an answer for `fileId` lands: nowhere (another file or none is on screen), a form still loading, or the loaded form.
function screenState(fileId: string): 'away' | 'loading' | 'loaded' {
  if (unmounted || props.file?.id !== fileId) return 'away'
  return !loading.value && raw.value !== null && String(raw.value.id) === fileId ? 'loaded' : 'loading'
}

async function onReplaceFailed(fileId: string, e: unknown): Promise<void> {
  // Only the loaded form has a block to show it in; anywhere else a toast is the one place it cannot be lost.
  if (screenState(fileId) !== 'loaded') {
    toast.add({ severity: 'error', summary: replaceErrorText(e), life: 3500 })
    return
  }
  if (isConflict(e)) {
    conflictKind.value = 'replace'
    conflict.value = true
    await focusIfLost(() => conflictNotice.value)
    return
  }
  error.value = replaceErrorText(e)
  await focusIfLost(() => errorBlock.value)
}

async function onReplaced(fileId: string, result: ReplacedFile): Promise<void> {
  const state = screenState(fileId)
  // A form still loading may have fetched the item before the replacement; it holds no edits yet, so it loads again.
  if (state === 'loading') void load()
  if (state !== 'loaded') return
  // A form loaded after the replacement already holds this version or a later one.
  const loadedVersion = raw.value?.version
  if (typeof loadedVersion === 'number' && result.version <= loadedVersion) return
  applyReplaced(result)
  await focusIfLost(() => replaceButton.value?.$el)
}

// Asks first, then sends the version of the item on screen. The form's version is not used: a save conflict
// refreshes it without refreshing what is shown, and a replace accepted on it would discard content the user
// never saw. The answer may arrive after the dialog closed or moved on.
async function sendReplacement(loadedId: string, currentName: string, next: File): Promise<void> {
  const accepted = await confirm.require({
    header: t('media.replaceConfirmHeader'),
    message: t('media.replaceConfirmMessage', { current: currentName, next: next.name }),
    severity: 'danger',
    acceptLabel: t('media.replace'),
  })
  if (!accepted || !isLoaded(loadedId)) return
  setReplacing(loadedId, true)
  conflict.value = false
  error.value = ''
  let result: ReplacedFile
  try {
    const shown = raw.value?.version
    result = await filesApi.replaceContent(loadedId, next, typeof shown === 'number' ? shown : undefined)
  } catch (e) {
    setReplacing(loadedId, false)
    await onReplaceFailed(loadedId, e)
    return
  }
  setReplacing(loadedId, false)
  toast.add({ severity: 'success', summary: t('media.replaced'), life: 2000 })
  emit('replaced', result)
  await onReplaced(loadedId, result)
}

function isLoaded(fileId: string): boolean {
  return !loading.value && raw.value !== null && String(raw.value.id) === fileId && props.file?.id === fileId
}

async function onReplacePicked(e: Event): Promise<void> {
  const input = e.target as HTMLInputElement
  const next = input.files?.[0]
  // Cleared so choosing the same file again fires another change event.
  input.value = ''
  if (!next || !props.canWrite || replaceDisabled.value || !raw.value) return
  error.value = ''
  const loadedId = String(raw.value.id)
  const current = toFileRow(raw.value)
  if (!isSameFileKind(current, next)) {
    error.value = t('media.replaceWrongType', {
      expected: typeLabel(current.contentType, current.fileName),
      actual: typeLabel(next.type, next.name),
    })
    return
  }
  await sendReplacement(loadedId, current.fileName, next)
}

async function onCopyUrl(): Promise<void> {
  try {
    await navigator.clipboard.writeText(fileUrl.value)
    toast.add({ severity: 'success', summary: t('media.urlCopied'), life: 2000 })
  } catch {
    // Clipboard unavailable (e.g. insecure context, permission denied) — surface it
    // rather than silently doing nothing, so the user knows the copy did not happen.
    toast.add({ severity: 'error', summary: t('media.copyFailed'), life: 3500 })
  }
}

watch(() => props.file?.id, (id) => { if (id) void load() }, { immediate: true })

defineExpose({ model, conflict, onSave, onDelete, onCopyUrl, activeLocale, setField, error, saveLabel, onLocaleToggle, setPublished, isPublished, statusUnsaved, canSave, loading })
</script>

<template>
  <Dialog :open="visible" @update:open="(v: boolean) => { if (!v) emit('close') }">
    <!--
      DialogScrollContent, not DialogContent: the preview image plus the field column can exceed the
      viewport, and reka's DialogRoot locks body scroll while open, leaving a fixed-position centered
      box with no scroll container at all. Its own width class is a BARE max-w-lg (DialogContent's
      is sm:max-w-lg), so this override supplies no modifier either -- tailwind-merge keys on
      (modifier set, class group), and a bare max-w-* only loses to another bare max-w-*.
      max-[960px]:max-w-[95vw] caps the dialog at 95vw below a 960px viewport.
    -->
    <DialogScrollContent class="max-w-[min(78vw,1100px)] max-[960px]:max-w-[95vw]">
      <DialogHeader>
        <DialogTitle>{{ $t('media.detailTitle') }}</DialogTitle>
        <!--
          Not decoration. reka points DialogContent's aria-describedby at a DialogDescription id
          whether or not one is rendered, and warns on mount when nothing carries that id -- so a
          dialog without one leaves assistive tech following a dangling reference.
        -->
        <DialogDescription>{{ $t('media.detailDescription') }}</DialogDescription>
      </DialogHeader>

      <div v-if="file" ref="gridRoot" class="md-grid">
        <div class="md-left">
          <div class="md-preview rounded-xl">
            <img v-if="isImage" :src="previewSrc" :alt="previewAlt" class="rounded-md" />
            <FileThumbnail v-else :file="file" />
          </div>
          <Button
            v-if="canWrite"
            ref="replaceButton" type="button" variant="outline"
            :disabled="replaceDisabled" @click="fileInput?.click()"
          >
            <Replace aria-hidden="true" />
            {{ replaceLabel }}
          </Button>
        </div>
        <div class="md-fields">
          <ToggleGroup
            v-if="localeOptions.length > 1"
            type="single"
            variant="outline"
            class="max-w-full justify-start overflow-x-auto"
            :model-value="activeLocale"
            @update:model-value="onLocaleToggle"
          >
            <ToggleGroupItem v-for="o in localeOptions" :key="o.value" :value="o.value">
              {{ o.label }}
            </ToggleGroupItem>
          </ToggleGroup>

          <label class="md-field">
            <span class="text-muted-foreground">{{ $t('media.fieldTitle') }}</span>
            <Input
              :model-value="(activeValues.title as string) ?? ''"
              :disabled="!canWrite || loading"
              @update:model-value="setField('title', String($event ?? ''))"
            />
          </label>
          <label class="md-field">
            <span class="text-muted-foreground">{{ $t('media.fieldAlt') }}</span>
            <Input
              :model-value="(activeValues.alt as string) ?? ''"
              :disabled="!canWrite || loading"
              @update:model-value="setField('alt', String($event ?? ''))"
            />
          </label>
          <div class="md-kv"><span class="text-muted-foreground">{{ $t('media.colType') }}</span><b class="md-kv-value" :title="typeText">{{ typeText }}</b></div>
          <div class="md-kv"><span class="text-muted-foreground">{{ $t('media.colDimensions') }}</span><b>{{ dimensions }}</b></div>
          <div class="md-kv"><span class="text-muted-foreground">{{ $t('media.colSize') }}</span><b>{{ sizeText }}</b></div>
          <div class="md-kv"><span class="text-muted-foreground">{{ $t('media.colUploaded') }}</span><b>{{ uploadedText }}</b></div>
          <div class="md-field">
            <div class="md-kv">
              <label for="md-published" class="text-muted-foreground">{{ $t('media.statusPublished') }}</label>
              <Switch
                id="md-published"
                :model-value="isPublished"
                :disabled="!canWrite || loading"
                @update:model-value="setPublished(Boolean($event))"
              />
            </div>
            <p class="md-hint text-muted-foreground">{{ isPublished ? $t('media.statusPublishedHint') : $t('media.statusDraftHint') }}</p>
            <output v-if="statusUnsaved" class="md-hint md-unsaved">{{ $t('media.statusUnsaved') }}</output>
          </div>

          <div class="md-field">
            <label for="md-file-url" class="text-muted-foreground">{{ $t('media.fileUrl') }}</label>
            <div class="md-url">
              <Input id="md-file-url" :model-value="fileUrl" readonly />
              <Button
                type="button" variant="ghost" size="icon"
                :aria-label="$t('media.copyUrl')" @click="onCopyUrl"
              >
                <Copy aria-hidden="true" />
              </Button>
            </div>
          </div>

          <div
            v-if="conflict"
            ref="conflictNotice"
            tabindex="-1"
            class="md-conflict flex items-center gap-3 rounded-md border border-warning bg-warning/10 px-3 py-2 text-foreground"
            role="alert"
          >
            <span class="flex-1">{{ conflictText }}</span>
            <Button type="button" variant="outline" size="sm" :disabled="loading" @click="onReloadClick()">{{ $t('media.reloadLatest') }}</Button>
          </div>
          <div v-if="error" ref="errorBlock" tabindex="-1" class="md-error flex items-center gap-3" role="alert">
            <span class="flex-1">{{ error }}</span>
            <Button v-if="raw === null && !loading" type="button" variant="outline" size="sm" @click="load()">{{ $t('media.reloadLatest') }}</Button>
          </div>
        </div>
      </div>

      <!-- display:none keeps this input out of the tab order and assistive technology; the replace button opens it. -->
      <input
        v-if="file && canWrite"
        ref="fileInput" type="file" class="hidden" :aria-label="$t('media.replace')"
        :accept="replaceAccept" @change="onReplacePicked"
      />

      <DialogFooter class="md-foot">
        <Button
          v-if="canDelete"
          type="button" variant="ghost" :disabled="replacing"
          class="mr-auto text-destructive hover:text-destructive"
          @click="onDelete"
        >
          <Trash2 aria-hidden="true" />
          {{ $t('media.delete') }}
        </Button>
        <Button v-if="canWrite" type="button" :disabled="saving || replacing || !canSave" @click="onSave">{{ saveLabel }}</Button>
      </DialogFooter>
    </DialogScrollContent>
  </Dialog>
</template>

<style scoped>
.md-grid { display: grid; grid-template-columns: 240px minmax(0, 1fr); gap: 20px; }
.md-left { display: grid; grid-template-columns: minmax(0, 1fr); gap: 10px; align-content: start; }
.md-preview {
  border: 1px solid var(--border);
  background: var(--surface-2); padding: 10px; display: flex; align-items: center; justify-content: center;
  min-height: 200px; overflow: hidden;
}
.md-preview img { max-width: 100%; max-height: 260px; object-fit: contain; }
.md-fields { display: grid; grid-template-columns: minmax(0, 1fr); gap: 12px; align-content: start; }
.md-field { display: grid; grid-template-columns: minmax(0, 1fr); gap: 4px; }
.md-field > span, .md-field > label { font-size: .8rem; font-weight: 500; }
.md-kv { display: flex; justify-content: space-between; gap: 12px; font-size: .85rem; }
.md-kv b { color: var(--fg); font-weight: 600; }
.md-kv > span { flex-shrink: 0; }
.md-kv-value { min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.md-url { display: flex; gap: 6px; align-items: center; }
.md-hint { display: block; margin: 0; font-size: .75rem; }
.md-unsaved { color: var(--warn); }
.md-conflict { margin: 0; font-size: .85rem; }
.md-error { margin: 0; color: var(--danger); font-size: .85rem; }
@media (max-width: 640px) { .md-grid { grid-template-columns: minmax(0, 1fr); } }
</style>
