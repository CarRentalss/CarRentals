import { expect, test } from '@playwright/test'
import { acceptCookies, askForPriceFromProfile, login, moveClock, offerFrom, onlyOnMock, rentalOf } from './helpers'

// Funkcja 4: porównanie ofert i wynajem auta przez zalogowanego klienta
test.describe('Klient: oferty i wynajem', () => {
  onlyOnMock()

  test.beforeEach(async ({ page }) => {
    await acceptCookies(page)
  })

  test('po kliknięciu Wynajmij i zalogowaniu wracamy na to samo auto', async ({ page }) => {
    await page.goto('/cars/our/2')
    const form = page.getByRole('form', { name: 'Formularz wyceny' })
    await form.getByLabel('Wiek kierowcy').fill('30')
    await form.getByLabel('Staż prawa jazdy (lata)').fill('8')
    await form.getByRole('button', { name: 'Sprawdź ceny' }).click()
    await page.getByRole('button', { name: 'Wynajmij: Car Rentals' }).click()

    // W mocku zamiast strony Microsoft jest zaślepka z wyborem konta
    await page.getByRole('link', { name: 'Zaloguj jako klient' }).click()

    await expect(page).toHaveURL(/\/cars\/our\/2$/)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Toyota Yaris')
    await expect(page.getByText('Jan Kowalski')).toBeVisible()
    await expect(page.getByRole('button', { name: 'Wyloguj' })).toBeVisible()
  })

  test('wycena zbiera oferty kilku wypożyczalni i sortuje je od najtańszej', async ({ page }) => {
    await login(page, 'klient', { returnUrl: '/cars/our/1' })
    await askForPriceFromProfile(page)

    await expect(page.locator('.offer__provider')).toHaveText(['Wypożyczalnia prowadzącego', 'Car Rentals'])
    await expect(page.locator('.offer__total')).toHaveText(['510,00 zł', '540,00 zł'])
    await expect(offerFrom(page, 'Car Rentals')).toContainText('150,00 zł')
    await expect(offerFrom(page, 'Car Rentals')).toContainText('30,00 zł')
  })

  test('w trakcie wyceny widać wskaźnik oczekiwania', async ({ page }) => {
    let answer = () => {}
    const waiting = new Promise<void>((resolve) => (answer = resolve))
    await page.route('**/api/v1/offers', async (route) => {
      await waiting
      await route.continue()
    })
    await login(page, 'klient', { returnUrl: '/cars/our/1' })
    await askForPriceFromProfile(page)

    await expect(page.getByRole('status').filter({ hasText: 'to trwa najwyżej 15 sekund' })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Szukamy ofert…' })).toBeDisabled()

    answer()
    await expect(page.locator('.offer').first()).toBeVisible()
    await expect(page.getByText('to trwa najwyżej 15 sekund')).toBeHidden()
  })

  test('wypożyczalnia, która nie odpowiedziała w 15 s, jest pominięta, a reszta ofert zostaje', async ({ page }) => {
    await login(page, 'klient', { returnUrl: '/cars/our/1', prowadzacy: 'timeout' })
    await askForPriceFromProfile(page)

    await expect(page.locator('.offer__provider')).toHaveText(['Car Rentals'])
    await expect(page.getByText('Pominięte wypożyczalnie:')).toBeVisible()
    await expect(page.getByText('Wypożyczalnia prowadzącego: Brak odpowiedzi w ciągu 15 s.')).toBeVisible()
  })

  test('brak ofert daje czytelny komunikat z powodem', async ({ page }) => {
    await login(page, 'klient', { returnUrl: '/cars/our/3' })
    await page.getByLabel('Miasto odbioru').fill('Gdańsk')
    await askForPriceFromProfile(page)

    await expect(page.getByRole('heading', { name: 'Brak ofert' })).toBeVisible()
    await expect(page.getByText('Ten samochód można odebrać tylko w lokalizacji: Warszawa.')).toBeVisible()
  })

  test('wynajem do końca: dane z profilu, status Pending, potwierdzenie bez odświeżania strony', async ({ page }) => {
    await login(page, 'klient', { returnUrl: '/cars/our/1' })
    await askForPriceFromProfile(page)
    await page.getByRole('button', { name: 'Wynajmij: Car Rentals' }).click()

    const form = page.getByRole('form', { name: 'Dane kierowcy do wynajmu' })
    await expect(form.getByLabel('Imię')).toHaveValue('Jan')
    await expect(form.getByLabel('Nazwisko')).toHaveValue('Kowalski')
    await expect(form.getByLabel('Email')).toHaveValue('jan.kowalski@example.com')
    await expect(form).toContainText('540,00 zł')

    // Dane z profilu można zmienić przed wysłaniem
    await form.getByLabel('Imię').fill('Janusz')
    const sent = page.waitForRequest((r) => r.method() === 'POST' && r.url().endsWith('/api/v1/rentals'))
    await form.getByRole('button', { name: 'Potwierdź wynajem' }).click()
    expect((await sent).postDataJSON()).toEqual({
      quoteId: expect.any(String),
      firstName: 'Janusz',
      lastName: 'Kowalski',
      email: 'jan.kowalski@example.com',
    })

    await expect(page).toHaveURL(/\/rentals\/[0-9a-f-]{36}$/)
    await expect(page.getByRole('heading', { name: 'Toyota Corolla 2022' })).toBeVisible()
    await expect(page.getByText('Czeka na potwierdzenie')).toBeVisible()
    await expect(page.getByText('Wypożyczalnia sprawdza wniosek.')).toBeVisible()

    // Proces w tle potwierdza po około 10 s, strona pyta o status co 3 s
    await moveClock(page, 1)
    await expect(page.getByText('Wypożyczalnia potwierdziła wynajem.')).toBeVisible()
    await expect(page.getByText('Potwierdzone', { exact: true })).toBeVisible()

    await page.getByRole('link', { name: 'Przejdź do moich wypożyczeń' }).click()
    await expect(page.getByRole('list', { name: 'Lista wypożyczeń' }).getByRole('heading').first()).toHaveText('Toyota Corolla 2022')
  })

  test('odrzucony wniosek pokazuje powód', async ({ page }) => {
    await login(page, 'klient', { returnUrl: '/cars/our/1', wniosek: 'odrzuc' })
    await askForPriceFromProfile(page)
    await page.getByRole('button', { name: 'Wynajmij: Car Rentals' }).click()
    await page.getByRole('button', { name: 'Potwierdź wynajem' }).click()
    await expect(page.getByText('Czeka na potwierdzenie')).toBeVisible()

    await moveClock(page, 1)

    await expect(page.getByText('Wypożyczalnia odrzuciła wniosek.')).toContainText(
      'Powód: Samochód jest już wynajęty w tym terminie.',
    )
  })

  test('wynajem u innej wypożyczalni jest na tej samej liście i też można go oddać', async ({ page }) => {
    await login(page, 'klient', { returnUrl: '/cars/our/1', pusto: '1' })
    await askForPriceFromProfile(page)
    await page.getByRole('button', { name: 'Wynajmij: Wypożyczalnia prowadzącego' }).click()
    await page.getByRole('button', { name: 'Potwierdź wynajem' }).click()
    await expect(page).toHaveURL(/\/rentals\/[0-9a-f-]{36}$/)
    await moveClock(page, 1)

    await page.goto('/rentals')

    const rental = rentalOf(page, 'Toyota Corolla 2021')
    await expect(rental).toContainText('Wypożyczalnia prowadzącego')
    await expect(rental).toContainText('Potwierdzone')

    // U prowadzącego zwrot kończy wynajem od razu, bez odbioru przez pracownika
    await page.getByRole('button', { name: 'Zgłoś zwrot: Toyota Corolla 2021' }).click()
    await expect(rental).toContainText('Zakończone')
  })

  test('formularz wynajmu wymaga imienia, nazwiska i poprawnego emaila', async ({ page }) => {
    await login(page, 'klient', { returnUrl: '/cars/our/1' })
    await askForPriceFromProfile(page)
    await page.getByRole('button', { name: 'Wynajmij: Car Rentals' }).click()

    const form = page.getByRole('form', { name: 'Dane kierowcy do wynajmu' })
    await form.getByLabel('Imię').fill('')
    await form.getByLabel('Nazwisko').fill('')
    await form.getByLabel('Email').fill('to nie jest email')
    await form.getByRole('button', { name: 'Potwierdź wynajem' }).click()

    await expect(form.getByText('Podaj imię.')).toBeVisible()
    await expect(form.getByText('Podaj nazwisko.')).toBeVisible()
    await expect(form.getByText('Podaj poprawny email.')).toBeVisible()
    await expect(page).toHaveURL(/\/cars\/our\/1$/)
  })

  test('po 10 minutach oferta wygasa i trzeba sprawdzić cenę jeszcze raz', async ({ page }) => {
    await login(page, 'klient', { returnUrl: '/cars/our/1' })
    await askForPriceFromProfile(page)
    await page.getByRole('button', { name: 'Wynajmij: Car Rentals' }).click()
    await moveClock(page, 11)
    await page.getByRole('button', { name: 'Potwierdź wynajem' }).click()

    await expect(page.getByText('Oferta wygasła. Sprawdź cenę jeszcze raz.')).toBeVisible()

    // Nowa wycena daje nową ofertę i wynajem przechodzi
    await page.getByRole('button', { name: 'Sprawdź ceny' }).click()
    await page.getByRole('button', { name: 'Wynajmij: Car Rentals' }).click()
    await page.getByRole('button', { name: 'Potwierdź wynajem' }).click()
    await expect(page).toHaveURL(/\/rentals\/[0-9a-f-]{36}$/)
  })
})
