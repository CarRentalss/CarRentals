import { expect, test } from '@playwright/test'
import { acceptCookies, inDays, login, onlyOnMock } from './helpers'

// Funkcja 6: profil klienta (wiek, staż, miasto) i dane z profilu w wycenie
test.describe('Klient: profil', () => {
  onlyOnMock()

  test.beforeEach(async ({ page }) => {
    await acceptCookies(page)
  })

  test('pierwsze logowanie: dane z konta są wpisane, a strona mówi, czego brakuje', async ({ page }) => {
    await login(page, 'klient', { profil: 'pusty' })
    await expect(page.getByTitle('Profil niekompletny')).toBeVisible()
    await page.getByRole('link', { name: 'Profil' }).click()

    const form = page.getByRole('form', { name: 'Dane profilu' })
    await expect(form.getByLabel('Imię')).toHaveValue('Jan')
    await expect(form.getByLabel('Nazwisko')).toHaveValue('Kowalski')
    await expect(form.getByLabel('Email')).toHaveValue('jan.kowalski@example.com')
    await expect(
      page.getByText('Uzupełnij brakujące dane: data urodzenia, data uzyskania prawa jazdy, lokalizacja.'),
    ).toBeVisible()
  })

  test('uzupełniony profil zapisuje się i wypełnia formularz wyceny', async ({ page }) => {
    await login(page, 'klient', { profil: 'pusty', returnUrl: '/profile' })
    const form = page.getByRole('form', { name: 'Dane profilu' })
    await form.getByLabel('Data urodzenia').fill('1990-01-01')
    await form.getByLabel('Data uzyskania prawa jazdy').fill('2010-01-01')
    await form.getByLabel('Lokalizacja (miasto)').fill('Kraków')
    await form.getByRole('button', { name: 'Zapisz' }).click()

    await expect(page.getByText('Zapisano zmiany w profilu.')).toBeVisible()
    await expect(page.getByText('Profil jest kompletny.')).toBeVisible()
    await expect(page.getByTitle('Profil niekompletny')).toHaveCount(0)
    const age = /Wiek: (\d+) lat/.exec(await form.innerText())?.[1]
    const licenseYears = /Staż: (\d+) lat/.exec(await form.innerText())?.[1]
    expect(age).toBeTruthy()
    expect(licenseYears).toBeTruthy()

    await page.reload()
    await expect(form.getByLabel('Data urodzenia')).toHaveValue('1990-01-01')

    await page.goto('/cars/our/4')
    const quote = page.getByRole('form', { name: 'Formularz wyceny' })
    await expect(quote.getByLabel('Wiek kierowcy')).toHaveValue(age!)
    await expect(quote.getByLabel('Staż prawa jazdy (lata)')).toHaveValue(licenseYears!)
    await expect(quote.getByLabel('Miasto odbioru')).toHaveValue('Kraków')
  })

  test('błąd z serwera (kierowca poniżej 18 lat) widać przy polu, a zmiana się nie zapisuje', async ({ page }) => {
    await login(page, 'klient', { returnUrl: '/profile' })
    const form = page.getByRole('form', { name: 'Dane profilu' })
    await form.getByLabel('Data urodzenia').fill(inDays(-365 * 17))
    await form.getByRole('button', { name: 'Zapisz' }).click()

    await expect(form.locator('.field__error')).toHaveText('Kierowca musi mieć co najmniej 18 lat.')
    await expect(page.getByText('Zapisano zmiany w profilu.')).toHaveCount(0)
  })

  test('puste pola wyceny Broker uzupełnia z profilu', async ({ page }) => {
    await login(page, 'klient', { returnUrl: '/cars/our/1' })
    const form = page.getByRole('form', { name: 'Formularz wyceny' })
    await form.getByLabel('Wiek kierowcy').fill('')
    await form.getByLabel('Staż prawa jazdy (lata)').fill('')
    await form.getByLabel('Miasto odbioru').fill('')
    await form.getByLabel('Od', { exact: true }).fill(inDays(60))
    await form.getByLabel('Do', { exact: true }).fill(inDays(63))
    await form.getByRole('button', { name: 'Sprawdź ceny' }).click()

    await expect(page.locator('.offer').first()).toBeVisible()
  })

  test('bez danych w profilu i w formularzu wycena mówi, co podać', async ({ page }) => {
    await login(page, 'klient', { profil: 'pusty', returnUrl: '/cars/our/1' })
    await page.getByRole('button', { name: 'Sprawdź ceny' }).click()

    await expect(page.getByRole('form', { name: 'Formularz wyceny' }).getByRole('alert')).toHaveText(
      'Podaj wiek kierowcy albo uzupełnij profil.',
    )
    await expect(page.getByRole('link', { name: 'Uzupełnij profil' })).toBeVisible()
  })
})
