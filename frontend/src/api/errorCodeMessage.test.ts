import { describe, it, expect } from 'vitest'
import { fixedMessageFor, fixedSentenceFor } from './errorCodeMessage'
import { i18n } from '../i18n'

describe('fixedMessageFor', () => {
  it('names the key and the wait of the database sentence', () => {
    expect(fixedMessageFor('DATABASE_UNAVAILABLE')).toEqual({ key: 'errors.databaseUnavailable' })
    expect(fixedMessageFor('DATABASE_UNAVAILABLE', 9)).toEqual({
      key: 'errors.databaseUnavailableWithWait',
      params: { seconds: 9 },
    })
  })

  it('names the key of the search sentence and ignores a wait', () => {
    expect(fixedMessageFor('SEARCH_UNAVAILABLE', 9)).toEqual({ key: 'errors.searchUnavailable' })
  })

  it.each([[undefined], ['UNAUTHORIZED'], ['toString']])('has no message for %s', (code) => {
    expect(fixedMessageFor(code)).toBeUndefined()
    expect(fixedSentenceFor(code)).toBeUndefined()
  })

  it('words the sentence in the current interface language', () => {
    i18n.global.locale.value = 'en'
    expect(fixedSentenceFor('DATABASE_UNAVAILABLE', 3)).toBe('The database is temporarily unavailable. Please try again in 3 seconds.')
  })
})
