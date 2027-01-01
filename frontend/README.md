# StruoCMS Frontend (Vue 3 SPA)

The admin single-page app: Vue 3 + TipTap, authenticating against the StruoCMS API (`Struo.Api`). Built
with Vite, Pinia, Vue Router, and Tailwind v4 + shadcn-vue. See [chapter 3](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/03-getting-started)
for the full quick-start (starting the API alongside this SPA) and [chapter 19](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/19-admin-customization)
for customizing the admin UI.

## Install

```bash
pnpm install
```

## Dev server

```bash
pnpm dev
```

Starts Vite on `http://localhost:5173`. By default the SPA talks to the API through Vite's dev proxy
(`/api` → `http://localhost:5221`, configured in `vite.proxy.ts`), so the browser sees the API as
same-origin and no CORS setup is required. Start the API separately on port 5221 (chapter 3).

## Unit / component tests

```bash
pnpm test
```

Runs the Vitest suite (component + store + client tests, `jsdom` environment). This is separate from
`pnpm e2e` (Playwright) — see `e2e/README.md`.

## Build

```bash
pnpm build
```

Type-checks (`vue-tsc -b`) and produces a production bundle in `dist/`.

## E2E tests (Playwright)

```bash
pnpm e2e         # core project: framework-only specs
pnpm e2e:sample  # sample project: requires the Blog sample installed (./struo sample:install); absent once e2e/sample/ is deleted
pnpm e2e:layout  # layout projects: the pages and dialogs the scenarios open, at every width, API mocked; one engine: E2E_ALL_BROWSERS=1 pnpm e2e:layout --project=layout-webkit
pnpm e2e:typecheck  # type-check the core and layout specs (`pnpm build` does not; e2e/sample is not included)
pnpm e2e:all     # every project, one worker at a time
```

Except for the layout projects, which mock the API, the tests need a running API and database; see `e2e/README.md` for prerequisites and setup, and
[chapter 22](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/22-testing) for what the test layers cover and what CI does and
does not run.

## Manually verifying sample-only flows (e.g. revision history)

Some admin flows only exist on collections with `Revisions = true` — currently only the sample's
`Article` (`templates/samples/blog/Content/Blog/Article.cs.template`), since none of the seven core collections opts in.
To exercise such a flow against this SPA (revision history, revert, etc.), install the sample into the
API first: from the repository root run `./struo sample:install` and `./struo migrate`.
Rebuild and start the API on `:5221` as usual (chapter 3), then `pnpm dev` here — no separate frontend
configuration is needed.

**In the template repository this is a temporary, uncommitted install — delete the copied files as soon
as you're done**: `src/Struo.Api/Content/Blog/` and the `CreateBlogSchema` file in
`src/Struo.Api/Migrations/`, and confirm `git status` shows no stray file before moving on. Deleting the
files does not undo `migrate`: the tables the sample migration created stay in the database and its
version row becomes orphaned, so use a throwaway database or drop the tables. A fork keeps
them if it wants the sample. The sample is optional starter content, not shipped capability — see the
core/sample boundary in `AGENTS.md`.
