import { CATALOG_LOCALES, catalogs } from '../../src/locales'

// What the admin shows in English, read from the build's own catalog, so that a label that changes
// there does not leave a locator behind. The suite runs in an English browser.
export const en = catalogs.en

// The interface languages this build offers. The language control exists from two on.
export const UI_LOCALES = CATALOG_LOCALES
export const OFFERS_LANGUAGE_CHOICE = UI_LOCALES.length > 1

// Some cases need the Traditional Chinese catalog; a build without it leaves them out.
export const HAS_TRADITIONAL_CHINESE = (UI_LOCALES as readonly string[]).includes('zh-TW')
