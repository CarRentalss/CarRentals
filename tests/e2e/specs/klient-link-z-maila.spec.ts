import { expect, test, type Page } from '@playwright/test'
import { acceptCookies, askForPriceFromProfile, inDays, login, moveClock, offerFrom, onlyOnMock } from './helpers'

/** Wycenia auto i zwraca taki adres, jaki Broker wkłada do maila (SearchResultsMailer.BuildLink). */
async function linkFromMail(page: Page): Promise<string> {
  const answer = page.waitForResponse((r) => r.request().method() === 'POST' && r.url().endsWith('/api/v1/offers'))
  await askForPriceFromProfile(page)
  const { offers } = (await (await answer).json()) as { offers: { quoteId: string }[] }
  expect(offers.length).toBeGreaterThan(0)
  return `/cars/our/1?wyniki=${offers.map((o) => o.quoteId).join(',')}`
}

// Funkcja 7: link do wyników wyszukiwania z maila, ważny 10 minut
test.describe('Klient: link do wyników z maila', () => {
  onlyOnMock()

  test.beforeEach(async ({ page }) => {
    await acceptCookies(page)
    await login(page, 'klient', { returnUrl: '/cars/our/1' })
  })

  test('link otwiera te same oferty bez logowania i bez nowej wyceny', async ({ page, browser }) => {
    const link = await linkFromMail(page)

    // Druga przeglądarka bez sesji, np. telefon, na którym ktoś czyta maila
    const phone = await browser.newContext({ baseURL: new URL(page.url()).origin, locale: 'pl-PL' })
    const other = await phone.newPage()
    let quoted = false
    other.on('request', (r) => (quoted ||= r.method() === 'POST' && r.url().endsWith('/api/v1/offers')))
    await other.goto(link)

    await expect(other.getByText('To wyniki z linku w mailu. Są ważne 10 minut od wyszukiwania.')).toBeVisible()
    await expect(other.locator('.offer__total')).toHaveText(['510,00 zł', '540,00 zł'])
    expect(quoted).toBe(false)
    await phone.close()
  })

  test('po wejściu z linku formularz ma ten sam termin, a logowanie wraca do tych samych ofert', async ({ page, context }) => {
    const link = await linkFromMail(page)
    await context.clearCookies()
    await page.goto(link)
    await expect(offerFrom(page, 'Car Rentals')).toBeVisible()
    const form = page.getByRole('form', { name: 'Formularz wyceny' })
    await expect(form.getByLabel('Od', { exact: true })).toHaveValue(inDays(60))
    await expect(form.getByLabel('Do', { exact: true })).toHaveValue(inDays(63))

    await offerFrom(page, 'Car Rentals').getByRole('button', { name: /Wynajmij/ }).click()
    await page.getByRole('link', { name: 'Zaloguj jako klient' }).click()

    await expect(page).toHaveURL(new RegExp(`${link.replace(/[?]/g, '\\?').replaceAll(',', '(,|%2C)')}$`))
    await expect(page.getByText('To wyniki z linku w mailu.')).toBeVisible()
  })

  test('zalogowany klient wynajmuje auto prosto z linku', async ({ page }) => {
    await page.goto(await linkFromMail(page))
    await offerFrom(page, 'Car Rentals').getByRole('button', { name: /Wynajmij/ }).click()
    await page.getByRole('button', { name: 'Potwierdź wynajem' }).click()

    await expect(page).toHaveURL(/\/rentals\/[0-9a-f-]{36}$/)
    await expect(page.getByText('Czeka na potwierdzenie')).toBeVisible()
  })

  test('po 10 minutach link wygasa i można sprawdzić cenę od nowa', async ({ page }) => {
    const link = await linkFromMail(page)
    await moveClock(page, 11)
    await page.goto(link)

    await expect(page.getByRole('alert')).toHaveText('Link do wyników wygasł. Sprawdź cenę jeszcze raz.')
    await expect(page.locator('.offer')).toHaveCount(0)

    await askForPriceFromProfile(page)
    await expect(page.locator('.offer').first()).toBeVisible()
  })

  test('zepsuty link nie wywraca strony auta', async ({ page }) => {
    await page.goto('/cars/our/1?wyniki=to-nie-jest-numer')

    await expect(page.getByRole('alert')).toContainText('Nieprawidłowy link do wyników.')
    await expect(page.getByRole('button', { name: 'Sprawdź ceny' })).toBeEnabled()
  })
})
