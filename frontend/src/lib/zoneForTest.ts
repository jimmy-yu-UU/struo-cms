// Test helper: pins the JS engine's local time zone by setting TZ on the Node process that runs the
// tests. Callers assert `new Date(...).getTimezoneOffset()` afterwards to prove the zone applied.
type NodeGlobal = { process?: { env: Record<string, string | undefined> } }

export function readTimeZone(): string | undefined {
  return (globalThis as NodeGlobal).process?.env.TZ
}

export function setTimeZone(tz: string | undefined): void {
  const env = (globalThis as NodeGlobal).process?.env
  if (!env) throw new Error('setTimeZone needs a Node process')
  if (tz === undefined) delete env.TZ
  else env.TZ = tz
}
