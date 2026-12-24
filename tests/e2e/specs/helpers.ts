import { randomUUID } from 'node:crypto'
import { expect, test, type Locator, type Page } from '@playwright/test'

/** Data za N dni jako "YYYY-MM-DD" (pole type="date"). */
export function inDays(days: number): string {
  const date = new Date()
  date.setDate(date.getDate() + days)
  const pad = (n: number) => String(n).padStart(2, '0')
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`
}

/** Baner o ciasteczkach zasłania dół strony, więc w testach innych funkcji zamykamy go z góry. */
export async function acceptCookies(page: Page): Promise<void> {
  await page.addInitScript(() => window.localStorage.setItem('carrentals.cookieNotice', 'accepted'))
}

/**
 * Testy po zalogowaniu działają tylko na mocku. Na prawdziwej stronie loguje Entra ID,
 * a hasła do kont testowych nie trzymamy w repo ani w pipeline.
 */
export function onlyOnMock(): void {
  test.skip(!!process.env.E2E_BASE_URL, 'Wymaga logowania, działa tylko na mocku Brokera')
}

export interface LoginOptions {
  returnUrl?: string
  /** Wspólne wynajmy: klient i pracownik z tym samym numerem widzą te same dane. */
  swiat?: string
  /** Klient bez żadnych wypożyczeń. */
  pusto?: '1'
  /** Pierwsze logowanie: w profilu są tylko dane z konta. */
  profil?: 'pusty'
  /** Wypożyczalnia odrzuci nowe wnioski. */
  wniosek?: 'odrzuc'
  /** Druga wypożyczalnia nie odpowiada na wycenę. */
  prowadzacy?: 'timeout' | 'error'
}

/** Loguje przez adres, który ma tylko mock (mock-broker.mjs), i wchodzi na returnUrl. */
export async function login(page: Page, as: 'klient' | 'pracownik', options: LoginOptions = {}): Promise<void> {
  await page.goto(`/__mock/login?${new URLSearchParams({ as, ...options })}`)
}

export const newWorld = (): string => randomUUID()

/** Przesuwa zegar mocka, żeby nie czekać na proces w tle ani na wygaśnięcie oferty. */
export async function moveClock(page: Page, minutes: number): Promise<void> {
  const response = await page.request.get(`/__mock/przesun-czas?minuty=${minutes}`)
  expect(response.ok()).toBe(true)
}

/** Wypełnia terminy i wysyła formularz wyceny. Dane kierowcy zostają takie, jakie strona wzięła z profilu. */
export async function askForPriceFromProfile(page: Page, days = 3): Promise<void> {
  const form = page.getByRole('form', { name: 'Formularz wyceny' })
  await form.getByLabel('Od', { exact: true }).fill(inDays(60))
  await form.getByLabel('Do', { exact: true }).fill(inDays(60 + days))
  await form.getByRole('button', { name: 'Sprawdź ceny' }).click()
}

/** Oferta jednej wypożyczalni na liście wyników. */
export function offerFrom(page: Page, provider: string): Locator {
  return page.locator('.offer').filter({ has: page.getByRole('heading', { name: provider, exact: true }) })
}

/** Wypożyczenie klienta na liście, po nazwie auta. */
export function rentalOf(page: Page, car: string): Locator {
  return page
    .getByRole('list', { name: 'Lista wypożyczeń' })
    .getByRole('listitem')
    .filter({ has: page.getByRole('heading', { name: car, exact: true }) })
}

/** Najmniejszy poprawny PNG (1x1), API sprawdza pierwsze bajty pliku. */
export const PNG = Buffer.from(
  'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==',
  'base64',
)
