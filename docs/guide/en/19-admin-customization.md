# 19. Admin Customization

The StruoCMS admin UI is a Vue 3 SPA designed so that most customization happens through backend metadata alone. This chapter explains when editing `frontend/src` is actually necessary, how the frontend is organized, and how to customize themes, icons, the rich-text editor, UI languages, branding, and proxy settings.

## Ask whether metadata is enough

Defining a backend class with `[CmsCollection]` and `[CmsField]` automatically generates a sidebar entry, a schema-driven paginated list, and a create/edit form — without touching a single line of Vue. Every field, table column, and label comes from one source of truth: `GET /api/schema`.

Metadata alone covers:

- Collection display names and `Icon` (valid keys of `ICON_MAP`, with unknown names falling back to a generic file icon — see [Chapter 5: Defining Collections](05-collections.md))
- Field editor interfaces and validation rules ([Chapter 6: Field Types and Editors](06-field-types.md))
- Collection- and field-level `Hidden`, relations ([Chapter 8: Relations](08-relations.md)), and RBAC grants ([Chapter 17: Roles and Permissions](17-roles-and-permissions.md))

Edit `frontend/src` only when you need something metadata cannot express:

1. A custom field editor not provided by any built-in interface.
2. Visual theming beyond changing the brand name and logo.
3. A new human language for the admin UI itself.
4. A bespoke workflow that does not fit the generic list/form layout.

## The `frontend/src` map

Two entry files sit at the root (`App.vue` and `main.ts`), with everything else organized by concern. Unit tests (`.test.ts`) live alongside their modules:

- `api/`: One module per REST resource plus a shared fetch wrapper aware of the unified response envelope.
- `assets/`: Global styling and design tokens — `tokens.css` and `theme.css`.
- `components/`: `ItemForm.vue` at the root, feature subdirectories, and vendored shadcn-vue primitives under `ui/`.
- `composables/`: Shared UI logic (`useConfirm.ts`, `useToast.ts`).
- `i18n/`: The `vue-i18n` instance wired to `locales/`.
- `layouts/`: `AppShell.vue`, the top bar, sidebar, and content frame shared across authenticated routes.
- `lib/`: Framework-independent TypeScript helpers, including the field-interface registry (`fieldTypes/`) and icon map.
- `locales/`: Admin UI message catalogs (`en.ts`, `zh-TW.ts`), completely separate from content locales.
- `router/`: Route definitions and the "Page not found" view (with a button back to the dashboard), auth/permission navigation guards, chunk-404 reload recovery, and route meta types.
- `stores/`: Pinia stores (`authStore`, `appConfigStore`, `schemaStore`, `themeStore`, `uiLocaleStore`, `languageStore`, `confirmStore`).
- `theme/`: Pre-mount bootstrap reading `localStorage` and media queries before Pinia or Vue initializes.
- `types/`: TypeScript counterparts to backend DTOs and form-component types.
- `views/`: One component per route (dashboard, collection list, form, media library, settings, login).

The sections below cover theming, sidebar icons, `ui/` components, the rich-text editor, UI languages, branding, custom field editors, and the dev proxy.

## Design tokens and the theme

`tokens.css` and `theme.css` coordinate light and dark modes through a single `.app-dark` class on the root element — there is no second switch to keep in sync.

- **`tokens.css`**: Tailwind CSS entry point and shadcn semantic token layer (`--background`, `--foreground`, `--primary`, `--radius`, sidebar tokens, etc.), declared under `:root` and `.app-dark`. A `@theme inline` block maps tokens to Tailwind utilities (`bg-background`, `text-primary`), shared by vendored `ui/` and first-party components. It also repoints shadcn's `.dark` convention to `.app-dark` — do not rename `.app-dark`, as both e2e tests and the pre-mount paint script depend on it.
- **`theme.css`**: Global **unlayered** CSS defining custom properties (page/surface/foreground, status, shadow, overlay, font) consumed by first-party scoped CSS, plus `html`/`body` resets and theme-switch transition rules.

