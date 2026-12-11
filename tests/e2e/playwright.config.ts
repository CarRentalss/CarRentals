import { defineConfig, devices } from '@playwright/test'

// Dwa tryby:
// 1. Bez E2E_BASE_URL: Playwright sam startuje mock-broker.mjs (zbudowany React + udawany Broker w pamięci).
//    Tak idzie w pipeline przy każdym PR, bez Azure i bez bazy.
// 2. Z E2E_BASE_URL: te same testy na prawdziwej aplikacji (React, Broker, Car Rental API, Azure SQL).
//    Tak idzie w pipeline po wdrożeniu na dev.
const baseURL = process.env.E2E_BASE_URL ?? 'http://127.0.0.1:4173'
const useMock = !process.env.E2E_BASE_URL

export default defineConfig({
  testDir: './specs',
  // Wycena pyta wypożyczalnie najdłużej 15 sekund, do tego zimny start App Service
  timeout: 60_000,
  expect: { timeout: 20_000 },
  fullyParallel: true,
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 1 : 0,
  reporter: [['list'], ['junit', { outputFile: 'results/junit.xml' }], ['html', { outputFolder: 'results/html', open: 'never' }]],
  use: {
    baseURL,
    locale: 'pl-PL',
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
  webServer: useMock
    ? {
        command: 'node mock-broker.mjs',
        url: 'http://127.0.0.1:4173/health',
        reuseExistingServer: !process.env.CI,
        timeout: 30_000,
      }
    : undefined,
})
