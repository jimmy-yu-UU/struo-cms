<script setup lang="ts">
import { reactive, ref, computed, onMounted, onBeforeUnmount, nextTick, watch } from 'vue'
import { useRoute, useRouter, onBeforeRouteLeave, onBeforeRouteUpdate, type RouteLocationRaw } from 'vue-router'
import { useConfirm } from '@/composables/useConfirm'
import { useToast } from '@/composables/useToast'
import { useExtensionActions } from '@/composables/useExtensionActions'
import { useFocusClearOfBar } from '@/composables/useFocusClearOfBar'
import { useI18n } from 'vue-i18n'
import { ChevronLeft, History } from '@lucide/vue'
import { Button } from '@/components/ui/button'
import ItemForm from '../components/ItemForm.vue'
import PageHeader from '../components/common/PageHeader.vue'
import ExtensionActionButton from '../components/common/ExtensionActionButton.vue'
import ExtensionDialogHost from '../components/common/ExtensionDialogHost.vue'
import RevisionHistoryDrawer from '../components/revisions/RevisionHistoryDrawer.vue'
import PermissionMatrix from '../components/rbac/PermissionMatrix.vue'
import EffectivePermissionsPanel from '../components/rbac/EffectivePermissionsPanel.vue'
import ChangePasswordDialog from '@/components/account/ChangePasswordDialog.vue'
import AccessTokenPanel from '@/components/account/AccessTokenPanel.vue'
import PasswordPanel from '@/components/account/PasswordPanel.vue'
import { useAuthStore } from '../stores/authStore'
import { useSchemaStore } from '../stores/schemaStore'
import { useLanguageStore } from '../stores/languageStore'
import extensions from '@/extensions'
import { actionsFor, type FormAction, type FormActionContext } from '@/lib/extensions'
import { itemsApi } from '../api/itemsApi'
import { rbacApi } from '../api/rbacApi'
import { ApiError, type ValidationDetail } from '../api/apiClient'
import { isEditableField } from '../lib/fieldTypes/registry'
import { isEmpty } from '../lib/fieldTypes/types'
import { writeFailureMessage } from '@/lib/apiErrorMessage'
import { blankItemForm, parseItemToForm } from '../lib/parseItemToForm'
import { primitiveText } from '../lib/primitiveText'
import { navigationCompleted } from '../lib/navigation'
import { createLatestWins } from '../lib/latestWins'
import { buildItemPayload } from '../lib/buildItemPayload'
import { nullsAfterSave } from '../lib/loadedNulls'
import { validateItem } from '../lib/validateItem'
import { splitServerErrors } from '../lib/applyServerErrors'
import { relationInputKind } from '../lib/relationInputKind'
import { deleteKindFor, deleteConfirm } from '../lib/deleteAction'
import { snapshotModel, baselineTranslations, isDirty, unsavedConfirm } from '../lib/formDirty'
import { hasDrafts, relationOfDraftKey, withDraft, type FieldDraft, type FieldDrafts } from '../lib/fieldDrafts'
import { canWriteJunction, junctionAccessFrom } from '../lib/junctionLinks'
import { fieldsLeftByRevert } from '../lib/unreadableTargets'
import { LANGUAGE_COLLECTION, PUBLIC_ROLE_NAME, ROLE_COLLECTION, USER_COLLECTION } from '../lib/frameworkCollections'
import type { FormModel } from '../types/itemForm'
import type { CollectionMeta, FieldMeta, RelationMeta } from '../types/schema'

const route = useRoute()
const router = useRouter()
const auth = useAuthStore()
const schema = useSchemaStore()
const langStore = useLanguageStore()
const confirm = useConfirm()
const toast = useToast()
const { t } = useI18n()
const { anyBusy, trigger, openDialog, closeDialog } = useExtensionActions()

const name = computed(() => route.params.name as string)
const id = computed(() => (route.params.id as string | undefined) ?? undefined)
const idStr = computed(() => id.value ?? '')
const isCreate = computed(() => id.value === undefined)
const meta = computed(() => schema.get(name.value))
const editableRelations = computed(() =>
  (meta.value?.relations ?? [])
    .filter((r) => ['dropdown', 'tagSelect', 'treeSelect'].includes(relationInputKind(r.interface)))
    .map((r) => r.name),
)
const canWrite = computed(() => auth.canWrite(name.value))
const canDelete = computed(() => auth.canDelete(name.value))

// Junction payload grants for the links editor (spec U2b §3.3): passed as plain functions so
// parse/build/validate stay store-free.
const resolveCollection = (n: string) => schema.get(n)
// A relation or file field whose target the caller cannot read is neither sent nor editable: the server
// refuses a write that names it. Plain functions keep parse/build/validate store-free.
const canReadCollection = (n: string): boolean => auth.canRead(n)
const revertKeptFields = computed(() => (meta.value ? fieldsLeftByRevert(meta.value, canReadCollection) : []))
const collectionLabel = (n: string): string | undefined => schema.get(n)?.label
const junctionAccess = computed(() => junctionAccessFrom(auth))
function canWriteJunctionFor(rel: RelationMeta): boolean {
  return canWriteJunction(rel, resolveCollection, junctionAccess.value)
}

