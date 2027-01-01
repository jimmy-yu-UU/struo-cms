import { i18n } from '../i18n'
import type { LocalizedMessage } from '../lib/apiErrorMessage'

// The error codes whose server sentence is fixed, with the key of the sentence in the interface
// language. A code listed here is worded by the UI; any other code shows the server's own sentence.
const FIXED_SENTENCE_KEYS: Readonly<Record<string, string>> = {
  DATABASE_UNAVAILABLE: 'errors.databaseUnavailable',
  SEARCH_UNAVAILABLE: 'errors.searchUnavailable',
}

const DATABASE_UNAVAILABLE = 'DATABASE_UNAVAILABLE'

/**
 * The key and parameters of the sentence for an error code the server answers with a fixed sentence;
 * undefined for any other code. Keeping the key lets a screen translate it again when the interface
 * language changes. `retryAfterSeconds` adds the wait to the database sentence.
 */
export function fixedMessageFor(code: string | undefined, retryAfterSeconds?: number): LocalizedMessage | undefined {
  if (code === undefined || !Object.hasOwn(FIXED_SENTENCE_KEYS, code)) return undefined
  if (code === DATABASE_UNAVAILABLE && retryAfterSeconds !== undefined) {
    return { key: 'errors.databaseUnavailableWithWait', params: { seconds: retryAfterSeconds } }
  }
  return { key: FIXED_SENTENCE_KEYS[code] }
}

/** The sentence in the interface language for a code `fixedMessageFor` knows; undefined for any other. */
export function fixedSentenceFor(code: string | undefined, retryAfterSeconds?: number): string | undefined {
  const message = fixedMessageFor(code, retryAfterSeconds)
  return message && i18n.global.t(message.key, message.params ?? {})
}