Both stylesheets are imported once in `main.ts` (`tokens.css` first, followed by `theme.css` and the toast library's stylesheet, which does not self-import). `themeStore` toggles `.app-dark` on the root element and persists `struo.theme` in `localStorage`. Before Vue mounts, initial theme resolution checks `localStorage` (`struo.theme`) → `prefers-color-scheme` → light.

When re-theming colors, keep three things in mind:

- **Where to edit**: Change the semantic custom properties under `:root` and `.app-dark` in `tokens.css`; when customizing first-party shell chrome such as the sidebar or breadcrumbs, update the matching properties in `theme.css` as well.
- **Dark-mode recessed surfaces**: Because cards and page backgrounds converge to the same shade in dark mode, the recessed surface one step below cards has its own token in `tokens.css`.
- **Palette is source code, not runtime config**: `Branding:Name` and `Branding:LogoUrl` change only the name and logo; colors live in the stylesheet source.

::: warning Caution: Unlayered styles beat Tailwind layers
Because `theme.css` sits outside any CSS `@layer`, its declarations beat layered Tailwind utilities on the same element regardless of specificity (unless the layered rule adds `!important`). A hand-written CSS override that quietly does nothing is, nine times out of ten, this rule at work.
:::

## Adding a sidebar icon

`ICON_MAP` maps fixed string keys to Lucide components. `resolveIcon` accepts either the key itself or a legacy `pi …`/`pi-…` class string, falling back to a generic file icon for unknown names so the sidebar never breaks.

Built-in keys by category:

- **Navigation and shell**: `th-large`, `images`, `cog`, `bars`, `user`, `sign-out`, `sun`, `moon`, `angle-down`, `angle-left`, `angle-right`, `chevron-left`
- **Actions**: `plus`, `search`, `pencil`, `eye`, `trash`, `undo`, `check`, `times`, `upload`, `copy`, `history`, `replay`
- **Sorting and alignment**: `arrow-up`, `arrow-down`, `align-left`, `align-center`, `align-right`, `align-justify`
- **Rich-text lists and tables**: `list`, `sort-numeric-down`, `table`
- **File and media kinds**: `file`, `file-edit`, `file-pdf`, `file-word`, `file-excel`, `image`, `video`, `volume-up`, `folder`, `folder-plus`
- **Collection semantic names**: `article`, `tag`, `megaphone`

To add a sidebar icon: import the Lucide component in `frontend/src/lib/icons.ts`, register a key in `ICON_MAP`, and reference that key in `[CmsCollection(Icon = ...)]`. A coverage test enforces that every `pi-` icon token still referenced in source exists in `ICON_MAP` (extra unused keys do not fail the test).

## Restyling a vendored `ui/` component

`frontend/src/components/ui/` contains 33 vendored, generated, read-only component directories (`button`, `dialog`, `table`, `select`, `sidebar`, and more).

::: warning Caution: Do not edit `ui/` or rely on deep selectors
Treat `ui/` as read-only and avoid reaching inside with deep selectors: Vue attaches its scope id only to a child component's **root** element, never to internal nodes. Only the CSS token layer reaches those internal nodes reliably.
:::

Restyle from the outside in, avoiding `!important`:

1. **Token layer**: Edit semantic custom properties in `tokens.css` to update every usage globally.
2. **Call-site `class` prop**: Every styled vendored component merges its `class` prop through a shared class helper, letting you override a single instance with utility classes.
3. **Wrapper component**: For overrides beyond tokens and utilities, wrap the component and style it in your wrapper's unlayered scoped CSS.

## The rich-text editor

The `richText` editor separates interaction into five surfaces: the always-visible **toolbar**, the text-selection **bubble menu**, the table/image **context menu**, direct-manipulation **node views**, and the keyboard-driven **slash menu**.

### Command registry and slash menu

Commands live in `richTextCommands.ts` as `{ id, labelKey, group, icon, glyph, glyphTag, isActive, run }` entries, where `group` is `inline`, `align`, `block`, `insert`, or `history`:

- **Toolbar**: Renders the full registry plus three custom controls that do not fit a single command (heading level, color, size-picking table insert).
- **Bubble menu**: Displays only the `inline` group when text is selected.
- **Slash menu**: Assembled in four fixed segments — heading levels (`HEADING_LEVELS` in `richTextHeadings.ts`, H2–H6) → `block` entries → one hand-written 3×3 header-row table entry → `insert` entries. Adding a `block` or `insert` entry to the registry automatically surfaces it in both the toolbar and slash menu.
  - Aliases must be **lowercase ASCII** (search terms are lowercased, while aliases are compared verbatim). `/` trigger and keyboard handling live in `richTextSlashExtension.ts`.

### File quick reference

All files below live under `frontend/src/components/fields/` except `tokens.css`:

- Commands and toolbar/bubble menu: `richTextCommands.ts`
- Slash menu entries and aliases: `richTextSlashCommands.ts`
- Heading levels: `richTextHeadings.ts`
- Link dialog: `RichTextLinkDialog.vue`
- Table and image context actions: `richTextTableActions.ts`, `richTextImageActions.ts`
- Image resize behavior and handle styles: `RichTextInput.vue`
- Typography tokens: `tokens.css`

::: danger Security Warning: Sanitizer drops non-allowlisted tags with their entire subtree
When the server-side HTML sanitizer encounters a disallowed tag, it removes the tag **together with its entire subtree**, not merely the wrapper. Watch out for two data-loss traps:

1. **Table wrapper `<div>` option**: Enabling the table extension's "wrapping `<div>`" option deletes every table completely on save unless `div` is added to the sanitizer allowlist first.
2. **Adding `<h1>` to the slash menu**: The allowlist starts at `h2` (the page title is already an H1), so `<h1>` elements and their text are stripped on save. Supporting H1 requires updating the sanitizer allowlist first, widening the heading-level type, and adding a label key to every locale file.
:::

::: details Advanced details: Hand-written slash entries, links, image resizing, typography, and `<thead>`
- **Hand-written slash entries**: Missing a `labelKey` from `EN_LABELS` (assembled at module load from headings, the registry, and the table entry) throws as soon as the slash menu opens. Compute `enLabel` through the shared resolver — not `t(key)` — or English-name matching silently breaks when the UI is not in English.
- **Link dialog (`RichTextLinkDialog.vue`)**: Shared by the toolbar and bubble menu via the `link` command. Collects URL, an "open in a new tab" toggle, and a remove button when inside an existing link. Sets `target` only; `rel` is derived server-side by the sanitizer (see [Chapter 6](06-field-types.md)).
- **Image resizing**: Click to select an image, then drag any of its eight handles (four corners and four edge midpoints). Drag mechanics (minimum width, eight directions, aspect lock) come from the upstream extension; handle visibility and 10px-square styling (smaller than WCAG 2.2's recommended 24×24) live in `RichTextInput.vue`'s scoped style. The field overrides `height` not to serialize, so saved `<img>` tags persist `width` only and derive height proportionally.
- **Typography**: The editor carries `class="prose dark:prose-invert"`; override `--tw-prose-*` custom properties in `tokens.css` as **unlayered** rules.
- **Server-side `<thead>` promotion**: Because the editor schema has no `thead` node, the sanitizer wraps a table's first row in `<thead>` whenever every cell in that row is a `<th>` and no `<thead>` exists (runs on every `RichText` write, without backfilling existing rows). Rows below the first marked as headers via the context menu remain inside `<tbody>` and render as normal rows both in the editor and once published.
:::

## UI language

The admin interface language is independent of content locales: it is never sent to the API, and available choices come from registered frontend catalogs rather than server configuration (see [Chapter 7: Multilingual Content](07-i18n.md)).

StruoCMS runs `vue-i18n` in non-legacy mode, registering catalogs centrally in the `catalogs` object of `frontend/src/locales/index.ts`. Two catalogs ship (`zh-TW.ts` and `en.ts`), structured into screen namespaces (`nav`, `login`, `itemForm`, `settings`, etc.) plus `fields.richtext`. The `UiLocale` type, i18n message table, switcher options, and key-symmetry test all derive from `catalogs`.

- **Default and build-time override**: Defaults to `en`. Override at build time with `VITE_DEFAULT_UI_LOCALE` (dev server reads `frontend/.env`; image builds read committed `frontend/.env.production`). An unregistered value logs a console warning and falls back to `en`. Keep `en` registered as the fallback catalog — removing it breaks type checking.
- **Runtime initialization and switching**: Before mount, the app uses `struo.uiLocale` from `localStorage` when it names a registered catalog, otherwise the default; the i18n fallback points at the default, and `<html lang>` follows the locale in effect. `uiLocaleStore.set()` updates i18n, sets `<html lang>`, persists the choice, and rejects unregistered codes.
- **Switcher visibility**: `UiLanguageSwitcher` in the app shell is the sole caller of `uiLocaleStore.set()` and hides itself automatically when only one catalog is registered.

### Adding a UI language

1. Add a new catalog file matching the key structure of existing catalogs.
2. Register it in `catalogs` in `frontend/src/locales/index.ts`.
3. Add a `lang.<code>` entry (the switcher option label) to **every** catalog.
4. Optionally set `VITE_DEFAULT_UI_LOCALE` to make it the default.
5. Rebuild the SPA (both the registry and env variable are read at build time).

A unit test checks key symmetry across every registered catalog and fails if any key is missing in one catalog; at runtime, a missing key falls back to the default catalog.

### Translating core collections and audit fields

Names of core collections, field and relation labels, `file.status` options, and the `System` group name live under each catalog's `core` namespace:

- When a server-sent label matches the `en` catalog value, the UI displays the current interface language's translation. When it differs (a fork customized a core label) or `core` has no entry (fork-owned collections/fields or untranslated keys), the server label is displayed verbatim without falling back to the default catalog.
- Two translations apply to **every collection, including fork collections**: group names matched by text (putting a fork collection in `System` translates the group label too) and the four system audit fields (`createdAt`, `createdBy`, `updatedAt`, `updatedBy`) via `core.audit`.
- `frontend/tests/coreLabels.test.ts` checks every key against `schema/core-collections.json`, ensuring `en` matches the snapshot and `zh-TW` has non-empty translations.

## Branding

Brand name and logo follow two layers: values saved in **Site Settings** take precedence, while `Branding:Name` and `Branding:LogoUrl` serve as deployment-time defaults (see `Branding` in [Chapter 4: Configuration Reference](04-configuration.md)).

- **In-app editor**: A super-admin-only form under Site Settings submitting the brand name and logo file id.
- **Caching and immediate eviction**: Anonymous `GET /api/config` resolves effective values field by field and caches the response in memory per instance for 30 seconds. Saving settings — or any committed change to the logo file (trashed, purged, restored, edited, or swapped) — evicts the cache immediately on the handling instance (other replicas refresh when their 30-second TTL expires).
- **Logo publish-status checks**: Saving rejects unpublished logo files, and every cache recomputation re-verifies that the logo file is still `published`, falling back to the deployment default only when the file is not `published` or does not exist (see [Chapter 15](15-files-and-media.md)).
- **Live SPA updates**: The SPA fetches config once before mount into `appConfigStore` (rendering a single-letter mark when no logo URL resolves) and uses a watcher to keep the browser tab title synced live. In-app renames apply immediately; restarting the API is required only when changing deployment-time defaults.

## Custom field editors

To replace the default editor component for a field interface, swap the component on its entry in `frontend/src/lib/fieldTypes/registry.ts`. See [Chapter 6: Field Types and Editors](06-field-types.md) for the complete walkthrough.

## The dev proxy and `VITE_API_BASE_URL`

In development, the `server` block in `frontend/vite.config.ts` (excerpt) governs the dev server:

```ts
  server: {
    port: 5173,
    host: '127.0.0.1',
    proxy: devProxy, // from frontend/vite.proxy.ts
  },
```

- **Pinning `127.0.0.1`**: Prevents Windows environments that resolve `localhost` to IPv6 (`[::1]`) first from breaking connections to `http://localhost:5173`.
- **Same-origin dev proxy**: `devProxy` in `frontend/vite.proxy.ts` forwards `/api` plus OIDC callback paths (`/signin-oidc`, `/signin-oidc-{id}`, `/signout-callback-oidc-{id}`) to the API on `:5221` **without** `changeOrigin`, preserving the browser's `Host` so OIDC redirect URIs resolve to `:5173` and [Chapter 3: Getting Started](03-getting-started.md) requires no CORS configuration.
- **Targeting another dev API**: Change `API_TARGET` in `frontend/vite.proxy.ts`. For a host-routed remote API, also set `changeOrigin: true` on `/api` (note that this shifts OIDC `redirect_uri` to the remote host, which must be registered with your provider).

::: warning Caution: Cross-origin deployment and `VITE_API_BASE_URL`
Set `VITE_API_BASE_URL` in `frontend/.env` (copied from `frontend/.env.example`) only when hosting the SPA on a different origin from the API. The value must include `/api` (for example, `https://api.example.com/api`); trailing slashes are ignored. It is a build-time variable read in `apiClient.ts` (falling back to `/api` when unset), requiring a dev-server restart or rebuild after changes.

Cross-origin hosting also requires `Struo:Cors:AllowedOrigins` on the API, which forces `Secure` session cookies (HTTPS on both sides) and supports **only sibling subdomains of one registrable domain** (see [Chapter 4](04-configuration.md)). For full static-hosting setup and required response headers, see "Hosting the admin SPA on a static host" in [Chapter 20: Deployment](20-deployment.md).
:::

## What's next

With admin customization covered, continue to [Chapter 20: Deployment](20-deployment.md) for production container setup, reverse proxies, TLS, and operational checks.