// RBAC editors on the generic form. They follow the caller's grants: read on the collection shows
// them, write on it lets them change. A super-admin account or role, and the `public` role, are a
// super-admin's to change, so for any other caller their form, actions and role choices are disabled
// with the reason on hover.
const callerIsSuperAdmin = computed(() => auth.user?.isSuperAdmin === true)
const savedRoleIsSuperAdmin = ref(false)
const savedRoleName = ref('')
const savedRoleIsPublic = computed(() => savedRoleName.value === PUBLIC_ROLE_NAME)
function captureSavedRole(): void {
  savedRoleIsSuperAdmin.value = model.shared.isSuperAdmin === true
  savedRoleName.value = primitiveText(model.shared.name)
}
// Whether the user being edited belongs to a super-admin role, read from its saved roles.
const savedUserIsSuperAdmin = ref(false)
// `keepCurrent` leaves the flag as it is until the response arrives (a re-read of an item that was loaded).
async function captureSavedUser(userId: string, keepCurrent = false): Promise<void> {
  if (!keepCurrent) savedUserIsSuperAdmin.value = false
  if (callerIsSuperAdmin.value) return
  try {
    const eff = await rbacApi.getEffectivePermissions(userId)
    if (id.value === userId) savedUserIsSuperAdmin.value = eff.isSuperAdmin
  } catch {
    // The preview panel reports its own load failure; the API still refuses the write.
  }
}
// The view owns the ONE leave guard for both the generic form and the matrix — see
// guardLeave() below, which folds in matrix.value?.dirty alongside the form's own dirty check.
const matrix = ref<InstanceType<typeof PermissionMatrix> | null>(null)
// Also shown in create mode, buffered locally by the matrix (no role id to GET/PUT
// against yet) — onSubmit's create path flushes the buffer once the role exists.
const showMatrix = computed(() => name.value === ROLE_COLLECTION && auth.canRead(ROLE_COLLECTION))
function rolePanelsDirty(): boolean {
  return !deleted.value && (matrix.value?.dirty ?? false)
}
const isExistingUser = computed(() => !isCreate.value && name.value === USER_COLLECTION)
// The saved account or role is a super-admin one, or the public role, and the caller is not a super-admin.
const isSavedRole = computed(() => !isCreate.value && name.value === ROLE_COLLECTION)
const lockedBySuperAdmin = computed(() => !callerIsSuperAdmin.value && (
  (isExistingUser.value && savedUserIsSuperAdmin.value)
  || (isSavedRole.value && (savedRoleIsSuperAdmin.value || savedRoleIsPublic.value))))
const lockedHint = computed(() => {
  if (!lockedBySuperAdmin.value) return undefined
  if (name.value !== ROLE_COLLECTION) return t('superAdmin.accountHint')
  return t(savedRoleIsPublic.value ? 'superAdmin.publicRoleHint' : 'superAdmin.roleHint')
})
// A super-admin role and the public role cannot be deleted by anyone.
const deleteBlockedHint = computed(() => {
  if (isSavedRole.value && savedRoleIsSuperAdmin.value) return t('superAdmin.roleUndeletable')
  if (isSavedRole.value && savedRoleIsPublic.value) return t('superAdmin.publicRoleUndeletable')
  return lockedHint.value
})
// The delete reason gets its own note only when it says something the lock note does not.
const LOCKED_NOTE_ID = 'item-locked-note'
const DELETE_NOTE_ID = 'item-delete-note'
const showDeleteNote = computed(() => deleteBlockedHint.value !== undefined && deleteBlockedHint.value !== lockedHint.value)
const deleteDescribedBy = computed(() => {
  if (deleteBlockedHint.value === undefined) return undefined
  return showDeleteNote.value ? DELETE_NOTE_ID : LOCKED_NOTE_ID
})
// The Roles field offers a super-admin role only to a super-admin.
function relationOptionHint(relation: string, raw: Record<string, unknown>): string | null {
  const isRolesOfUser = name.value === USER_COLLECTION && relation === 'roles'
  return isRolesOfUser && raw.isSuperAdmin === true && !callerIsSuperAdmin.value
    ? t('superAdmin.roleOptionHint')
    : null
}
// The effective-permissions preview follows the CURRENT (possibly unsaved) Roles
// TagSelect selection live, via the panel's own debounced watcher — not a post-save reload.
const showEffective = computed(() => isExistingUser.value)
// The server leaves a relation the caller cannot read out of the item, so without read on the role
// collection the Roles selection is unknown rather than empty: no preview selection is passed and
// the panel shows the user's saved roles. The same holds without write on the user collection: the
// server answers a `?roles=` preview only to a caller who can write users, and that caller alone can
// change the selection.
const selectedRoleIds = computed(() => (auth.canRead(ROLE_COLLECTION) && canWrite.value
  ? ((model.relations.roles as string[] | undefined) ?? [])
  : undefined))

// The password reset and access-token actions change a credential, so they need write on the user
// collection (and, for a super-admin account, a super-admin caller); the token's state needs read.
const canManageCredentials = computed(() => canWrite.value && !lockedBySuperAdmin.value)
const showResetPassword = computed(() => isExistingUser.value && canWrite.value)
const resetPasswordOpen = ref(false)
const showAccessToken = computed(() => isExistingUser.value)
// The sections under the form share one wrapper, so they get the same rhythm and a rule above them.
const hasPanels = computed(
  () => showMatrix.value || showEffective.value || showAccessToken.value || showResetPassword.value)
// A password change revokes the token server-side; the panel re-reads its state through its exposed
// `reload` rather than being re-keyed, which would also discard an open issued-token dialog.
const tokenPanel = ref<InstanceType<typeof AccessTokenPanel> | null>(null)

