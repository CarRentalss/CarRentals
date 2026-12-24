# API prowadzącego (MiNI.RentApp)

Broker pyta API prowadzącego tak samo jak naszą wypożyczalnię, przez wspólny interfejs `ICarRentalProvider`. Samo mapowanie pól z `ConfigurableHttpProvider` tu nie wystarczyło, więc jest osobny adapter `LecturerCarRentalClient` (`backend/Broker.Api/Providers/LecturerApi`).

## Czym to API różni się od naszego

| Rzecz | Nasze API | API prowadzącego | Co robi adapter |
|---|---|---|---|
| Logowanie | klucz w nagłówku | OAuth2 client credentials (Name i Secret zespołu) | bierze token z `OAuthTokenCache`, przy 401 bierze nowy i próbuje raz jeszcze |
| Lista aut | z miastem | bez miasta | auto bez miasta pasuje do każdego miasta w wyszukiwarce i w wycenie |
| Wycena | daty od do | id auta i liczba dni | liczy dni z dat, datę startu dokleja do numeru oferty (`<id oferty>@<data>`) |
| Cena | za dobę, ubezpieczenie osobno | jedno pole `price` | sprawdza raz, czy to cena za okres czy za dobę (pyta o jeden dzień i porównuje), ubezpieczenie to 0 |
| Wynajem | jeden numer | numer oferty i numer wynajmu | zapisuje oba jako `<id oferty>|<id wynajmu>` |
| Potwierdzenie | Worker po stronie wypożyczalni | trzeba wywołać Accept z kodem | akceptuje za klienta przy sprawdzaniu statusu |
| Zwrot | zgłoszenie, potem pracownik | jeden krok | po zwrocie wynajem jest od razu zakończony |

Statusy procesu wynajmu: `InProgress` i `WaitingForDecision` to u nas Pending, `Completed` to Confirmed, `Expired` i `Rejected` to Rejected.

## Decyzje

- Akceptację robi Broker, a nie klient z linku. Klient kliknął już "Wynajmij" w Brokerze, więc drugi klik w mailu byłby tylko powtórką. Adapter bierze z linku akceptacji sam kod i woła Accept pod adresem z konfiguracji. Linku z odpowiedzi nie otwiera, żeby token nie poszedł pod obcy adres.
- Rodzaju ceny nie wpisujemy w konfigurację. Swagger nie mówi, czy `price` jest za dobę, więc adapter ustala to sam przy pierwszej wycenie dłuższej niż dzień i pamięta do restartu.
- Adresu API, Name i Secret nie ma w repo. Wszystko jest w App Settings Brokera na Azure (lokalnie w User Secrets).

- 24.12.2026 API prowadzącego odpowiadało 500 na każdy wynajem, choć wycena działała. Swagger opisuje `startDate` tylko jako date-time, a serwer nie przyjmuje daty ze strefą (`...Z`). Z datą bez strefy (`2027-01-10T00:00:00`) wynajem przechodzi, więc tak ją wysyłamy. Gdyby znowu było 500, adapter próbuje raz ze strefą.
- 24.12.2026 cały proces przeszedł na Azure: wynajem BMW 320d, potwierdzenie i zwrot. Wypożyczalnia prowadzącego rozpatruje wniosek 1-4 minuty i część wniosków odrzuca, to jej decyzja, a nie błąd Brokera. Akceptację trzeba wysłać w tym czasie, dlatego Broker co 20 s sprawdza czekające wnioski w tle, nawet gdy klient zamknął stronę.

## Włączenie na Azure

W Azure Cloud Shell, po wdrożeniu wersji z adapterem:

```bash
bash scripts/azure/enable-lecturer.sh <adres API> <adres serwera tokenów> <scope>
```

Skrypt pyta o Name i Secret, sprawdza logowanie, zapisuje App Settings (`Providers__Lecturer__...`) i restartuje Brokera. Wyłączenie: `bash scripts/azure/enable-lecturer.sh --disable`.

Lokalnie te same wartości idą do User Secrets (klucze `Providers:Lecturer:Enabled`, `BaseUrl`, `Auth:TokenUrl`, `Auth:Scope`, `Auth:ClientId`, `Auth:ClientSecret`).

## Testy

`LecturerCarRentalClientTests` sprawdza adapter na fałszywym serwerze HTTP: token, listę aut, oba rodzaje ceny, wynajem, akceptację, statusy, zwrot i błędy. Prawdziwego API testy nie dotykają, bo wymaga danych logowania zespołu.
