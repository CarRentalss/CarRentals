import { expect, test, type Page } from '@playwright/test'
import { acceptCookies, askForPriceFromProfile, login, newWorld, offerFrom, onlyOnMock } from './helpers'

const rows = (page: Page) => page.getByRole('row').filter({ has: page.getByRole('cell') })

test.describe('Pracownik: zapytania i oferty naszej wypożyczalni', () => {
  onlyOnMock()

  test.beforeEach(({ page }) => acceptCookies(page))

  test('z panelu przechodzimy do ofert, lista ma zapytanie, cenę i stan', async ({ page }) => {
    await login(page, 'pracownik', { returnUrl: '/employee/rentals' })
    await page.getByRole('link', { name: 'Zapytania i oferty' }).click()

    await expect(page).toHaveURL(/\/employee\/offers$/)
    await expect(rows(page)).toHaveCount(20)
    const newest = rows(page).first()
    await expect(newest).toContainText('Toyota Corolla (2022)')
    await expect(newest).toContainText('OtherGroupBroker')
    await expect(newest).toContainText('Kierowca 24 lata, prawo jazdy 4 lata')
    await expect(newest).toContainText('Wygasła')
  })

  test('druga strona ma resztę ofert, a filtr wraca na pierwszą', async ({ page }) => {
    await login(page, 'pracownik', { returnUrl: '/employee/offers' })
    await page.getByRole('button', { name: 'Następna' }).click()
    await expect(rows(page)).toHaveCount(1)

    await page.getByRole('button', { name: 'Ważne' }).click()
    await expect(page.getByRole('heading', { name: 'Brak ofert' })).toBeVisible()
    await expect(page).toHaveURL(/\/employee\/offers\?state=Active$/)
  })

  test('wycena i wynajem klienta od razu widać w ofertach, z linkiem do wynajmu', async ({ page, browser }) => {
    const swiat = newWorld()
    await login(page, 'klient', { returnUrl: '/cars/our/1', swiat })
    await askForPriceFromProfile(page)
    await expect(offerFrom(page, 'Car Rentals')).toBeVisible()

    const office = await browser.newContext({ baseURL: new URL(page.url()).origin, locale: 'pl-PL' })
    const employee = await office.newPage()
    await acceptCookies(employee)
    await login(employee, 'pracownik', { returnUrl: '/employee/offers?state=Active', swiat })
    // Oferta prowadzącego na to samo auto nie jest nasza, więc jej tu nie ma
    await expect(rows(employee)).toHaveCount(1)
    await expect(rows(employee)).toContainText('OurBroker')

    await offerFrom(page, 'Car Rentals').getByRole('button', { name: /Wynajmij/ }).click()
    await page.getByRole('button', { name: 'Potwierdź wynajem' }).click()
    await expect(page).toHaveURL(/\/rentals\/[0-9a-f-]{36}$/)

    await employee.getByRole('button', { name: 'Wynajęte' }).click()
    await employee.getByRole('link', { name: 'Zobacz wynajem' }).click()
    await expect(employee).toHaveURL(/\/employee\/rentals\/[0-9a-f-]{36}$/)
    await expect(employee.getByText('Jan Kowalski')).toBeVisible()
    await office.close()
  })

  test('klient nie wchodzi na listę ofert', async ({ page }) => {
    await login(page, 'klient', { returnUrl: '/employee/offers' })

    await expect(page.getByRole('heading', { name: 'Brak dostępu' })).toBeVisible()
    expect((await page.request.get('/api/v1/employee/offers')).status()).toBe(403)
  })
})
