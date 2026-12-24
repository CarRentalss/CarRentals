import { expect, test } from '@playwright/test'
import { acceptCookies } from './helpers'

// Funkcja 1: wyszukiwanie aut bez logowania (strona główna, filtry, stronicowanie)
test.describe('Wyszukiwanie aut', () => {
  test.beforeEach(async ({ page }) => {
    await acceptCookies(page)
  })

  test('strona główna tłumaczy, jak działa serwis, i ma menu', async ({ page }) => {
    await page.goto('/')

    await expect(page.getByRole('heading', { level: 1 })).toContainText('Porównaj oferty wynajmu aut')
    await expect(page.getByRole('heading', { name: 'Jak to działa' })).toBeVisible()
    await expect(page.getByRole('link', { name: 'Wyszukiwarka' })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Zaloguj' })).toBeVisible()
  })

  test('marki i modele przychodzą z API, a wybór marki zawęża wyniki', async ({ page }) => {
    await page.goto('/')

    const make = page.getByLabel('Marka')
    await expect(make.locator('option', { hasText: 'Toyota' })).toBeAttached()
    await make.selectOption('Toyota')
    await expect(page.getByLabel('Model').locator('option', { hasText: 'Corolla' })).toBeAttached()
    await page.getByRole('button', { name: 'Szukaj' }).click()

    await expect(page).toHaveURL(/\/cars\?make=Toyota/)
    const cards = page.locator('.car-card')
    await expect(cards.first()).toBeVisible()
    const titles = await cards.locator('.car-card__title').allTextContents()
    expect(titles.length).toBeGreaterThan(0)
    for (const title of titles) expect(title).toContain('Toyota')
  })

  test('wybór marki i modelu na stronie głównej pokazuje tylko ten model', async ({ page }) => {
    await page.goto('/')
    const model = page.getByLabel('Model')
    await expect(model).toBeDisabled()

    await page.getByLabel('Marka').selectOption('Toyota')
    await model.selectOption('Yaris')
    await page.getByRole('button', { name: 'Szukaj' }).click()

    await expect(page).toHaveURL(/\/cars\?make=Toyota&model=Yaris/)
    const titles = page.locator('.car-card__title')
    await expect(titles.first()).toBeVisible()
    for (const title of await titles.allTextContents()) expect(title).toBe('Toyota Yaris')
  })

  test('powyżej 5 wyników działa stronicowanie', async ({ page }) => {
    await page.goto('/cars')

    await expect(page.getByText(/Znaleziono aut: \d+/)).toBeVisible()
    const cards = page.locator('.car-card')
    await expect(cards).toHaveCount(5)
    const firstPage = await cards.locator('.car-card__title').allTextContents()

    const pagination = page.getByRole('navigation', { name: 'Stronicowanie' })
    await expect(pagination).toContainText(/Strona 1 z \d+/)
    await pagination.getByRole('button', { name: 'Następna' }).click()

    await expect(page).toHaveURL(/page=2/)
    await expect(pagination).toContainText(/Strona 2 z \d+/)
    await expect(cards.first()).toBeVisible()
    const secondPage = await cards.locator('.car-card__title').allTextContents()
    expect(secondPage).not.toEqual(firstPage)
  })

  test('filtr po roku pokazuje tylko auta z tego rocznika', async ({ page }) => {
    await page.goto('/cars')
    const filters = page.getByRole('form', { name: 'Filtry' })

    await filters.getByLabel('Rok produkcji').fill('2023')
    await filters.getByRole('button', { name: 'Filtruj' }).click()

    await expect(page).toHaveURL(/year=2023/)
    const cards = page.locator('.car-card')
    await expect(cards.first()).toBeVisible()
    const years = await cards.locator('dl.facts div:has(dt:text-is("Rok")) dd').allTextContents()
    expect(years.length).toBeGreaterThan(0)
    for (const year of years) expect(year.trim()).toBe('2023')
  })

  test('brak wyników daje czytelny komunikat i przycisk czyszczenia filtrów', async ({ page }) => {
    await page.goto('/cars?year=1991')

    await expect(page.getByRole('heading', { name: 'Brak wyników' })).toBeVisible()
    await page.getByRole('button', { name: 'Wyczyść filtry' }).click()

    await expect(page.locator('.car-card').first()).toBeVisible()
  })
})
