// `pnpm e2e:layout`: runs the layout projects of Playwright. Without a `--project` argument it runs
// all of them; with one (`--project=layout-webkit`) it runs only that. The suite is a folder a project
// may delete; this says so instead of letting Playwright report a project that does not exist.
import { spawnSync } from 'node:child_process'
import { existsSync } from 'node:fs'
import { createRequire } from 'node:module'
import { fileURLToPath } from 'node:url'

const LAYOUT_DIR = fileURLToPath(new URL('../e2e/layout', import.meta.url))
const ALL_LAYOUT_PROJECTS = '--project=layout-*'
const NAMES_A_PROJECT = (argument: string): boolean => argument === '--project' || argument.startsWith('--project=') || argument === '-p'

export function playwrightArguments(given: readonly string[]): string[] {
  return given.some(NAMES_A_PROJECT) ? [...given] : [ALL_LAYOUT_PROJECTS, ...given]
}

function main(): void {
  if (!existsSync(LAYOUT_DIR)) {
    console.error('frontend/e2e/layout is not there, so there is no layout suite to run. Restore the folder, or leave this script out of your checks.')
    process.exitCode = 1
    return
  }
  const cli = createRequire(import.meta.url).resolve('@playwright/test/cli')
  const run = spawnSync(process.execPath, [cli, 'test', ...playwrightArguments(process.argv.slice(2))], { stdio: 'inherit' })
  process.exitCode = run.status ?? 1
}

if (import.meta.main) main()
