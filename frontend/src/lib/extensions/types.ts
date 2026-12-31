import type { Component } from 'vue'
import type { UiLocale } from '../../locales'

/** A button label: one string for every locale, or per-locale text that must carry `en`. */
export type ExtensionLabel = string | ({ en: string } & Partial<Record<UiLocale, string>>)

export type ActionContext = {
  collection: string
  canRead: boolean
  canWrite: boolean
  canDelete: boolean
  /** Reloads the data the page shows. */
  refresh: () => Promise<void>
}
export type ListActionContext = ActionContext & {
  /** The filter, sort and locale parameters the list request sends, without paging. */
  query: URLSearchParams
}
export type RowActionContext = ActionContext & { id: string; row: Record<string, unknown> }
export type FormActionContext = ActionContext & { id: string; version: number | undefined }

/** Loads a dialog component on demand; the module's `default` is the component. */
export type DialogLoader = () => Promise<{ default: Component }>

type Behaviour<C> =
  | { dialog: DialogLoader; run?: never }
  | { run: (context: C) => Promise<void> | void; dialog?: never }

type ActionBase<C> = {
  id: string
  collections: readonly string[]
  label: ExtensionLabel
  icon?: Component
  /** Without it an action shows only for users who can write. */
  visible?: (context: C) => boolean
}

export type ExtensionAction<C> = ActionBase<C> & Behaviour<C>
export type ListAction = ExtensionAction<ListActionContext>
export type RowAction = ExtensionAction<RowActionContext> & { icon: Component }
export type FormAction = ExtensionAction<FormActionContext>

export type Extensions = {
  listActions: readonly ListAction[]
  rowActions: readonly RowAction[]
  formActions: readonly FormAction[]
}
