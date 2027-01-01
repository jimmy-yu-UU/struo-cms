# E2E tests (Playwright)

Three suites, configured as separate Playwright projects (`playwright.config.ts`):

- **`core`** (`pnpm e2e`) — framework-only specs under `e2e/` (excluding `e2e/sample/**` and `e2e/layout/**`): auth, login
  lock, media, media folders, media soft-delete, roles, settings. No content collections required;
  green on a default checkout.
- **`sample`** (`pnpm e2e:sample`) — specs under `e2e/sample/`: collections, items CRUD, relations,
  revisions and related flows. Requires the Blog sample installed first: run `./struo sample:install` and `./struo migrate`,
  then start the host. The config adds this project only while `e2e/sample/` exists.
- **`layout-chromium`**, **`layout-firefox`**, **`layout-webkit`** (`pnpm e2e:layout`) — specs under
  `e2e/layout/`: the pages and dialogs its scenarios open, at phone, tablet and desktop widths, checked for
  anything that is cut off or cannot be reached. The projects exist while that folder does.
  See [Layout suite](#layout-suite).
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
database or password, only a served admin. A request the mock does not know, an API request to another origin
than the page's, and any error the page raises fail the test. The data has long names, a wide table, six
content languages and a long SSO provider name on purpose.

Build and serve the admin, then run the suite from `frontend/`:

```bash
node_modules/.bin/vite build
node_modules/.bin/vite preview --host 127.0.0.1 --port 5290 --strictPort &
E2E_BASE_URL=http://127.0.0.1:5290 pnpm e2e:layout
```

`layout-chromium` always runs; set `E2E_ALL_BROWSERS=1` to add Firefox and WebKit. To run one engine, name it:

```bash
E2E_ALL_BROWSERS=1 E2E_BASE_URL=http://127.0.0.1:5290 pnpm e2e:layout --project=layout-webkit
```

Unlike `core`, the layout projects run several workers side by side (`pnpm e2e:all` does not).

`pnpm e2e:typecheck` type-checks the `core` and `layout` specs; `e2e/sample` is not included. `pnpm build` leaves them out.

### What a test is

A test is one size and one group of pages, so a failure names the engine, the size and the scenario. The
sizes are 320×640, 375×667, 667×375, 768×1024, 820×1180, 1024×768 and 1280×800. The first six have touch.

`reach()` in `e2e/layout/reach.ts` lists what a person could not reach: a page wider than the window, a
dialog or menu outside it, a control or heading cut off by the window or by a box that hides its overflow,
a scroller squeezed to nothing, a control before the start of its scroller with no scroll position that
brings it into view. A hidden, inert or one-pixel box is left out, and so is a flat box marked closed.

`TOUCH_REPORT=<file prefix>` writes what each case of `touch.spec.ts` found.

### The specs

| File | What it checks |
| --- | --- |
| `layout.spec.ts` | Every scenario of `scenarios.ts` at every size, with `reach()`. |
| `reach.spec.ts` | `reach()` itself, on small pages. |
| `structure.spec.ts` | The list at 1440×900 with the sidebar open and folded. The folded sidebar at 1024×768 and 1280×400 with more collections than fit. The top bar stays at the top of a long page. |
| `touch.spec.ts` | At the touch sizes: every button, checkbox, radio, switch and image resize handle whose hit area is under 24 px (40 px for a dialog's close button) or answers to something else. A close button leaves the title and the first field alone. |
| `language.spec.ts` | One interface-language control is available at every width. The account menu's list fits a 320px window. The login page's select is reachable, clear of the card, keeps the focus, and its choice survives a reload. |
| `saveBar.spec.ts` | Below 768px the bar that holds Save answers at every scroll position and the end of each page clears it. From 768px Save stays in the header. |
| `content.spec.ts` | The edit page and the list: a refused save, long titles, the language tabs, a focused field, the editor's menus, the loading veil. |
| `media.spec.ts` | The media list at each size, dialogs and paths with long names, and selecting without a keyboard. |
| `editorTouch.spec.ts` | The rich text editor by touch: a long press on a table cell or an image, a touch scroll, a second finger, resizing an image. |

The other files are not specs: `layoutTest.ts` (the test fixture and the sizes), `mockApi.ts` and
`mockData.ts`, `scenarios.ts` (the pages and dialogs `layout.spec.ts` opens), `helpers.ts` (open a page,
the sidebar state, a size by width), `labels.ts` (the build's English labels and interface languages),
`reach.ts` and `touchProbe.ts`.

### In a fork

Your own pages get their own spec file beside the core ones, for example `e2e/layout/orders.spec.ts`. Leave
`scenarios.ts` as it is. The file imports `test` and `expect` from `layoutTest.ts`, so the mock, the sizes
and the error checks apply. `reach()` checks a page that is open, `openPage()` and `sizeOf()` open it at a
size, and `mockOptions` changes what the mock answers. An answer for a collection of yours goes into
`mockApi.ts`.

What to adapt:

- A request your admin makes at every start that the mock does not know fails each test and is named in the
  list of unmatched requests. Give it an answer in `mockApi.ts`.
- Interface languages come from the build's own list (`src/locales/index.ts`). With one language the language
  cases are skipped and say why. The suite always runs in English, whatever the build's
  default language is, because the mock selects `en`. Only a build without the English catalog has to change
  `labels.ts` and the locators that name English labels.
- The locators that name a label read it from the English catalog. A label you change there changes them too.

To remove the suite, delete `e2e/layout/`. The config then defines no layout project, and the other projects
are as they were. Also delete `scripts/runLayoutSuite.ts`, its test `tests/runLayoutSuite.test.ts`, the
`e2e:layout` script, and the `layout` job in `.github/workflows/ci.yml` (it ends green without the
folder). `pnpm e2e:layout` without the folder prints that the suite is missing.

## Artifacts

Playwright writes `test-results/` and `playwright-report/` on failures/traces; these are gitignored
and should not be committed.

## Further reading

[Chapter 22](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/22-testing) covers all four test layers (backend, admin SPA
unit, E2E, and the schema contract) and which of them CI runs. CI's `e2e` job runs the `core` project
in Chromium against the Compose stack. Its `layout` job runs the layout suite, one job per engine, against the
admin image alone. The `sample` project is not run by CI.
A fork that deletes the installed sample files also deletes this directory's `sample/` specs.
