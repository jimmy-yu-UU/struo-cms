import { existsSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { defineConfig } from '@playwright/test'

// Present only while `e2e/sample/` exists; deleting it removes the project.
const sampleSpecsDir = fileURLToPath(new URL('./e2e/sample', import.meta.url))
const hasSampleSpecs = existsSync(sampleSpecsDir)

// Likewise for the layout suite: without `e2e/layout/` there are no layout projects and nothing else changes.
const layoutSpecsDir = fileURLToPath(new URL('./e2e/layout', import.meta.url))
const hasLayoutSpecs = existsSync(layoutSpecsDir)

// Set E2E_BASE_URL to run against an already-deployed stack (e.g. the compose admin at
// http://localhost:8080); no dev server is started then. Unset, the specs run against `pnpm dev`.
const externalBaseURL = process.env.E2E_BASE_URL

// The layout suite runs in Chromium always; Firefox and WebKit join when E2E_ALL_BROWSERS is set.
const allBrowsers = Boolean(process.env.E2E_ALL_BROWSERS)
const layoutProject = (browserName: 'chromium' | 'firefox' | 'webkit') => ({
  name: `layout-${browserName}`,
  testDir: './e2e/layout',
  // No shared state: every test mocks the API, so the tests of a project run side by side.
  fullyParallel: true,
  use: { browserName, serviceWorkers: 'block' as const, locale: 'en-US', actionTimeout: 5000 },
  expect: { timeout: 15_000 },
})

export default defineConfig({
  // The `core` and `sample` specs share one seeded admin account and one database, so each of those
  // projects has one worker and its specs run one at a time. Against the dev server there is a second
  // reason: it transforms each Vue SFC/module on demand on first request, and several workers navigating
  // at once all trigger that cold compile simultaneously and can starve the single dev-server process
  // past a normal navigation timeout. Projects do not wait for each other, so a run of several of them
  // (`pnpm e2e:all`) passes --workers=1 to keep `core` and `sample` apart. The layout projects need
  // neither limit and take the rest of this pool when they run alone.
  workers: 4,
  // baseURL defaults to localhost (not 127.0.0.1): the specs need cookie-host parity with E2E_API,
  // which also targets localhost — E2E_BASE_URL and E2E_API must use the same host, or auth
  // cookies are not shared.
  use: { baseURL: externalBaseURL ?? 'http://localhost:5173', trace: 'on-first-retry' },
  webServer: externalBaseURL
    ? undefined
    : {
        command: 'pnpm dev',
        // Vite itself is pinned to the IPv4 loopback (see vite.config.ts); poll that same address
        // rather than localhost so this readiness check can't resolve to a different interface.
        url: 'http://127.0.0.1:5173',
        reuseExistingServer: true,
        timeout: 60_000,
      },
  projects: [
    // Framework-only: runs against the default template, no content collections required.
    { name: 'core', testDir: './e2e', testIgnore: ['**/e2e/sample/**', '**/e2e/layout/**'], workers: 1 },
    // Mocked API, no account or database: the pages and dialogs its scenarios open must be reachable at
    // every width. WebKit has one retry: a request the engine drops under load (a stylesheet or a font)
    // fails the test that saw it, and the second run measures the page again. A failure that repeats is real.
    ...(hasLayoutSpecs
      ? [layoutProject('chromium'), ...(allBrowsers ? [layoutProject('firefox'), { ...layoutProject('webkit'), retries: 1 }] : [])]
      : []),
    // Present only while `e2e/sample/` exists. Requires the Blog sample installed: `./struo sample:install`,
    // `./struo migrate`, then start the host.
    ...(hasSampleSpecs ? [{ name: 'sample', testDir: './e2e/sample', workers: 1 }] : []),
  ],
})