const model = reactive<FormModel>({ shared: {}, translations: {}, relations: {} })
const errors = ref<Record<string, string>>({})
// Text that a field parsing its own input (JSON) could not parse; the model still holds the last
// parsable value, so a save is refused and leaving counts as discarding edits while any exists.
const drafts = ref<FieldDrafts>({})
function onDraft(key: string, draft: FieldDraft | null): void {
  drafts.value = withDraft(drafts.value, key, draft)
  // An error on the field describes the text it was reported for, not the text in the box.
  const errorKey = relationOfDraftKey(key) ?? key
  if (Object.hasOwn(errors.value, errorKey)) {
    const rest = { ...errors.value }
    delete rest[errorKey]
    errors.value = rest
  }
}
// The item was deleted on the server: no unsaved edit of it is left to lose.
const deleted = ref(false)
function hasUnsavedEdits(): boolean {
  return !deleted.value && (isDirty(baseline.value, model) || hasDrafts(drafts.value))
}
const serverError = ref('')
const itemForm = ref<InstanceType<typeof ItemForm> | null>(null)
// A save that failed with a server error and no field error has no control to focus, so the banner takes focus.
async function focusSaveBanner(): Promise<void> {
  await nextTick()
  await itemForm.value?.focusBanner()
}
// The conflict banners are alerts a save can raise; focus moves to the one that appears, since the Save
// button that held it is disabled while the request runs.
const conflictBanner = ref<HTMLElement | null>(null)
const matrixConflictBanner = ref<HTMLElement | null>(null)
const revertConflictBanner = ref<HTMLElement | null>(null)
const pageHeader = ref<InstanceType<typeof PageHeader> | null>(null)
async function focusBannerEl(banner: { value: HTMLElement | null }): Promise<void> {
  await nextTick()
  banner.value?.focus()
}
const loading = ref(true)
const submitting = ref(false)
// The item was saved but no page could be opened: the form stays closed, so it cannot be sent again.
const saveClosed = ref(false)
// Extension work in progress: an action is running, or a refresh it started is still reading.
const refreshing = ref(0)
const extensionBusy = computed(() => anyBusy.value || refreshing.value > 0)
// Extension work locks the form, so Save, Enter and the matrix wait for it.
const formBusy = computed(() => submitting.value || saveClosed.value || extensionBusy.value)
// The matrix's own save is running: the form's Save waits, since both would carry the same role version.
const matrixSaving = computed(() => matrix.value?.saving ?? false)
const deleting = ref(false)
// ui/button has no `loading` prop, so the in-flight save state is surfaced through this label
// swap plus :disabled="submitting" on the button below.
const saveLabel = computed(() => (submitting.value ? t('itemForm.saving') : t('itemForm.save')))
const notFound = ref(false)
// The item GET answered 400 (an id the collection cannot hold, or a request the server rejects): the server's own
// sentence, shown folded under the page's own sentence so a real defect stays diagnosable. Null when the load was
// not rejected.
const loadRejected = ref<string | null>(null)
// The item GET failed for a reason other than NOT_FOUND or a 400 (server error, network): the sentence to
// show. Null when the load did not fail that way. The form stays closed, so the blank starting model is
// never offered for saving over the real item.
const itemLoadError = ref<string | null>(null)
// True once an existing item's model was set from the server.
const itemLoaded = ref(false)
const conflict = ref(false)
// The permission matrix's save met a role that has moved on while the form held no unsaved edits: the form
// already shows the latest fields, and the banner offers to reload the grants.
const matrixConflict = ref(false)
// A revert hit 409: the form and model.version stay as loaded; the only offered action is a reload.
const revertConflict = ref(false)
const showHistory = ref(false)
// Holds the server copy fetched during 409 recovery so "Reload latest" can apply it verbatim.
let latestFromServer: FormModel | null = null
let alive = true
onBeforeUnmount(() => { alive = false })
// One token for every conflict recovery fetch and every write of a committed state (load, save, reload,
// revert): a recovery result that arrives after one of those is dropped.
const recoveryGuard = createLatestWins()
// Last committed snapshot of the user-editable model; the leave/unload guards compare against it.
// Seeded with the empty model so navigating away before load never falsely prompts.
const baseline = ref(snapshotModel(model))

function captureBaseline(): void {
  baseline.value = snapshotModel(model)
}

function setModel(next: FormModel): void {
  drafts.value = {}
  model.shared = next.shared
  model.translations = next.translations
  model.relations = next.relations
  model.loadedNulls = next.loadedNulls
  // Carry the optimistic-concurrency token so update payloads echo it. Without this
  // the version chain breaks at the view layer and the optimistic lock silently degrades to
  // last-write-wins. On create, next.version is undefined and stays undefined.
  model.version = next.version
  // The model is a fresh committed state, so it is re-baselined and not considered dirty. Keeping the
  // user's edits instead means refreshing only the version, never calling setModel.
  captureBaseline()
}

// Set when init bailed because the schema failed to load: a later successful schema load, made
// anywhere (the sidebar's Retry), runs init again.
let awaitingSchema = false
watch(() => schema.loaded, (loaded) => {
  if (loaded && awaitingSchema) void init()
})

async function init(): Promise<void> {
  awaitingSchema = false
  recoveryGuard.next()
  loading.value = true
  deleted.value = false
  serverError.value = ''
  notFound.value = false
  loadRejected.value = null
  itemLoadError.value = null
  itemLoaded.value = false
  errors.value = {}
  // A re-run init starts from no 409-recovery state: no cached server copy and no conflict banner.
  conflict.value = false
  matrixConflict.value = false
  revertConflict.value = false
  latestFromServer = null
  await Promise.all([schema.load(), langStore.load()])
  const itemId = id.value
  if (!meta.value) { awaitingSchema = !schema.loaded; loading.value = false; return }
  if (itemId === undefined) setModel(blankItemForm(meta.value, langStore.languages, resolveCollection))
  else await loadItem(meta.value, itemId)
  loading.value = false
}

async function loadItem(m: CollectionMeta, itemId: string): Promise<void> {
  try {
    const item = await itemsApi.get(name.value, itemId, { deep: editableRelations.value })
    setModel(parseItemToForm(m, item, langStore.languages, resolveCollection))
    itemLoaded.value = true
    // The matrix's super-admin notice reflects the last-SAVED state, not the unsaved checkbox.
    if (name.value === ROLE_COLLECTION) captureSavedRole()
    if (name.value === USER_COLLECTION) void captureSavedUser(itemId)
  } catch (e) {
    onItemLoadFailed(e)
  }
}

// NOT_FOUND is an item that does not exist. A 400 is a request the server rejected: an id the collection cannot
// hold, but also a malformed query, so its sentence is shown. Anything else is a load error with a retry.
function onItemLoadFailed(e: unknown): void {
  if (e instanceof ApiError && e.code === 'NOT_FOUND') notFound.value = true
  else if (e instanceof ApiError && e.status === 400) loadRejected.value = e.message
  else itemLoadError.value = e instanceof Error ? e.message : t('common.loadFailed')
}

// Opens `target` after a successful save. A navigation that does not complete is not a failed save: an
// update stays on the saved form, and a create opens the created item's edit page, so the create form is
// never offered again. When that page cannot be opened either, the form says so and stays closed.
async function openAfterSave(target: RouteLocationRaw, created: Record<string, unknown> | undefined): Promise<void> {
  if (await navigationCompleted(() => router.push(target))) return
  if (!created) return
  const edit = { name: 'collection-item', params: { name: name.value, id: String(created.id) } }
  if (await navigationCompleted(() => router.replace(edit))) return
  saveClosed.value = true
  serverError.value = t('itemForm.savedNotOpened')
}

// A caller who may create here but not read the collection has no list to be sent to: the created item would not
// be shown there, and its edit page is closed to them too. The form stays, emptied, with a status; a new key
// gives the fields fresh state, so nothing typed before is kept or sent again.
const formKey = ref(0)
async function stayOnBlankForm(): Promise<void> {
  if (!meta.value) return
  setModel(blankItemForm(meta.value, langStore.languages, resolveCollection))
  errors.value = {}
  serverError.value = ''
  formKey.value += 1
  toast.add({ severity: 'success', summary: t('itemForm.createdBlank'), life: 4000 })
  await nextTick()
  pageHeader.value?.focusTitle()
}

