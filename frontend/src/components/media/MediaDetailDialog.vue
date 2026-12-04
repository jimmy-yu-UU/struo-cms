<script setup lang="ts">
import { ref, computed, watch, nextTick } from 'vue'
import { useConfirm } from '@/composables/useConfirm'
import { useToast } from '@/composables/useToast'
import { useI18n } from 'vue-i18n'
import { Copy, Trash2 } from '@lucide/vue'
import { Dialog, DialogScrollContent, DialogHeader, DialogTitle, DialogDescription, DialogFooter } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Button } from '@/components/ui/button'
import { Switch } from '@/components/ui/switch'
import { ToggleGroup, ToggleGroupItem } from '@/components/ui/toggle-group'
import FileThumbnail, { type FileRow } from './FileThumbnail.vue'
import { itemsApi } from '../../api/itemsApi'
import { filesApi } from '../../api/filesApi'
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
import type { FormModel } from '../../types/itemForm'

const props = defineProps<{ file: FileRow | null; canWrite: boolean; canDelete: boolean }>()
const emit = defineEmits<{ (e: 'close'): void; (e: 'saved'): void; (e: 'deleted'): void }>()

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
// The conflict notice is an alert a save raises; it takes focus, since Save is disabled while the request runs.
const conflictNotice = ref<HTMLElement | null>(null)
const error = ref('')
const errorBlock = ref<HTMLElement | null>(null)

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
const previewSrc = computed(() => (props.file ? filesApi.contentUrl(props.file.id) : ''))
const dimensions = computed(() => {
  const w = raw.value?.width as number | undefined
  const h = raw.value?.height as number | undefined
  return w && h ? `${w}×${h}` : '—'
})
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

// "Reload latest" after a save conflict: the draft stays in the form (inputs disabled) until the
// fresh copy arrives, which then replaces the model and the baseline in one step. A failure keeps
// the draft, the conflict notice and its reload button, so the user can retry or save over it.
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
  if (saving.value || !canSave.value || !fileMeta.value || !raw.value) return
  // The id of the LOADED item, so the update can only ever target the file whose data is in the form.
  const savedId = String(raw.value.id)
  saving.value = true
  conflict.value = false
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
  if (!props.file) return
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

      <div v-if="file" class="md-grid">
        <div class="md-preview rounded-xl">
          <img v-if="isImage" :src="previewSrc" :alt="previewAlt" class="rounded-md" />
          <FileThumbnail v-else :file="file" />
        </div>
        <div class="md-fields">
          <ToggleGroup
            v-if="localeOptions.length > 1"
            type="single"
            variant="outline"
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
            <span class="flex-1">{{ $t('media.saveConflict') }}</span>
            <Button type="button" variant="outline" size="sm" :disabled="loading" @click="onReloadClick()">{{ $t('media.reloadLatest') }}</Button>
          </div>
          <div v-if="error" ref="errorBlock" tabindex="-1" class="md-error flex items-center gap-3" role="alert">
            <span class="flex-1">{{ error }}</span>
            <Button v-if="raw === null && !loading" type="button" variant="outline" size="sm" @click="load()">{{ $t('media.reloadLatest') }}</Button>
          </div>
        </div>
      </div>

      <DialogFooter class="md-foot">
        <Button
          v-if="canDelete"
          type="button" variant="ghost"
          class="mr-auto text-destructive hover:text-destructive"
          @click="onDelete"
        >
          <Trash2 aria-hidden="true" />
          {{ $t('media.delete') }}
        </Button>
        <Button v-if="canWrite" type="button" :disabled="saving || !canSave" @click="onSave">{{ saveLabel }}</Button>
      </DialogFooter>
    </DialogScrollContent>
  </Dialog>
</template>

<style scoped>
.md-grid { display: grid; grid-template-columns: 240px 1fr; gap: 20px; }
.md-preview {
  border: 1px solid var(--border);
  background: var(--surface-2); padding: 10px; display: flex; align-items: center; justify-content: center;
  min-height: 200px; overflow: hidden;
}
.md-preview img { max-width: 100%; max-height: 260px; object-fit: contain; }
.md-fields { display: grid; gap: 12px; align-content: start; }
.md-field { display: grid; gap: 4px; }
.md-field > span, .md-field > label { font-size: .8rem; font-weight: 500; }
.md-kv { display: flex; justify-content: space-between; gap: 12px; font-size: .85rem; }
.md-kv b { color: var(--fg); font-weight: 600; }
.md-url { display: flex; gap: 6px; align-items: center; }
.md-hint { display: block; margin: 0; font-size: .75rem; }
.md-unsaved { color: var(--warn); }
.md-conflict { margin: 0; font-size: .85rem; }
.md-error { margin: 0; color: var(--danger); font-size: .85rem; }
@media (max-width: 640px) { .md-grid { grid-template-columns: 1fr; } }
</style>
