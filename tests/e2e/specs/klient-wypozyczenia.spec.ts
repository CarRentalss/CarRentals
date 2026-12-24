import { expect, test } from '@playwright/test'
import { acceptCookies, login, onlyOnMock, rentalOf } from './helpers'

// Funkcja 5: Moje wypożyczenia, zwrot auta i wylogowanie
test.describe('Klient: moje wypożyczenia', () => {
  onlyOnMock()

  test.beforeEach(async ({ page }) => {
    await acceptCookies(page)
  })

  test('lista ma bieżące i historyczne wypożyczenia ze wszystkich firm, od najnowszego', async ({ page }) => {
    await login(page, 'klient')
    await page.getByRole('link', { name: 'Moje wypożyczenia' }).click()

    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Moje wypożyczenia')
    await expect(page.locator('.rent-item__car')).toHaveText([
      'Toyota Corolla 2022',
      'Skoda Octavia 2021',
      'Volkswagen Golf 2023',
      'Renault Clio 2022',
      'Kia Sportage 2023',
    ])

    const active = rentalOf(page, 'Toyota Corolla 2022')
    await expect(active).toContainText('Potwierdzone')
    await expect(active).toContainText('Car Rentals')
    await expect(active).toContainText('720,00 zł')
    await expect(rentalOf(page, 'Skoda Octavia 2021')).toContainText('Zwrot zgłoszony')
    await expect(rentalOf(page, 'Volkswagen Golf 2023')).toContainText('Zakończone')
    await expect(rentalOf(page, 'Volkswagen Golf 2023')).toContainText('Wypożyczalnia prowadzącego')
    await expect(rentalOf(page, 'Kia Sportage 2023')).toContainText('Zakończone')
    await expect(rentalOf(page, 'Renault Clio 2022')).toContainText('Samochód jest już wynajęty w tym terminie.')
  })

  test('zwrot można zgłosić tylko dla aktywnego wypożyczenia i zmienia on status', async ({ page }) => {
    await login(page, 'klient', { returnUrl: '/rentals' })
    await expect(page.getByRole('button', { name: /^Zgłoś zwrot/ })).toHaveCount(1)

    await page.getByRole('button', { name: 'Zgłoś zwrot: Toyota Corolla 2022' }).click()

    await expect(page.getByRole('status')).toContainText('Zgłosiliśmy zwrot: Toyota Corolla 2022.')
    await expect(rentalOf(page, 'Toyota Corolla 2022')).toContainText('Zwrot zgłoszony')

    // Auto wraca po pierwszym z czterech dni, więc klient płaci za jeden dzień
    await expect(page.getByRole('status')).toContainText('Płacisz tylko za faktyczne dni: 180,00 zł zamiast 720,00 zł.')
    await expect(rentalOf(page, 'Toyota Corolla 2022')).toContainText('180,00 zł')
    await expect(page.getByRole('button', { name: /^Zgłoś zwrot/ })).toHaveCount(0)

    // Status jest zapisany na serwerze, a nie tylko na ekranie
    await page.reload()
    await expect(rentalOf(page, 'Toyota Corolla 2022')).toContainText('Zwrot zgłoszony')
    await expect(rentalOf(page, 'Toyota Corolla 2022')).toContainText('180,00 zł')
  })

  test('szczegóły wypożyczenia pokazują wypożyczalnię, termin, kwotę i numer', async ({ page }) => {
    await login(page, 'klient', { returnUrl: '/rentals' })
    await rentalOf(page, 'Skoda Octavia 2021').getByRole('link', { name: 'Szczegóły' }).click()

    await expect(page.getByRole('heading', { name: 'Status wypożyczenia' })).toBeVisible()
    await expect(page.getByRole('heading', { name: 'Skoda Octavia 2021' })).toBeVisible()
    await expect(page.getByRole('main')).toContainText('Zwrot zgłoszony')
    await expect(page.getByRole('main')).toContainText('950,00 zł')
    await expect(page.getByRole('main')).toContainText(/\d{2}\.\d{2}\.\d{4} – \d{2}\.\d{2}\.\d{4}/)
    await expect(page.locator('dt:text-is("Numer u wypożyczalni") + dd')).toHaveText(/^[0-9a-f-]{36}$/)
  })

  test('zwrot można zgłosić na stronie szczegółów wypożyczenia', async ({ page }) => {
    await login(page, 'klient', { returnUrl: '/rentals' })
    await rentalOf(page, 'Toyota Corolla 2022').getByRole('link', { name: 'Szczegóły' }).click()
    await expect(page.getByRole('heading', { name: 'Toyota Corolla 2022' })).toBeVisible()

    await page.getByRole('button', { name: 'Zgłoś zwrot' }).click()

    await expect(page.getByText('Zgłosiliśmy zwrot: Toyota Corolla 2022.')).toBeVisible()
    await expect(page.getByText('Zwrot zgłoszony', { exact: true })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Zgłoś zwrot' })).toHaveCount(0)
  })

  test('cudze albo nieistniejące wypożyczenie daje komunikat, a nie dane', async ({ page }) => {
    await login(page, 'klient', { returnUrl: '/rentals/00000000-0000-4000-8000-000000000000' })

    await expect(page.getByRole('alert')).toContainText('Nie znaleziono wypożyczenia.')
  })

  test('klient bez wypożyczeń widzi zachętę do wyszukania auta', async ({ page }) => {
    await login(page, 'klient', { returnUrl: '/rentals', pusto: '1' })

    await expect(page.getByRole('heading', { name: 'Nie masz jeszcze wypożyczeń' })).toBeVisible()
    await page.getByRole('link', { name: 'Znajdź auto' }).click()
    await expect(page).toHaveURL(/\/cars$/)
  })

  test('po wygaśnięciu sesji strona prosi o ponowne logowanie', async ({ page, context }) => {
    await login(page, 'klient')
    await expect(page.getByRole('link', { name: 'Moje wypożyczenia' })).toBeVisible()

    await context.clearCookies()
    await page.getByRole('link', { name: 'Moje wypożyczenia' }).click()
    await page.getByRole('button', { name: 'Zaloguj się ponownie' }).click()

    await expect(page).toHaveURL(/\/api\/v1\/auth\/login\?returnUrl=%2Frentals/)
  })

  test('po wygaśnięciu sesji komunikat jest po polsku', async ({ page, context }) => {
    await login(page, 'klient')
    await expect(page.getByRole('link', { name: 'Moje wypożyczenia' })).toBeVisible()

    await context.clearCookies()
    await page.getByRole('link', { name: 'Moje wypożyczenia' }).click()

    await expect(page.getByRole('alert')).toContainText('Musisz się zalogować.')
  })

  test('wylogowanie zamyka dostęp do wypożyczeń w przeglądarce i w API', async ({ page }) => {
    await login(page, 'klient', { returnUrl: '/rentals' })
    await expect(page.getByRole('list', { name: 'Lista wypożyczeń' })).toBeVisible()

    await page.getByRole('button', { name: 'Wyloguj' }).click()

    await expect(page.getByRole('heading', { name: 'Wymagane logowanie' })).toBeVisible()
    await expect(page.getByRole('navigation').getByRole('button', { name: 'Zaloguj' })).toBeVisible()
    await expect(page.getByRole('link', { name: 'Moje wypożyczenia' })).toHaveCount(0)
    expect((await page.request.get('/api/v1/rentals')).status()).toBe(401)
  })
})
