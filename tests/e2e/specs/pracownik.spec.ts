import { readFile } from 'node:fs/promises'
import { expect, test, type Page } from '@playwright/test'
import { PNG, acceptCookies, login, onlyOnMock } from './helpers'

const rows = (page: Page) => page.getByRole('row').filter({ has: page.getByRole('link', { name: 'Szczegóły' }) })
const row = (page: Page, car: string) => rows(page).filter({ hasText: car })

async function openDetails(page: Page, car: string): Promise<void> {
  await row(page, car).getByRole('link', { name: 'Szczegóły' }).click()
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(`Wypożyczenie: ${car}`)
}

// Funkcja 8: panel pracownika naszej wypożyczalni (lista, filtry, szczegóły, przyjęcie zwrotu)
test.describe('Pracownik: panel wypożyczeń', () => {
  onlyOnMock()

  test.beforeEach(async ({ page }) => {
    await acceptCookies(page)
    await login(page, 'pracownik')
    await page.getByRole('link', { name: 'Panel pracownika' }).click()
    await expect(rows(page).first()).toBeVisible()
  })

  test('lista pokazuje auto, klienta, termin, status i kwotę', async ({ page }) => {
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Panel pracownika')

    const rental = row(page, 'BMW Seria 3 (2023)')
    await expect(rental).toContainText('Ewa Zielińska')
    await expect(rental).toContainText('ewa.zielinska@example.com')
    await expect(rental).toContainText(/\d{2}\.\d{2}\.\d{4} – \d{2}\.\d{2}\.\d{4}/)
    await expect(rental).toContainText('Do odbioru')
    await expect(rental).toContainText('1520,00 zł')
    await expect(row(page, 'Opel Corsa (2021)')).toContainText('Oczekuje na potwierdzenie')
  })

  test('wynajmów innych firm nie widać', async ({ page }) => {
    // Jan ma też wynajem Volkswagena Golfa u prowadzącego, u nas są tylko nasze auta
    await expect(rows(page)).toHaveCount(6)
    await expect(row(page, 'Volkswagen Golf')).toHaveCount(0)
  })

  test('filtry pokazują tylko wypożyczenia z wybranym statusem', async ({ page }) => {
    const filters = page.getByRole('group', { name: 'Filtr statusu' })
    await expect(filters.getByRole('button', { name: 'Wszystkie' })).toHaveAttribute('aria-pressed', 'true')

    await filters.getByRole('button', { name: 'Do odbioru' }).click()
    await expect(page).toHaveURL(/status=ReturnRequested/)
    await expect(filters.getByRole('button', { name: 'Do odbioru' })).toHaveAttribute('aria-pressed', 'true')
    await expect(rows(page).locator('.status')).toHaveText(['Do odbioru', 'Do odbioru'])

    await filters.getByRole('button', { name: 'Aktywne' }).click()
    await expect(rows(page).locator('.status')).toHaveText(['Aktywne'])
    await expect(rows(page)).toContainText('Toyota Corolla (2022)')

    await filters.getByRole('button', { name: 'Zakończone' }).click()
    await expect(rows(page).locator('.status')).toHaveText(['Zakończone'])

    await filters.getByRole('button', { name: 'Wszystkie' }).click()
    await expect(rows(page)).toHaveCount(6)
  })

  test('szczegóły mają dane klienta, termin, miejsce i brokera', async ({ page }) => {
    await openDetails(page, 'BMW Seria 3 (2023)')

    const main = page.getByRole('main')
    await expect(main).toContainText('Ewa Zielińska (ewa.zielinska@example.com)')
    await expect(main).toContainText('Warszawa')
    await expect(main).toContainText('OtherGroupBroker')
    await expect(main).toContainText('1520,00 zł')
    await expect(page.locator('dt:text-is("Cena z oferty") + dd')).toContainText('1900,00 zł')
    await expect(page.locator('dt:text-is("Zgłoszenie zwrotu") + dd')).toContainText(/\d{2}:\d{2}/)
  })

  test('potwierdzenie zwrotu z notatką i zdjęciem kończy wypożyczenie', async ({ page }) => {
    await openDetails(page, 'BMW Seria 3 (2023)')

    const form = page.getByRole('form', { name: 'Potwierdzenie zwrotu' })
    await form.getByLabel('Notatka o stanie auta').fill('Rysa na tylnym zderzaku, bak pełny.')
    await form.getByLabel('Zdjęcie albo PDF').setInputFiles({ name: 'zderzak.png', mimeType: 'image/png', buffer: PNG })
    await form.getByRole('button', { name: 'Potwierdź zwrot' }).click()

    await expect(page.getByText('Zwrot potwierdzony. Wypożyczenie jest zakończone.')).toBeVisible()
    const main = page.getByRole('main')
    await expect(main).toContainText('Rysa na tylnym zderzaku, bak pełny.')
    await expect(main).toContainText('przez Anna Nowak')
    await expect(form).toHaveCount(0)

    // Zapisany plik jest taki sam jak wysłany
    const download = page.waitForEvent('download')
    await page.getByRole('link', { name: 'Pobierz załącznik' }).click()
    const file = await download
    expect(file.suggestedFilename()).toBe('zderzak.png')
    expect(PNG.equals(await readFile(await file.path()))).toBe(true)

    await page.getByRole('link', { name: 'Wróć do listy' }).click()
    await page.getByRole('button', { name: 'Zakończone' }).click()
    await expect(row(page, 'BMW Seria 3 (2023)')).toBeVisible()
    await page.getByRole('button', { name: 'Do odbioru' }).click()
    await expect(rows(page)).toHaveCount(1)
    await expect(row(page, 'BMW Seria 3 (2023)')).toHaveCount(0)
  })

  test('zwrot można potwierdzić też plikiem PDF', async ({ page }) => {
    await openDetails(page, 'Skoda Octavia (2021)')
    await page.getByLabel('Notatka o stanie auta').fill('Bez uwag.')
    await page
      .getByLabel('Zdjęcie albo PDF')
      .setInputFiles({ name: 'protokol.pdf', mimeType: 'application/pdf', buffer: Buffer.from('%PDF-1.4\n%%EOF\n') })
    await page.getByRole('button', { name: 'Potwierdź zwrot' }).click()

    await expect(page.getByText('Zwrot potwierdzony. Wypożyczenie jest zakończone.')).toBeVisible()
  })

  test('formularz zwrotu wymaga notatki i dozwolonego pliku', async ({ page }) => {
    await openDetails(page, 'BMW Seria 3 (2023)')
    const form = page.getByRole('form', { name: 'Potwierdzenie zwrotu' })
    await form.getByRole('button', { name: 'Potwierdź zwrot' }).click()

    await expect(form.getByText('Notatka musi mieć od 3 do 1000 znaków.')).toBeVisible()
    await expect(form.getByText('Dodaj zdjęcie (jpg, png) albo PDF.')).toBeVisible()

    await form.getByLabel('Notatka o stanie auta').fill('Bez uwag.')
    await form
      .getByLabel('Zdjęcie albo PDF')
      .setInputFiles({ name: 'notatki.txt', mimeType: 'text/plain', buffer: Buffer.from('tekst') })
    await form.getByRole('button', { name: 'Potwierdź zwrot' }).click()
    await expect(form.getByText('Dozwolone są tylko pliki jpg, png i pdf.')).toBeVisible()
  })

  test('plik tylko udający zdjęcie jest odrzucony, a zwrot dalej czeka', async ({ page }) => {
    await openDetails(page, 'BMW Seria 3 (2023)')
    const form = page.getByRole('form', { name: 'Potwierdzenie zwrotu' })
    await form.getByLabel('Notatka o stanie auta').fill('Bez uwag.')
    await form
      .getByLabel('Zdjęcie albo PDF')
      .setInputFiles({ name: 'zdjecie.jpg', mimeType: 'image/jpeg', buffer: Buffer.from('to nie jest zdjęcie') })
    await form.getByRole('button', { name: 'Potwierdź zwrot' }).click()

    await expect(form.getByRole('alert')).toContainText('Zawartość pliku nie zgadza się z jego rozszerzeniem.')
    await page.reload()
    await expect(page.locator('.status--ReturnRequested')).toBeVisible()
  })

  test('aktywnego wypożyczenia bez zgłoszonego zwrotu nie da się zakończyć', async ({ page }) => {
    await openDetails(page, 'Toyota Corolla (2022)')

    await expect(page.getByText('Zwrot można potwierdzić, gdy klient go zgłosi')).toBeVisible()
    await expect(page.getByRole('form', { name: 'Potwierdzenie zwrotu' })).toHaveCount(0)
  })

  test('zakończone wypożyczenie pokazuje notatkę, kto odebrał auto, i załącznik', async ({ page }) => {
    await openDetails(page, 'Kia Sportage (2023)')

    await expect(page.getByRole('main')).toContainText('Auto czyste, bez nowych rys.')
    await expect(page.locator('dt:text-is("Zwrot potwierdzony") + dd')).toContainText('przez Anna Nowak')
    await expect(page.getByRole('link', { name: 'Pobierz załącznik' })).toBeVisible()
  })

  test('nieznany numer wypożyczenia daje komunikat', async ({ page }) => {
    await page.goto('/employee/rentals/00000000-0000-4000-8000-000000000000')

    await expect(page.getByRole('alert')).toContainText('Nie znaleziono wynajmu.')
  })
})
