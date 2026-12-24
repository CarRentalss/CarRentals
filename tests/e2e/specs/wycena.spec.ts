import { expect, test, type Page } from '@playwright/test'
import { acceptCookies, inDays } from './helpers'

// Termin daleko w przód, żeby test nie zależał od bieżących wynajmów.
// exact: true, bo "Od" i "Do" są też w środku etykiety "Miasto odbioru".
async function askForPrice(page: Page): Promise<void> {
  const form = page.getByRole('form', { name: 'Formularz wyceny' })
  await form.getByLabel('Od', { exact: true }).fill(inDays(60))
  await form.getByLabel('Do', { exact: true }).fill(inDays(63))
  await form.getByLabel('Wiek kierowcy').fill('30')
  await form.getByLabel('Staż prawa jazdy (lata)').fill('8')
  await form.getByLabel('Miasto odbioru').fill('Warszawa')
  await form.getByRole('button', { name: 'Sprawdź ceny' }).click()
}

// Funkcja 2: szczegóły auta i wycena (cena dzienna, ubezpieczenie, ważność oferty)
test.describe('Szczegóły auta i wycena', () => {
  test.beforeEach(async ({ page }) => {
    await acceptCookies(page)
  })

  test('z listy wyników wchodzimy na stronę auta z jego danymi', async ({ page }) => {
    await page.goto('/cars?make=Toyota&model=Corolla')

    // Taki sam model może mieć też inna wypożyczalnia, więc klikamy auto z naszej
    await page.locator('a[href^="/cars/our/"]').first().click()

    await expect(page).toHaveURL(/\/cars\/our\/\d+/)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Toyota Corolla')
    await expect(page.getByText('Rok produkcji')).toBeVisible()
    await expect(page.getByText('Wypożyczalnia')).toBeVisible()
    await expect(page.getByRole('heading', { name: 'Sprawdź cenę' })).toBeVisible()
  })

  test('wycena pokazuje wypożyczalnię, ceny i do kiedy oferta jest ważna', async ({ page }) => {
    await page.goto('/cars/our/1')
    await askForPrice(page)

    // Oferty są od najtańszej, a pierwsza może być z innej wypożyczalni
    const offer = page.locator('.offer').filter({ has: page.locator('.offer__provider', { hasText: /^Car Rentals$/ }) })
    await expect(offer).toBeVisible()
    await expect(offer).toContainText('Cena za dzień')
    await expect(offer).toContainText('Ubezpieczenie za dzień')
    await expect(offer).toContainText('Razem za 3 dni')
    await expect(offer.locator('.offer__total')).toContainText('zł')
    await expect(offer.locator('.offer__expiry')).toContainText(/Ważna do \d{1,2}:\d{2}/)
  })

  test('formularz nie puszcza wyceny bez danych kierowcy', async ({ page }) => {
    await page.goto('/cars/our/1')
    const form = page.getByRole('form', { name: 'Formularz wyceny' })

    await form.getByLabel('Wiek kierowcy').fill('')
    await form.getByLabel('Staż prawa jazdy (lata)').fill('')
    await form.getByRole('button', { name: 'Sprawdź ceny' }).click()

    await expect(form.getByText('Podaj wiek.')).toBeVisible()
    await expect(form.getByText('Podaj staż prawa jazdy.')).toBeVisible()
    await expect(page.locator('.offer')).toHaveCount(0)
  })

  test('niezalogowany po kliknięciu Wynajmij trafia do logowania', async ({ page }) => {
    await page.goto('/cars/our/1')
    await askForPrice(page)
    // Napis jest przy każdej ofercie, a ofert może być kilka
    const offer = page.locator('.offer').first()
    await expect(offer).toBeVisible()
    await expect(offer.getByText('Wynajem wymaga logowania.')).toBeVisible()

    await page.getByRole('button', { name: /Wynajmij/ }).first().click()

    // Na Azure to strona logowania Microsoft, w mocku zaślepka pod adresem logowania Brokera
    await expect(page).toHaveURL(/login\.microsoftonline\.com|\/api\/v1\/auth\/login/)
  })
})