async function finishAfterSave(created: Record<string, unknown> | undefined): Promise<void> {
  if (isCreate.value && !auth.canRead(name.value)) return stayOnBlankForm()
  await openAfterSave({ name: 'collection-list', params: { name: name.value } }, created)
}

// A detail naming a field that has an input becomes a field error; one naming a field without an input goes to
// the banner. A required field submitted blank gets the admin's own message in place of the server's text.
function splitServerDetails(details: ValidationDetail[]) {
  const fields = meta.value?.fields ?? []
  const withInput = (f: FieldMeta) => !f.isSystem && isEditableField(f)
  const blankMessage = (field: string, locale: string | undefined): string | undefined => {
    const f = fields.find((x) => x.name === field)
    if (!f?.required) return undefined
    const code = locale ?? langStore.defaultCode
    const value = f.translatable ? model.translations[code]?.[field] : model.shared[field]
    return isEmpty(value, f) ? t('validation.required', { label: f.label || f.name }) : undefined
  }
  const relations = meta.value?.relations ?? []
  const blankRelationMessage = (relation: string): string | undefined => {
    const rel = relations.find((r) => r.name === relation)
    const fk = fields.find((f) => f.name.toLowerCase() === rel?.foreignKey?.toLowerCase())
    const value = model.relations[relation]
    return rel && fk?.required && (value === undefined || value === null || value === '')
      ? t('validation.required', { label: rel.label }) : undefined
  }
  // Every relation renders an input (a disabled one with a note when its target is unreadable), keyed by its name.
  const relationKeys = new Map(relations.filter((r) => r.foreignKey).map((r) => [r.foreignKey!.toLowerCase(), r.name]))
  return splitServerErrors(details, new Set(fields.filter(withInput).map((f) => f.name)), {
    defaultLocale: langStore.defaultCode,
    locales: new Set(langStore.languages.map((l) => l.code)),
  }, {
    relationNames: relations.map((r) => r.name),
    withoutInput: new Map(fields.filter((f) => !withInput(f)).map((f) => [f.name.toLowerCase(), f.label || f.name])),
    blankMessage,
    relationKeys,
    blankRelationMessage,
  })
}

async function onSubmit(): Promise<void> {
  // A second trigger (Enter in a lone input, a double click) must not send a second request.
  if (formBusy.value || !meta.value) return
  // An existing item that was never loaded has only the blank starting model: saving would overwrite it.
  if (!isCreate.value && !itemLoaded.value) return
  serverError.value = ''
  errors.value = validateItem(meta.value, model, langStore.defaultCode, resolveCollection, canWriteJunctionFor, t,
    { canReadCollection, mode: isCreate.value ? 'create' : 'update' })
  if (Object.keys(errors.value).length > 0 || hasDrafts(drafts.value)) {
    // The form shows each draft's own error, which follows the text; this brings the field into view.
    void itemForm.value?.revealErrors()
    return
  }
  submitting.value = true
  try {
    // A matrix save already running moves the role's version on; wait for it and send the version it hands back.
    // When it failed, its own notice (or the conflict banner) is showing and nothing is sent.
    if (!isCreate.value && name.value === ROLE_COLLECTION && matrix.value && !(await matrix.value.whenSaved())) return
    const payload = buildItemPayload(meta.value, model, langStore.languages, isCreate.value ? 'create' : 'update',
      { resolveCollection, canWriteJunction: canWriteJunctionFor, canReadCollection,
        baselineTranslations: baselineTranslations(baseline.value) })
    // Capture the created item so a role-create can PUT its buffered grants against the
    // freshly-minted id (created.id) below.
    const created = isCreate.value ? await itemsApi.create(name.value, payload) : undefined
    const updated = !isCreate.value ? await itemsApi.update(name.value, id.value!, payload) : undefined
    recoveryGuard.next()
    conflict.value = false
    matrixConflict.value = false
    latestFromServer = null
    // The update DID succeed even if the matrix flush below fails — refresh the
    // concurrency token from the response and re-baseline the FORM now, before the matrix flush.
    // Returning early (matrix failure) must never discard a successful update: doing so left the
    // saved edits reading dirty (bogus unsaved-changes prompt on leave) and a retry echoing the
    // stale version (bogus 409 VERSION_CONFLICT against the user's own prior save).
    if (updated && typeof (updated as Record<string, unknown>).version === 'number') {
      model.version = (updated as Record<string, unknown>).version as number
    }
    // Editing the Language collection changes which locale tabs every other form shows.
    if (name.value === LANGUAGE_COLLECTION) await langStore.reload()
    if (name.value === ROLE_COLLECTION) captureSavedRole()
    model.loadedNulls = nullsAfterSave(meta.value, model.loadedNulls, payload, langStore.languages)
    captureBaseline() // form saved successfully: clear its own dirty flag before the matrix flush
    // One form Save also flushes a dirty permission matrix, so the user only has to click
    // Save once. The matrix flush runs AFTER the form is already baselined above: if the matrix's
    // own PUT fails, its own error toast already fired, and we keep the user on the page (matrix
    // stays dirty, form does not) instead of navigating away and losing the unsaved grants.
    if (!isCreate.value && name.value === ROLE_COLLECTION && matrix.value?.dirty) {
      // The role's version is the form's: the matrix sends it and hands the new one back (onMatrixSaved).
      const ok = await matrix.value.save(model.version)
      if (!ok) return
    }
    // Role create — the matrix has no role id to PUT against until now, so it only buffers
    // toggles locally. Flush that buffer against the id the create just returned. On failure, the
    // role itself DID get created: warn and route to its edit page (where the matrix can retry)
    // instead of the normal list navigation, which would otherwise hide the lost grants.
    if (isCreate.value && name.value === ROLE_COLLECTION && created) {
      const entries = matrix.value?.currentEntries() ?? []
      if (entries.length > 0) {
        try {
          const createdVersion = typeof created.version === 'number' ? created.version : undefined
          await rbacApi.putRolePermissions(String(created.id), entries, createdVersion)
        } catch {
          toast.add({ severity: 'warn', summary: t('rbac.grantsSaveFailedAfterCreate'), life: 6000 })
          // The role WAS created, only the grants PUT failed. Re-baseline the matrix
          // before navigating to its edit page (the form itself was already re-baselined above) —
          // the create-mode buffer is discarded on this remount anyway (the edit-mode matrix
          // instance re-GETs grants from the server), so nothing is lost, and leaving the matrix
          // baseline stale would make the unified leave guard block the very navigation this
          // failure path performs.
          matrix.value?.markFlushed()
          await openAfterSave({ name: 'collection-item', params: { name: name.value, id: String(created.id) } }, created)
          return
        }
      }
      // Grants are now flushed (PUT succeeded above) or there was nothing to flush
      // (buffer held only all-false rows, e.g. toggled back off) — either way re-baseline the
      // matrix so `dirty` clears. Without this, create mode's baseline never leaves '{}' and the
      // unified leave guard fires an "Unsaved changes" prompt on the successful navigation below;
      // picking "stay" there would leave the user on the create form, risking a duplicate role on
      // a second Save.
      matrix.value?.markFlushed()
    }
    // Note: the form itself was already re-baselined above (right after the create/update calls),
    // before either matrix flush — no second captureBaseline() needed here.
    // `submitting` stays set until the (lazily loaded) target has settled, so a second trigger cannot
    // send the save again.
    await finishAfterSave(created)
  } catch (e) {
    if (e instanceof ApiError && e.status === 409 && e.code === 'VERSION_CONFLICT') {
      // Optimistic-lock clash: only this specific code means "someone else changed the
      // item since we loaded it". Recover by refreshing the concurrency token WITHOUT touching the
      // user's in-progress edits, then let them either save again (overwrite) or reload the server
      // copy. Other 409s (delete-restrict, duplicate email) keep the generic CONFLICT code and must
      // NOT arm this recovery banner — they fall through to the serverError banner below. No
      // fallback to 'CONFLICT' here is deliberate. VERSION_CONFLICT carries no details, so it never
      // overlaps the details-mapping branch below.
      await recoverFromConflict()
    } else if (e instanceof ApiError && e.details?.length) {
      // Server-side (ASP.NET model-binding) validation: map details back to
      // per-field errors; a detail naming a field without an input is worded by the form, one without a field
      // goes to the banner as the server wrote it.
      const { fieldErrors, leftover, withoutInput } = splitServerDetails(e.details)
      errors.value = { ...fieldErrors }
      const banner = [...leftover, ...withoutInput.map((field) => t('itemForm.fieldWithoutInput', { field }))].join('; ')
      serverError.value = banner || (Object.keys(fieldErrors).length === 0 ? e.message : '')
      if (Object.keys(fieldErrors).length === 0) void focusSaveBanner()
      else void itemForm.value?.revealErrors()
    } else {
      serverError.value = writeFailureMessage(e, t, 'common.saveFailed')
      void focusSaveBanner()
    }
  } finally {
    submitting.value = false
  }
}

