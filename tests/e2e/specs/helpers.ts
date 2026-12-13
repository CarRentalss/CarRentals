import type { Page } from '@playwright/test'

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
