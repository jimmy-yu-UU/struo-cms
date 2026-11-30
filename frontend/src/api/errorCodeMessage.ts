import { i18n } from '../i18n'

// The error codes whose server sentence is fixed, with the key of the sentence in the interface
// language. A code listed here is worded by the UI; any other code shows the server's own sentence.
const FIXED_SENTENCE_KEYS: Readonly<Record<string, string>> = {
  DATABASE_UNAVAILABLE: 'errors.databaseUnavailable',
  SEARCH_UNAVAILABLE: 'errors.searchUnavailable',
}

const DATABASE_UNAVAILABLE = 'DATABASE_UNAVAILABLE'

/**
 * The sentence in the interface language for an error code the server answers with a fixed sentence;
 * undefined for any other code. `retryAfterSeconds` adds the wait to the database sentence.
 */
export function fixedSentenceFor(code: string | undefined, retryAfterSeconds?: number): string | undefined {
  if (code === undefined || !Object.hasOwn(FIXED_SENTENCE_KEYS, code)) return undefined
  const { t } = i18n.global
  if (code === DATABASE_UNAVAILABLE && retryAfterSeconds !== undefined) {
    return t('errors.databaseUnavailableWithWait', { seconds: retryAfterSeconds })
  }
  return t(FIXED_SENTENCE_KEYS[code])
}
