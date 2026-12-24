import { expect, test } from '@playwright/test'
import { PNG, acceptCookies, askForPriceFromProfile, login, moveClock, newWorld, onlyOnMock, rentalOf } from './helpers'

// Cały proces z wymagań na dwóch przeglądarkach: klient wynajmuje i oddaje auto, pracownik potwierdza odbiór
test.describe('Pełny proces wynajmu i zwrotu', () => {
  onlyOnMock()

  test('klient wynajmuje i zgłasza zwrot, pracownik potwierdza, klient widzi zakończenie', async ({ page, browser }) => {
    const swiat = newWorld()
    await acceptCookies(page)
    await login(page, 'klient', { swiat, pusto: '1', returnUrl: '/cars/our/9' })
    const employeeContext = await browser.newContext({ baseURL: new URL(page.url()).origin, locale: 'pl-PL' })
    const employee = await employeeContext.newPage()
    await acceptCookies(employee)

    await test.step('klient: wycena i wniosek', async () => {
      await askForPriceFromProfile(page, 2)
      await page.getByRole('button', { name: 'Wynajmij: Car Rentals' }).click()
      await page.getByRole('button', { name: 'Potwierdź wynajem' }).click()
      await expect(page.getByText('Czeka na potwierdzenie')).toBeVisible()
    })

    await test.step('wypożyczalnia potwierdza w tle', async () => {
      await moveClock(page, 1)
      await expect(page.getByText('Wypożyczalnia potwierdziła wynajem.')).toBeVisible()
    })

    await test.step('klient: zgłoszenie zwrotu', async () => {
      await page.getByRole('link', { name: 'Przejdź do moich wypożyczeń' }).click()
      await page.getByRole('button', { name: 'Zgłoś zwrot: BMW Seria 3 2023' }).click()
      await expect(rentalOf(page, 'BMW Seria 3 2023')).toContainText('Zwrot zgłoszony')
    })

    await test.step('pracownik: potwierdzenie odbioru', async () => {
      await login(employee, 'pracownik', { swiat, returnUrl: '/employee/rentals?status=ReturnRequested' })
      await expect(employee.getByRole('row', { name: /BMW Seria 3/ })).toContainText('Jan Kowalski')
      await employee.getByRole('link', { name: 'Szczegóły' }).click()
      await employee.getByLabel('Notatka o stanie auta').fill('Auto bez uszkodzeń.')
      await employee.getByLabel('Zdjęcie albo PDF').setInputFiles({ name: 'auto.png', mimeType: 'image/png', buffer: PNG })
      await employee.getByRole('button', { name: 'Potwierdź zwrot' }).click()
      await expect(employee.getByText('Zwrot potwierdzony. Wypożyczenie jest zakończone.')).toBeVisible()
    })

    await test.step('klient: wypożyczenie jest zakończone', async () => {
      await page.reload()
      await expect(rentalOf(page, 'BMW Seria 3 2023')).toContainText('Zakończone')
    })
    await employeeContext.close()
  })
})