async function fetchLatestForm(m: CollectionMeta, itemId: string): Promise<FormModel> {
  const latest = await itemsApi.get(name.value, itemId, { deep: editableRelations.value })
  return parseItemToForm(m, latest, langStore.languages, resolveCollection)
}

// Keeps the user's edits and refreshes only the token, so a re-save overwrites the server copy; the item
// banner offers the server copy instead. `focus` is false when the user is typing in a field: the banner is
// announced as an alert and the field keeps focus.
function keepEditsWithLatest(latest: FormModel, focus = true): void {
  latestFromServer = latest
  model.version = latest.version
  conflict.value = true
  matrixConflict.value = false
  revertConflict.value = false // the save-conflict banner covers this state
  if (focus) void focusBannerEl(conflictBanner)
}

async function recoverFromConflict(): Promise<void> {
  const forId = id.value
  const m = meta.value
  if (!m || forId === undefined) return
  const token = recoveryGuard.next()
  try {
    const latest = await fetchLatestForm(m, forId)
    if (recoveryGuard.isCurrent(token)) keepEditsWithLatest(latest)
  } catch (e) {
    if (recoveryGuard.isCurrent(token)) onLatestFetchFailed(e)
  }
}

// The item may have been deleted in the interim: fall back to the existing NOT_FOUND / error UI.
function onLatestFetchFailed(e: unknown): void {
  conflict.value = false
  if (e instanceof ApiError && e.code === 'NOT_FOUND') notFound.value = true
  else {
    serverError.value = e instanceof Error ? e.message : t('common.reloadFailed')
    void focusSaveBanner()
  }
}

// The matrix saved the role's grants: that moved the role's version on, and the form carries it from here.
// The version is not part of the form's dirty state, so nothing becomes unsaved.
function onMatrixSaved(version: number): void {
  model.version = version
  matrixConflict.value = false
  // A grants save changes no role field, so an open conflict stays open: the form still holds the fields from
  // before the other administrator's save, and only a form save (the warned overwrite) or Reload latest ends it.
  // The cached server copy takes the new version, so applying it does not step the version back.
  if (latestFromServer) latestFromServer = { ...latestFromServer, version }
}

// The matrix's save met a role that has moved on. With unsaved edits in the form its item conflict handling
// takes over (the stale fields stay until the warned overwrite or Reload latest). Without any, nothing of the
// user's is at stake: the form takes the latest item and a permission-specific banner offers the grants reload.
async function onMatrixConflict(): Promise<void> {
  const forId = id.value
  const m = meta.value
  if (!m || forId === undefined || hasUnsavedEdits()) {
    await recoverFromConflict()
    return
  }
  const token = recoveryGuard.next()
  try {
    const latest = await fetchLatestForm(m, forId)
    if (!recoveryGuard.isCurrent(token)) return
    // The form stays editable during the fetch: an edit typed meanwhile is kept, as with unsaved edits at the start.
    if (hasUnsavedEdits()) keepEditsWithLatest(latest, false)
    else applyLatestToCleanForm(latest)
  } catch (e) {
    if (recoveryGuard.isCurrent(token)) onLatestFetchFailed(e)
  }
}

// The latest copy of a role replaces the untouched form. When it locks the role for this caller, the lock note
// and the matrix's own notice explain the state, so no grants-reload banner is armed.
function applyLatestToCleanForm(latest: FormModel): void {
  setModel(latest)
  captureSavedRole()
  latestFromServer = null
  conflict.value = false
  revertConflict.value = false
  matrixConflict.value = !(savedRoleIsSuperAdmin.value || lockedBySuperAdmin.value)
  if (matrixConflict.value) void focusBannerEl(matrixConflictBanner)
}

// Whether the matrix now shows the server's grants; true when there is no matrix to re-read.
async function rereadGrants(): Promise<boolean> {
  return (await matrix.value?.reload()) ?? true
}

function reloadMatrix(): Promise<boolean> {
  matrixConflict.value = false
  return rereadGrants()
}

