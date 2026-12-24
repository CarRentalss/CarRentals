# Testy E2E (Playwright)

Testy klikają w prawdziwej przeglądarce (Chromium). Lista wszystkich funkcji projektu i testów, które je pokrywają, jest w [docs/testowanie.md](../../docs/testowanie.md).

| Funkcja | Plik | Co sprawdza | Na żywo |
|---|---|---|---|
| Wyszukiwanie aut | `specs/wyszukiwanie.spec.ts` | strona główna, marki i modele z API, filtr po marce i roku, stronicowanie powyżej 5 wyników, komunikat przy braku wyników | tak |
| Szczegóły auta i wycena | `specs/wycena.spec.ts` | przejście z listy na auto, wycena z ceną dzienną, ubezpieczeniem i ważnością, walidacja formularza, Wynajmij prowadzi do logowania | tak |
| Dostęp i prywatność | `specs/dostep.spec.ts` | Moje wypożyczenia i panel pracownika tylko po zalogowaniu, API zwraca 401 bez sesji, baner ciasteczek, polityka prywatności, strona 404 | tak |
| Wygląd na telefonie | `specs/telefon.spec.ts` | menu pod przyciskiem, strony mieszczą się w szerokości ekranu | tak |
| Oferty i wynajem | `specs/klient-wynajem.spec.ts` | oferty kilku firm, pominięta firma, dane z profilu, Pending i potwierdzenie, odrzucenie, wygasła oferta | nie |
| Moje wypożyczenia | `specs/klient-wypozyczenia.spec.ts` | bieżące i stare wynajmy, zwrot, szczegóły, koniec sesji, wylogowanie | nie |
| Profil | `specs/klient-profil.spec.ts` | brakujące dane, zapis, błędy, dane z profilu w wycenie | nie |
| Link z maila | `specs/klient-link-z-maila.spec.ts` | te same oferty bez logowania, wynajem z linku, wygaśnięcie po 10 minutach | nie |
| Panel pracownika | `specs/pracownik.spec.ts` | lista, filtry, szczegóły, potwierdzenie zwrotu z notatką i plikiem, pobranie załącznika | nie |
| Role | `specs/role.spec.ts` | klient nie wchodzi do panelu pracownika | nie |
| Cały proces | `specs/pelny-proces.spec.ts` | klient wynajmuje i zgłasza zwrot, pracownik potwierdza, klient widzi zakończenie | nie |

## Dwa tryby

Na mocku (domyślnie, tak idzie przy każdym PR):

```bash
cd frontend && npm ci && npm run build
cd ../tests/e2e && npm ci
npx playwright install chromium   # tylko pierwszy raz
npm test
```

Playwright sam startuje `mock-broker.mjs`. To mały serwer, który podaje zbudowany React i odpowiada jak Broker (auta i ceny z seeda, druga wypożyczalnia udaje API prowadzącego). Reguły i komunikaty są przepisane z Brokera do `mock-state.mjs`, więc po zmianie w Brokerze trzeba je tam poprawić.

Na prawdziwej aplikacji (tak idzie w pipeline po wdrożeniu):

```bash
E2E_BASE_URL=https://app-carrentals-broker.azurewebsites.net npm test
```

W PowerShell: `$env:E2E_BASE_URL = "https://app-carrentals-broker.azurewebsites.net"; npm test`.

Raport HTML ze zrzutami ekranu z nieudanych testów jest w `results/html`.

## Logowanie w testach

Na Azure loguje Entra ID, a haseł do kont testowych nie trzymamy w repo ani w pipeline. Dlatego testy po zalogowaniu chodzą tylko na mocku, a z `E2E_BASE_URL` same się pomijają (`onlyOnMock` w `specs/helpers.ts`).

Mock ma dwa adresy, których w Brokerze nie ma:

- `/__mock/login?as=klient` albo `as=pracownik` ustawia ciasteczko sesji. Każde logowanie dostaje własne wynajmy, więc testy sobie nie przeszkadzają. Z tym samym `swiat=<numer>` klient i pracownik widzą te same dane. Inne ustawienia: `pusto=1`, `profil=pusty`, `wniosek=odrzuc`, `prowadzacy=timeout`.
- `/__mock/przesun-czas?minuty=11` przesuwa zegar mocka, żeby nie czekać na wygaśnięcie oferty.

Mock można też kliknąć ręcznie: `npm run mock`, http://127.0.0.1:4173, Zaloguj i wybór konta.

## Testy oznaczone test.fail

Dwa testy w `klient-wypozyczenia.spec.ts` opisują znane błędy: brak przycisku zwrotu na stronie szczegółów i angielski komunikat po końcu sesji. Playwright oczekuje, że się nie udadzą, więc przebieg jest zielony. Po poprawce w aplikacji test zacznie przechodzić, przebieg będzie czerwony i trzeba zamienić `test.fail` na `test`.
