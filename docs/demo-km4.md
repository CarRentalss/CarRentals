# Demo na KM4 (oddanie pracy), około 12 minut

Przed zajęciami: aplikacja rozgrzana 10 minut wcześniej (wejść na stronę główną i na Swaggera), w przeglądarce otwarte karty z listy niżej, dwa okna (zwykłe to klient, incognito to pracownik). Strony wiki "Gdzie co jest" nie pokazujemy na ekranie, bo są tam hasła.

Karty: aplikacja (https://app-carrentals-broker.azurewebsites.net), Swagger Car Rental API, ADO (Boards, Pipelines, Test Plans), GitHub (PR, ruleset), portal Azure (rg-carrentals, App Insights, Blob Storage, edytor zapytań SQL), skrzynka z mailami.

## 1. Tablica i repo (2 min)

- ADO Boards: epiki, feature'y, historie z zadaniami, sprinty KM1 do KM4.
- GitHub: historia PR z recenzjami, ruleset na main (PR, jedna akceptacja, zielony build).
- Pipeline: etapy Build, Test, Deploy i E2E, wersja 1.4.N, zakładka Tests i Code Coverage (próg 40%).
- Test Plans: TestPlan1 z 12 przypadkami dla katalogu i wyceny.

## 2. Klient (4 min)

1. Strona główna, wybór marki i modelu, wyszukiwarka z filtrami i stronicowaniem.
2. Szczegóły auta, wycena (daty, wiek, staż, miasto). Oferta z ceną dzienną, ubezpieczeniem i ważnością 10 minut. Zalogowany użytkownik dostaje też mail z linkiem do tych wyników, link działa 10 minut.
3. "Wynajmij" bez logowania przenosi do logowania Entra ID i wraca na stronę auta.
4. Formularz wynajmu z danymi z profilu, potwierdzenie. Status zmienia się z "Czeka" na "Potwierdzone".
5. Skrzynka: mail o potwierdzeniu z linkiem do strony wynajmów. Kopia tego maila na skrzynce wypożyczalni.
6. Moje wypożyczenia, "Zgłoś zwrot". Drugi mail, o przyjęciu zgłoszenia.

## 3. Pracownik (2 min)

1. Panel pracownika, zakładka "Do odbioru", ten sam wynajem z danymi klienta.
2. Szczegóły, notatka i zdjęcie albo PDF, potwierdzenie zwrotu.
3. Skrzynka klienta: mail o zakończeniu z fakturą PDF w załączniku.
4. Portal Azure, Blob Storage: w kontenerze attachments jest protokół i faktura.
5. Widok "Zapytania i oferty": wszystkie zapytania o cenę do naszej wypożyczalni, z brokerem, kierowcą i ceną. Z oferty wynajętej jest link do wynajmu.
6. Użytkownik bez roli nie widzi panelu, a wejście na adres daje 403.

## 4. Backend i chmura (3 min)

- Swagger Car Rental API: klucz brokera, oferta, wynajem (202 Pending, po chwili Confirmed). Klucz drugiej grupy nie widzi cudzego wynajmu.
- App Insights: żądania, zależności (SQL, Service Bus, wysyłka maili) i wpisy audytu z czasem wywołania.
- Edytor zapytań SQL: tabele Rentals w obu bazach po wynajmie z punktu 2. W sqldb-carrental widać też fakturę: `SELECT Id, Status, TotalPrice, InvoiceNumber, InvoiceKey, InvoiceIssuedAtUtc, AttachmentKey FROM Rentals ORDER BY CreatedAtUtc DESC`.
- Worker: kolejka Service Bus, przypomnienie o zwrocie raz dziennie, sprzątanie zaległych wniosków.
- Test obciążeniowy: wynik w docs/load-test-km4.md.

## 5. Czego nie ma i dlaczego (1 min)

- API drugiej grupy czeka na adres i klucz. Nasze API dla nich jest gotowe (docs/partner-api). Podpięcie to sama konfiguracja (`scripts/azure/enable-provider.sh`, opis w docs/podpiecie-zewnetrznego-api.md), a klient HTTP ma testy na fałszywym serwerze.

## Plan B

- Aplikacja na Azure nie odpowiada: `docker compose up --build` lokalnie i dev-login.
- Mail nie dochodzi: pokazać wpis `POST /emails:send` z kodem 202 w App Insights i metrykę dostarczenia w Communication Services.
