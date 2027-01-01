# E2E tests (Playwright)

Three suites, configured as separate Playwright projects (`playwright.config.ts`):

- **`core`** (`pnpm e2e`) — framework-only specs under `e2e/` (excluding `e2e/sample/**` and `e2e/layout/**`): auth, login
  lock, media, media folders, media soft-delete, roles, settings. No content collections required;
  green on a default checkout.
- **`sample`** (`pnpm e2e:sample`) — specs under `e2e/sample/`: collections, items CRUD, relations,
  revisions and related flows. Requires the Blog sample installed first: run `./struo sample:install` and `./struo migrate`,
  then start the host. The config adds this project only while `e2e/sample/` exists.
- **`layout-chromium`**, **`layout-firefox`**, **`layout-webkit`** (`pnpm e2e:layout`) — specs under
  `e2e/layout/`: every page and dialog of the admin at phone, tablet and desktop widths, checked for
  anything that is cut off or cannot be reached. See [Layout suite](#layout-suite).
- **`pnpm e2e:all`** runs every project, one worker in total, so `core` and `sample` never run side by side.

## Prerequisites

`core` and `sample` need, at minimum:

- The API running and reachable at the base URL the specs call (default
  `http://localhost:5221`, the `http` launch profile's `applicationUrl`; override with `E2E_API` — this
  is separate from the Vite dev-proxy target in `vite.proxy.ts`, which is not environment-driven).
- A reachable, migrated database with the seeded bootstrap admin (`Auth:BootstrapAdmin:Email` /
  `Auth:BootstrapAdmin:Password`). The API refuses to start on an unmigrated database: run
  `./struo migrate` once (from the repository root), or set `Database:MigrateOnStartup=true` in local
  configuration. A local database built by v0.8.x CodeFirst needs `migrate:baseline` once instead.
  `E2E_PASSWORD` is required: the template ships no bootstrap password, so the specs fail at load
  without it. Set it to the seeded admin's password (`Auth__BootstrapAdmin__Password`).
  `E2E_EMAIL` defaults to the shipped `admin@admin.com`.
- No login-rate-limit override needed for a default checkout. `RateLimiting:Login` (the per-client-IP
  limiter, which counts every attempt — success or failure — against its window) ships **disabled** by
  default, and `RateLimiting:LoginAccount` (the per-account throttle, on by default) only counts
  *failed* attempts, so the suites' repeated *successful* logins across specs never trip either one. A
  fork that has turned `RateLimiting:Login:Enabled` back on for its own deployment needs
  `RateLimiting__Login__Enabled=false` for the test run instead, for the reason above.
- The Vite dev server — unless `E2E_BASE_URL` is set, Playwright starts this for you
  (`playwright.config.ts`'s `webServer` block, `reuseExistingServer: true`), so `pnpm dev` does not
  need to be running separately, though it's fine if it already is.
- `pnpm e2e:sample` additionally needs the Blog sample installed (`./struo sample:install`, `./struo migrate`) and whatever seed data
  each sample spec documents inline. `relations.spec.ts` creates its own `category` and `tag` rows
  through the API and purges them afterwards, so it needs no seed rows. Specs that create data
  (e.g. `items.spec.ts`) stamp their records with a unique value (`E2E_STAMP`, default `e2e`) so a
  run is self-cleaning and safe to repeat or run in parallel against a shared database — pass a
  unique stamp explicitly when in doubt:

  ```bash
  E2E_STAMP=$(date +%s) pnpm e2e:sample
  ```

## Running

From `frontend/`, with the API and database already up (see
[chapter 3](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/03-getting-started)'s quick start for the standard way to bring
those up):

```bash
pnpm e2e
```

Pass the credentials:

```bash
E2E_EMAIL=someone@example.com E2E_PASSWORD=your-admin-password pnpm e2e
```

### Against an already-deployed stack

Set `E2E_BASE_URL` to the admin SPA's URL to run the specs against a stack that is already up, such
as the Docker Compose one (nginx on `http://localhost:8080` proxies `/api` on the same origin).
Playwright then starts no dev server. Point `E2E_API` at the same host, because the auth cookie is
shared only between identical hosts:

```bash
E2E_BASE_URL=http://localhost:8080 E2E_API=http://localhost:8080 E2E_PASSWORD=your-admin-password pnpm e2e
```

`E2E_PASSWORD` is the compose stack's `STRUO_ADMIN_PASSWORD`. With `E2E_BASE_URL` unset, the specs
run against `pnpm dev` on `http://localhost:5173`.

## Layout suite

The layout projects answer every `/api` request from a mock (`e2e/layout/mockApi.ts`), so they need no API,
database or password, only a served admin. A request the mock does not know, and any error the page raises,
fails the test, as does an API request to another origin than the page. The data has long names, a wide table, six content languages and a long SSO provider
name on purpose.

Build and serve the admin, then run the suite from `frontend/`:

```bash
node_modules/.bin/vite build
node_modules/.bin/vite preview --host 127.0.0.1 --port 5290 --strictPort &
E2E_BASE_URL=http://127.0.0.1:5290 pnpm e2e:layout
```

`layout-chromium` always runs; set `E2E_ALL_BROWSERS=1` to add Firefox and WebKit. Unlike `core`, the
layout projects run several workers at once (`pnpm e2e:all` does not).

Each test is one width (320×640, 375×667, 667×375, 768×1024, 1024×768 or 1280×800) and one group of
pages, so a failure names the engine, the width and the scenario. `reach()` in `e2e/layout/reach.ts` lists what a
person could not reach: a page wider than the window, a dialog or menu outside it, a control or heading cut off
by the window or by a box that hides its overflow, a scroller squeezed to nothing, a control before the start
of its scroller, with no scroll position that brings it into view. A hidden, inert or one-pixel box, and a flat box marked closed, is left out. `reach.spec.ts` checks `reach()` itself on small pages. `structure.spec.ts` adds the list at 1440×900 with the
sidebar open and folded, the folded sidebar (a rail of icons) at 1024×768 and 1280×400 with more collections
than fit the window, and checks that the top bar stays at the top of a long page. `touch.spec.ts` runs the touch sizes only and lists every button, checkbox, radio, switch and image resize handle whose hit area (found with `elementFromPoint` around its centre) is smaller than 24 px, or 40 px for the close button of a dialog, or whose centre or inner points answer to something else. It also checks that a close button's area leaves the title and the first field alone. `TOUCH_REPORT=<file prefix>` writes what each case found. `language.spec.ts` checks that exactly one of the two interface-language controls (the top bar's select above 520px, the account menu's radio group at 520px and below) is available at every width, and that the menu stays inside a 320px window with a long list of long names. It also checks the login page's own select: reachable at every width, clear of the card with a message shown, a message that changes language without taking the focus, and a chosen language that survives a reload and applies after signing in. `saveBar.spec.ts` checks the bar that holds Save below 768px: it answers at every scroll position, the end of each page (last field, last panel, a page with messages) clears it, a field reached with Tab is covered by neither bar, dialogs, drawers and popovers are above it, a toast never overlaps it, no ancestor breaks its `position: fixed`, and there is no bar or reserved space without write permission or once the page is left. From 768px it checks that Save stays in the header. `editorTouch.spec.ts` drives the rich text editor with touch: a held touch press on a table cell or an image
opens its actions (with and without a `contextmenu` event), a press on text opens no menu, a touch scroll leaves the focus alone, and the
table button lists the actions while the caret is in a table, an open menu is closed by the next touch, a second finger arms
nothing, and a touch drag on an image handle commits the width.

## Artifacts

Playwright writes `test-results/` and `playwright-report/` on failures/traces; these are gitignored
and should not be committed.

## Further reading

[Chapter 22](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/22-testing) covers all four test layers (backend, admin SPA
unit, E2E, and the schema contract) and which of them CI runs. CI's `e2e` job runs the `core` project
against the Compose stack, then the layout projects in all three browsers; the `sample` project is not run by CI.
A fork that deletes the installed sample files also deletes this directory's `sample/` specs.