// Resolves with whether the server copy is now what the form shows, grants included.
async function reloadLatest(): Promise<boolean> {
  if (!latestFromServer) return false
  recoveryGuard.next()
  setModel(latestFromServer) // full overwrite: discard the user's edits for the server copy
  // setModel aliases (does not clone) the objects, so drop the cached copy: subsequent user edits
  // would otherwise silently mutate this "server copy" if it were reused.
  latestFromServer = null
  conflict.value = false
  matrixConflict.value = false
  revertConflict.value = false
  errors.value = {}
  serverError.value = ''
  // The matrix's super-admin notice reflects the last-SAVED state, not the unsaved checkbox.
  if (name.value === ROLE_COLLECTION)
    captureSavedRole()
  // The grants are the server's too: re-read them, which drops any unsaved ticks.
  if (!isCreate.value && name.value === ROLE_COLLECTION) return rereadGrants()
  return true
}

// Takes the server's current item as the committed state. `withGrants` re-reads a role's grants even when no
// permission banner is open. `guarded` drops the result when another committed state arrived while the read
// was running, and keeps edits typed meanwhile. Resolves with whether the grants it re-read are now shown; rejects when the read fails. A
// result that arrives after the view has gone, or for another item, is dropped.
async function adoptLatestItem(withGrants: boolean, guarded: boolean): Promise<boolean> {
  const itemId = id.value
  if (!meta.value || itemId === undefined) return false
  const token = guarded ? recoveryGuard.next() : undefined
  // The item is re-fetched in full (same shape as the edit-load) rather than trusting a partial response.
  // setModel re-baselines, so the form is not considered dirty afterward.
  const item = await itemsApi.get(name.value, itemId, {
    deep: editableRelations.value,
  })
  if (!alive || id.value !== itemId || !meta.value) return false
  if (token !== undefined && !recoveryGuard.isCurrent(token)) return false
  const latest = parseItemToForm(meta.value, item, langStore.languages, resolveCollection)
  // A guarded read can finish after the user typed again: their edits stay, the conflict notice offers the server copy.
  if (guarded && (hasUnsavedEdits() || rolePanelsDirty())) {
    keepEditsWithLatest(latest, false)
    return true
  }
  recoveryGuard.next()
  setModel(latest)
  // The fetched copy is the server's committed state: any pending conflict banner and its cached server
  // copy are void. An open permission banner offered the grants reload, so the grants are re-read with the item.
  const grantsRead = withGrants || matrixConflict.value ? rereadGrants() : Promise.resolve(true)
  conflict.value = false
  matrixConflict.value = false
  revertConflict.value = false
  latestFromServer = null
  errors.value = {}
  serverError.value = ''
  if (name.value === ROLE_COLLECTION) captureSavedRole()
  return grantsRead
}

// Resolves with whether the latest copy of the item, and the grants an open permission banner offered to reload,
// are now shown. The POST /revert response omits translations and relations, so the item is re-read; the
// drawer owns the success toast. A revert can restore the role's super-admin flag, which the re-read captures.
async function onReverted(): Promise<boolean> {
  try {
    return await adoptLatestItem(false, false)
  } catch (e) {
    serverError.value = e instanceof Error ? e.message : t('common.reloadFailed')
    return false
  }
}

// The Reload latest button leaves the page with its banner, and a status says the latest version is loaded. When
// the button's focus dropped to <body>, the page title takes it; a reload that left the banner in place or a focus
// the user moved meanwhile is left alone. Grants that could not be re-read leave their failure sentence, which
// takes the focus instead, and no status.
async function reloadFromBanner(reload: () => Promise<boolean>, bannerShown: () => boolean): Promise<void> {
  const loaded = await reload()
  await nextTick()
  if (!loaded) {
    if (document.activeElement === document.body) await matrix.value?.focusFailure()
    return
  }
  if (bannerShown()) return
  toast.add({ severity: 'success', summary: t('itemForm.latestLoaded'), life: 3000 })
  if (document.activeElement === document.body) pageHeader.value?.focusTitle()
}
const onReloadLatestClick = () => reloadFromBanner(reloadLatest, () => conflict.value)
const onReloadMatrixClick = () => reloadFromBanner(reloadMatrix, () => matrixConflict.value)
const onRevertReloadClick = () => reloadFromBanner(onReverted, () => revertConflict.value)

function onRevertConflict(): void {
  revertConflict.value = true
}

// The confirmation and the drawer each hand focus back as they finish closing, so the notice takes it after both.
function onRevertConflictClosed(): void {
  void focusBannerEl(revertConflictBanner)
}

async function onDelete(): Promise<void> {
  if (deleting.value || extensionBusy.value) return
  deleting.value = true
  try {
    await deleteAfterConfirm()
  } finally {
    deleting.value = false
  }
}

async function deleteAfterConfirm(): Promise<void> {
  const { header, message } = deleteConfirm(t, deleteKindFor(meta.value))
  // severity 'danger' is the confirmStore vocabulary (not the toast one) and drives the
  // destructive variant on ConfirmHost's accept button.
  if (!(await confirm.require({ header, message, severity: 'danger' }))) return
  try {
    await itemsApi.remove(name.value, id.value!)
    // Editing the Language collection changes which locale tabs every other form shows.
    if (name.value === LANGUAGE_COLLECTION) await langStore.reload()
    deleted.value = true
    void router.push({ name: 'collection-list', params: { name: name.value } })
  } catch (e) {
    serverError.value = writeFailureMessage(e, t, 'common.deleteFailed')
  }
}

function onBackToDashboard(): void {
  void router.push({ name: 'dashboard' })
}

function onCancel(): void {
  // Routes back — naturally intercepted by the leave guard below, so no extra prompt here.
  void router.push({ name: 'collection-list', params: { name: name.value } })
}

