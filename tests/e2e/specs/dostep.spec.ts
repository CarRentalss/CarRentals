import { expect, test } from '@playwright/test'

// Funkcja 3: dostęp i prywatność (strony tylko po zalogowaniu, baner ciasteczek, polityka prywatności)
test.describe('Dostęp i prywatność', () => {
  test('Moje wypożyczenia wymagają logowania', async ({ page }) => {
    await page.goto('/rentals')

    await expect(page.getByRole('heading', { name: 'Wymagane logowanie' })).toBeVisible()
    await expect(page.getByRole('main').getByRole('button', { name: 'Zaloguj' })).toBeVisible()
  })

  test('panel pracownika nie jest dostępny bez logowania', async ({ page }) => {
    await page.goto('/employee/rentals')

    await expect(page.getByRole('heading', { name: 'Wymagane logowanie' })).toBeVisible()
  })

  test('API nie oddaje wynajmów ani panelu pracownika bez sesji', async ({ request }) => {
    const rentals = await request.get('/api/v1/rentals')
    const employee = await request.get('/api/v1/employee/rentals')

    expect(rentals.status()).toBe(401)
    expect(employee.status()).toBe(401)
  })

  test('baner o ciasteczkach znika po akceptacji i nie wraca po odświeżeniu', async ({ page }) => {
    await page.goto('/')
    const banner = page.getByRole('region', { name: 'Informacja o ciasteczkach' })
    await expect(banner).toBeVisible()

    await banner.getByRole('button', { name: 'Rozumiem' }).click()
    await expect(banner).toBeHidden()

    await page.reload()
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
    await expect(banner).toBeHidden()
  })

  test('ze stopki wchodzimy na politykę prywatności', async ({ page }) => {
    await page.goto('/')

    await page.getByRole('contentinfo').getByRole('link', { name: 'Polityka prywatności i ciasteczka' }).click()

    await expect(page).toHaveURL(/\/privacy$/)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Polityka prywatności i ciasteczka')
    await expect(page.getByRole('heading', { name: 'Jakich ciasteczek używamy' })).toBeVisible()
  })

  test('nieznany adres pokazuje stronę 404 aplikacji', async ({ page }) => {
    await page.goto('/nie-ma-takiej-strony')

    await expect(page.getByRole('heading', { name: 'Nie ma takiej strony' })).toBeVisible()
  })
})
