import { expect, test } from '@playwright/test'
import { acceptCookies, login, onlyOnMock } from './helpers'

// Funkcja 9: kto co może po zalogowaniu
test.describe('Role po zalogowaniu', () => {
  onlyOnMock()

  test.beforeEach(async ({ page }) => {
    await acceptCookies(page)
  })

  test('klient nie wchodzi do panelu pracownika ani przez menu, ani z adresu', async ({ page }) => {
    await login(page, 'klient')
    await expect(page.getByRole('link', { name: 'Moje wypożyczenia' })).toBeVisible()
    await expect(page.getByRole('link', { name: 'Panel pracownika' })).toHaveCount(0)

    for (const path of ['/employee/rentals', '/employee/rentals/00000000-0000-4000-8000-000000000000']) {
      await page.goto(path)
      await expect(page.getByRole('heading', { name: 'Brak dostępu' })).toBeVisible()
      await expect(page.getByRole('table')).toHaveCount(0)
    }
  })

  test('pracownik widzi w menu panel i ma też funkcje klienta', async ({ page }) => {
    await login(page, 'pracownik')

    for (const name of ['Wyszukiwarka', 'Moje wypożyczenia', 'Profil', 'Panel pracownika'])
      await expect(page.getByRole('navigation').getByRole('link', { name })).toBeVisible()
    await expect(page.getByText('Anna Nowak')).toBeVisible()
  })
})
