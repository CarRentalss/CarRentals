# Testy E2E (Playwright)

Testy klikają w prawdziwej przeglądarce (Chromium) po trzech funkcjach:

| Funkcja | Plik | Co sprawdza |
|---|---|---|
| Wyszukiwanie aut | `specs/wyszukiwanie.spec.ts` | strona główna, marki i modele z API, filtr po marce i roku, stronicowanie powyżej 5 wyników, komunikat przy braku wyników |
| Szczegóły auta i wycena | `specs/wycena.spec.ts` | przejście z listy na auto, wycena z ceną dzienną, ubezpieczeniem i ważnością, walidacja formularza, Wynajmij prowadzi do logowania |
| Dostęp i prywatność | `specs/dostep.spec.ts` | Moje wypożyczenia i panel pracownika tylko po zalogowaniu, API zwraca 401 bez sesji, baner ciasteczek, polityka prywatności, strona 404 |

## Dwa tryby

Na mocku (domyślnie, tak idzie przy każdym PR):

```bash
cd frontend && npm ci && npm run build
cd ../tests/e2e && npm ci
npx playwright install chromium   # tylko pierwszy raz
npm test
```

Playwright sam startuje `mock-broker.mjs`. To mały serwer, który podaje zbudowany React i odpowiada jak Broker dla niezalogowanego użytkownika (auta i ceny z seeda).

Na prawdziwej aplikacji (tak idzie w pipeline po wdrożeniu):

```bash
E2E_BASE_URL=https://app-carrentals-broker.azurewebsites.net npm test
```

W PowerShell: `$env:E2E_BASE_URL = "https://app-carrentals-broker.azurewebsites.net"; npm test`.

Raport HTML ze zrzutami ekranu z nieudanych testów jest w `results/html`.

## Czego tu nie ma

Wynajem, zwrot i panel pracownika wymagają logowania przez Entra ID. Hasła do kont testowych nie trzymamy w repo ani w pipeline, więc te ścieżki są pokryte testami integracyjnymi .NET (`tests/CarRental.Api.IntegrationTests/RentalFlowScenarioTests.cs`, `tests/Broker.Api.Tests`).
