import { expect, test, type Page } from '@playwright/test'
import { acceptCookies } from './helpers'

async function expectNoHorizontalScroll(page: Page): Promise<void> {
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)
  expect(overflow).toBeLessThanOrEqual(0)
}

// Funkcja 10: responsywny układ na ekranie telefonu (bez logowania, więc idzie też na prawdziwej stronie)
test.describe('Wygląd na telefonie', () => {
  test.use({ viewport: { width: 375, height: 740 } })

  test.beforeEach(async ({ page }) => {
    await acceptCookies(page)
  })

  test('menu chowa się pod przyciskiem i prowadzi do wyszukiwarki', async ({ page }) => {
    await page.goto('/')
    const link = page.getByRole('link', { name: 'Wyszukiwarka' })
    await expect(link).toBeHidden()

    const toggle = page.getByRole('button', { name: 'Menu' })
    await toggle.click()
    await expect(toggle).toHaveAttribute('aria-expanded', 'true')
    await link.click()

    await expect(page).toHaveURL(/\/cars$/)
    await expect(link).toBeHidden()
  })

  test('strony mieszczą się w szerokości ekranu', async ({ page }) => {
    await page.goto('/')
    await expect(page.getByRole('heading', { name: 'Jak to działa' })).toBeVisible()
    await expectNoHorizontalScroll(page)

    await page.goto('/cars')
    await expect(page.locator('.car-card').first()).toBeVisible()
    await expectNoHorizontalScroll(page)

    await page.goto('/cars/our/1')
    await expect(page.getByRole('heading', { name: 'Sprawdź cenę' })).toBeVisible()
    await expectNoHorizontalScroll(page)
  })
})