// Warn before navigating away (SPA route change) with unsaved edits. Registered
// synchronously in setup so vue-router picks it up. Returns a Promise the router awaits:
// resolve(true) allows the navigation, resolve(false) cancels it and keeps the user here.
function guardLeave(): Promise<boolean> {
  // An expired session or a logout is heading for login: unsaved edits are dropped by design, not confirmed.
  if (auth.skipsLeaveGuards) return Promise.resolve(true)
  // Unified guard — also dirty if the mounted permission matrix (Role edit) has unsaved
  // grants, so a single confirm covers both instead of two independently-registered guards firing
  // sequentially on the same navigation.
  if (!(hasUnsavedEdits() || rolePanelsDirty())) return Promise.resolve(true)
  const { header, message } = unsavedConfirm(t)
  // Cancel and dismiss (Escape — an AlertDialog is not backdrop-dismissible, and ConfirmHost
  // renders no close button) are the same outcome here by design: confirmStore guarantees every
  // request settles its Promise exactly once, so there is no third "closed without answering"
  // state that would otherwise leave this navigation awaiting forever.
  return confirm.require({ header, message })
}
onBeforeRouteLeave(() => guardLeave())
// A same-route-record, params-only navigation (RelatedList row click, create -> edit) does
// NOT trigger onBeforeRouteLeave — the router treats it as an update of the reused component. Run the
// same dirty guard here so unsaved edits are not silently discarded. Only guard an actual record
// switch (id or collection changed); a query-only change keeps the user on the same item, so allow it.
onBeforeRouteUpdate(async (to, from) => {
  if (to.params.id !== from.params.id || to.params.name !== from.params.name) return guardLeave()
  return true
})

// Warn before a full browser unload (tab close / reload / hard navigation) with unsaved
// edits. The browser shows its own native dialog — preventDefault is all that is needed; custom
// text is not honoured by modern browsers.
function onBeforeUnload(e: BeforeUnloadEvent): void {
  if (hasUnsavedEdits() || rolePanelsDirty()) {
    e.preventDefault()
  }
}
onMounted(() => window.addEventListener('beforeunload', onBeforeUnload))
onBeforeUnmount(() => window.removeEventListener('beforeunload', onBeforeUnload))

// ---- extension actions ----
function formContext(): FormActionContext {
  const locked = lockedBySuperAdmin.value
  return {
    collection: name.value, canRead: auth.canRead(name.value),
    canWrite: canWrite.value && !locked, canDelete: canDelete.value && !locked,
    id: idStr.value, version: model.version, refresh,
  }
}

const formActions = computed<FormAction[]>(() => {
  if (isCreate.value) return []
  const here = extensions.formActions.filter((a) => a.collections.includes(name.value))
  return here.length > 0 ? actionsFor(here, formContext()) : []
})
// A deep compare, read only when an action is rendered.
const unsavedForActions = computed(() => hasUnsavedEdits() || rolePanelsDirty())
const waitingForWork = computed(() => submitting.value || saveClosed.value || matrixSaving.value || deleting.value)

// While extension work runs every action button shows busy; during a save or delete they are disabled.
function formActionState(): { busy: boolean; disabled: boolean; hint?: string } {
  // Extension work keeps every button focusable, so the focus an action's opener holds survives a refresh.
  if (extensionBusy.value) return { busy: true, disabled: false }
  if (waitingForWork.value) return { busy: false, disabled: true }
  if (unsavedForActions.value) return { busy: false, disabled: true, hint: t('extensions.saveFirst') }
  return { busy: false, disabled: false }
}

// Re-reads the item and takes it as the saved state; the form stays locked meanwhile. Never rejects: a failed
// read shows the not-found page or the form's error banner, and a result or failure arriving after the view has gone is dropped.
async function refresh(): Promise<void> {
  const itemId = id.value
  if (!alive || itemId === undefined) return
  const stillHere = (): boolean => alive && id.value === itemId
  refreshing.value += 1
  try {
    await adoptLatestItem(showMatrix.value, true)
    if (stillHere() && name.value === USER_COLLECTION) await captureSavedUser(itemId, true)
    // Editing the Language collection changes which locale tabs every other form shows.
    if (stillHere() && name.value === LANGUAGE_COLLECTION) await langStore.reload()
  } catch (e) {
    if (stillHere()) onLatestFetchFailed(e)
  } finally {
    refreshing.value -= 1
  }
}

function onOpenHistory(): void {
  if (!extensionBusy.value) showHistory.value = true
}

const saveBar = ref<HTMLElement | null>(null)
useFocusClearOfBar(saveBar)

onMounted(init)
defineExpose({ init, onSubmit, onDelete, onCancel, reloadLatest, onReverted, onRevertConflict, revertConflict, showHistory, model, errors, serverError, itemLoadError, notFound, loading, conflict, guardLeave })
</script>

<template>
  <section class="item-form-view grid grid-cols-[minmax(0,1fr)] gap-1">
    <p v-if="loading" class="text-muted-foreground">{{ t('itemForm.loading') }}</p>
    <div v-else-if="!meta && schema.loadError" class="grid justify-items-start gap-3">
      <p class="error" role="alert">{{ schema.loadError }}</p>
      <Button type="button" variant="outline" class="schema-retry" @click="init">{{ t('common.retry') }}</Button>
    </div>
    <div v-else-if="!meta" class="grid justify-items-start gap-3">
      <PageHeader :title="t('itemForm.collectionNotFound')" />
      <Button type="button" variant="outline" @click="onBackToDashboard">{{ t('itemForm.backToDashboard') }}</Button>
    </div>
    <div v-else-if="notFound" class="grid justify-items-start gap-3">
      <PageHeader :title="t('itemForm.itemNotFound')" />
      <Button type="button" variant="outline" @click="onCancel">{{ t('itemForm.back') }}</Button>
    </div>
    <div v-else-if="loadRejected !== null" class="grid justify-items-start gap-3">
      <PageHeader :title="t('itemForm.itemLoadRejectedTitle')" />
      <p class="text-muted-foreground">{{ t('itemForm.itemLoadRejected') }}</p>
      <details v-if="loadRejected" class="text-sm text-muted-foreground">
        <summary class="cursor-pointer">{{ t('itemForm.loadRejectedDetails') }}</summary>
        <p>{{ loadRejected }}</p>
      </details>
      <Button type="button" variant="outline" @click="onCancel">{{ t('itemForm.back') }}</Button>
    </div>
    <div v-else-if="itemLoadError !== null" class="grid justify-items-start gap-3">
      <p class="error" role="alert">{{ itemLoadError }}</p>
      <Button type="button" variant="outline" class="item-retry" @click="init">{{ t('common.retry') }}</Button>
    </div>
    <div v-else-if="isCreate && !canWrite" class="grid justify-items-start gap-3">
      <PageHeader :title="t('itemForm.noCreatePermissionTitle')" />
      <p class="text-muted-foreground">{{ t('itemForm.noCreatePermission') }}</p>
    </div>
    <template v-else>
      <PageHeader ref="pageHeader" :title="isCreate ? t('itemForm.new', { label: meta.label }) : t('itemForm.edit', { label: meta.label })">
        <template #lead>
          <Button type="button" variant="ghost" size="icon" :aria-label="t('itemForm.back')" @click="onCancel">
            <ChevronLeft class="size-4" />
          </Button>
        </template>
        <template #actions>
          <ExtensionActionButton
            v-for="action in formActions"
            :key="action.id"
            :action="action"
            v-bind="formActionState()"
            @trigger="trigger(action, formContext())"
          />
          <Button v-if="!isCreate && meta.revisions" type="button" variant="ghost" :disabled="extensionBusy" @click="onOpenHistory">
            <History class="size-4" />{{ t('revisions.open') }}
          </Button>
          <Button v-if="!isCreate && canDelete" type="button" variant="destructive"
                  :disabled="deleteBlockedHint !== undefined || deleting || extensionBusy" :title="deleteBlockedHint"
                  :aria-describedby="deleteDescribedBy" @click="onDelete">
            {{ t('itemForm.delete') }}
          </Button>
          <!-- The page's one Save button. From 768px the wrapper has no box of its own and Save sits in the
               header; below it the wrapper is a bar pinned to the bottom of the screen (tokens.css reserves
               its height while it exists). It keeps its place in the DOM and the tab order. -->
          <div
            v-if="canWrite"
            ref="saveBar"
            data-save-bar
            class="md:contents max-md:fixed max-md:inset-x-0 max-md:bottom-0 max-md:z-20 max-md:flex max-md:h-[calc(var(--save-bar-height)+env(safe-area-inset-bottom))] max-md:items-center max-md:border-t max-md:bg-card max-md:px-4 max-md:pb-[env(safe-area-inset-bottom)]"
          >
            <Button type="button" class="max-md:w-full" :disabled="formBusy || matrixSaving || lockedBySuperAdmin" :title="lockedHint"
                    :aria-describedby="lockedBySuperAdmin ? LOCKED_NOTE_ID : undefined" @click="onSubmit">{{ saveLabel }}</Button>
          </div>
        </template>
      </PageHeader>

      <div
        v-if="conflict"
        ref="conflictBanner"
        tabindex="-1"
        class="conflict-banner mb-4 flex items-center gap-4 rounded-md border border-warning bg-warning/10 px-4 py-3 text-foreground"
        role="alert"
      >
        <span class="conflict-text flex-1">{{ t('itemForm.conflictText') }}</span>
        <Button type="button" variant="outline" size="sm" @click="onReloadLatestClick">{{ t('itemForm.reloadLatest') }}</Button>
      </div>

      <div
        v-if="matrixConflict"
        ref="matrixConflictBanner"
        tabindex="-1"
        class="matrix-conflict-banner mb-4 flex items-center gap-4 rounded-md border border-warning bg-warning/10 px-4 py-3 text-foreground"
        role="alert"
      >
        <span class="flex-1">{{ t('rbac.matrixConflictText') }}</span>
        <Button type="button" variant="outline" size="sm" @click="onReloadMatrixClick">{{ t('itemForm.reloadLatest') }}</Button>
      </div>

      <div
        v-if="revertConflict"
        ref="revertConflictBanner"
        tabindex="-1"
        class="revert-conflict-banner mb-4 flex items-center gap-4 rounded-md border border-warning bg-warning/10 px-4 py-3 text-foreground"
        role="alert"
      >
        <span class="flex-1">{{ t('revisions.revertConflict') }}</span>
        <Button type="button" variant="outline" size="sm" @click="onRevertReloadClick">{{ t('itemForm.reloadLatest') }}</Button>
      </div>

      <p v-if="lockedHint" :id="LOCKED_NOTE_ID" class="mb-4 rounded-md border px-4 py-3 text-sm text-muted-foreground" role="note">
        {{ lockedHint }}
      </p>
      <p v-if="showDeleteNote" :id="DELETE_NOTE_ID" class="mb-4 rounded-md border px-4 py-3 text-sm text-muted-foreground" role="note">
        {{ deleteBlockedHint }}
      </p>

      <ItemForm
        ref="itemForm"
        :key="formKey"
        :meta="meta"
        :item-id="id"
        :model="model"
        :locales="langStore.languages"
        :errors="errors"
        :drafts="drafts"
        :server-error="serverError"
        :disabled="!canWrite || lockedBySuperAdmin || formBusy"
        :relation-option-hint="relationOptionHint"
        :can-read-collection="canReadCollection"
        :collection-label="collectionLabel"
        @submit="onSubmit"
        @draft="onDraft"
      />

      <div v-if="hasPanels" class="mt-8 grid min-w-0 grid-cols-[minmax(0,1fr)] gap-8 border-t pt-8">
        <PermissionMatrix
          v-if="showMatrix"
          ref="matrix"
          :role-id="idStr"
          :is-super-admin-role="savedRoleIsSuperAdmin"
          :create-mode="isCreate"
          :readonly="!canWrite || lockedBySuperAdmin"
          :busy="formBusy"
          :version="model.version"
          @saved="onMatrixSaved"
          @conflict="onMatrixConflict"
        />
        <EffectivePermissionsPanel v-if="showEffective" :user-id="idStr" :role-ids="selectedRoleIds" />
        <PasswordPanel v-if="showResetPassword" :disabled="lockedBySuperAdmin" :disabled-hint="lockedHint"
                       :described-by="lockedHint ? LOCKED_NOTE_ID : undefined"
                       @reset="resetPasswordOpen = true" />
        <AccessTokenPanel v-if="showAccessToken" ref="tokenPanel" :user-id="idStr"
                          :manageable="canManageCredentials" :disabled-hint="lockedHint"
                          :described-by="lockedHint ? LOCKED_NOTE_ID : undefined" />
      </div>
      <ChangePasswordDialog
        v-if="showResetPassword"
        v-model:open="resetPasswordOpen"
        :target-user-id="idStr"
        @changed="tokenPanel?.reload()"
      />

      <RevisionHistoryDrawer
        v-if="!isCreate && meta.revisions"
        v-model:visible="showHistory"
        :collection="name"
        :item-id="idStr"
        :can-revert="canWrite"
        :version="model.version"
        :kept-fields="revertKeptFields"
        @reverted="onReverted"
        @conflict="onRevertConflict"
        @conflict-closed="onRevertConflictClosed"
      />
    </template>
    <ExtensionDialogHost :dialog="openDialog" @close="closeDialog" />
  </section>
</template>
