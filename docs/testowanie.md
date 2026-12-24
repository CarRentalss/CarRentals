# Jak przetestować każdą funkcję

Lista funkcji jest z opisu projektu i z arkusza oceny. Przy każdej jest ręczny sposób sprawdzenia, test automatyczny i to, czego automat nie sprawdzi. Czego nie mamy, jest zebrane [na końcu](#czego-brakuje).

## Gdzie testować

| Gdzie | Jak wejść | Do czego |
|---|---|---|
| Strona na Azure | https://app-carrentals-broker.azurewebsites.net, logowanie Entra ID | wszystko, też maile, pliki w Blob i obce API |
| Lokalnie, cała aplikacja | `docker compose up --build`, http://localhost:5100, w menu przyciski Klient i Pracownik | cały proces bez Entra, maile idą tylko do logu |
| Lokalnie, sam front na mocku | build frontu, potem `npm run mock` w `tests/e2e` i http://127.0.0.1:4173. Zaloguj pokazuje wybór konta | szybki podgląd ekranów, bez Dockera i bazy |

Kroki niżej są dla strony na Azure. Haseł do kont testowych nie ma w repo. Klient i pracownik to dwa konta, więc najlepiej otworzyć dwa okna, drugie incognito.

## Jak uruchomić automaty

```powershell
# strona na Azure, wszystko bez logowania (wynik też w scripts\test-wszystkiego.log)
powershell -ExecutionPolicy Bypass -File .\scripts\test-wszystkiego.ps1

# lokalnie po docker compose up, cały proces z wynajmem
powershell -ExecutionPolicy Bypass -File .\scripts\smoke-test.ps1
```

```bash
dotnet test                                                      # backend, testy bazy potrzebują Dockera
cd frontend && npm ci && npm test -- --run && npm run build      # front
cd ../tests/e2e && npm ci && npx playwright install chromium && npm test   # przeglądarka na mocku
```

Skróty w tabelach: `*.spec.ts` to testy w przeglądarce (`tests/e2e/specs`), `*.test.tsx` i `*.test.ts` to testy frontu (`frontend/src`), klasa i metoda po kropce to testy .NET (`tests/`). "Skrypt" to `scripts/test-wszystkiego.ps1`.

Testy po zalogowaniu chodzą na mocku Brokera, bo nie trzymamy haseł w pipeline. Sprawdzają ekrany i to, co front wysyła. Prawdziwe reguły po stronie serwera sprawdzają testy .NET.

## Klient

| Funkcja | Jak sprawdzić ręcznie | Test automatyczny | Czego nie sprawdzi automat |
|---|---|---|---|
| Strona główna z opisem i menu | Bez logowania wejść na stronę główną. Ma być nagłówek, "Jak to działa" w 3 krokach i menu z Wyszukiwarką i Zaloguj. | `wyszukiwanie.spec.ts` "strona główna tłumaczy, jak działa serwis, i ma menu" | czy opis jest zrozumiały |
| Marki i modele z API | Na stronie głównej rozwinąć Marka, wybrać Toyota, potem Model. Szukaj otwiera listę tylko z tym modelem. | `wyszukiwanie.spec.ts` "marki i modele przychodzą z API, a wybór marki zawęża wyniki", "wybór marki i modelu na stronie głównej pokazuje tylko ten model"; `CatalogServiceTests.GetMakesAsync_CatalogWithDuplicates_ReturnsSortedDistinctModels`; Skrypt | |
| Wyszukiwanie bez logowania i filtry | Wyszukiwarka, wpisać rok 2023, Filtruj. Na liście tylko auta z 2023, rok jest w adresie. | `wyszukiwanie.spec.ts` "filtr po roku pokazuje tylko auta z tego rocznika"; `CatalogServiceTests.SearchAsync_FilterByYearAndLocation_ReturnsMatchingCars`; Skrypt | |
| Stronicowanie powyżej 5 wyników | Wyszukiwarka bez filtrów. Jest 5 aut i "Strona 1 z N". Następna pokazuje inne auta. | `wyszukiwanie.spec.ts` "powyżej 5 wyników działa stronicowanie"; `SearchPage.test.tsx` "pokazuje wyniki z API i stronicuje po 5, zachowując filtry"; Skrypt | |
| Komunikat przy braku wyników | Rok 1991, Filtruj. Ma być "Brak wyników" i przycisk Wyczyść filtry. | `wyszukiwanie.spec.ts` "brak wyników daje czytelny komunikat i przycisk czyszczenia filtrów" | |
| Szczegóły auta i zdjęcie | Kliknąć auto na liście. Jest zdjęcie z autorem, rok, miasto, wypożyczalnia i dostępność. | `wycena.spec.ts` "z listy wyników wchodzimy na stronę auta z jego danymi"; `CarDetailsPage.test.tsx` "pokazuje zdjęcie auta z podpisem autora i licencji"; Skrypt pobiera zdjęcie | czy na zdjęciu jest to auto |
| Wycena: cena, ubezpieczenie, ważność | Na stronie auta wpisać termin, wiek, staż i miasto, Sprawdź ceny. Oferta ma cenę za dzień, ubezpieczenie za dzień, sumę i "Ważna do". | `wycena.spec.ts` "wycena pokazuje wypożyczalnię, ceny i do kiedy oferta jest ważna", "formularz nie puszcza wyceny bez danych kierowcy"; `BrokerEndpointTests.PostOffers_AnonymousWithDriverData_ReturnsOfferInUtcAndSavesQuote`; Skrypt | |
| Oferty z różnych firm | Wycenić Toyotę Corollę. Jeśli prowadzący ma taki model, są dwie oferty, tańsza wyżej. | `klient-wynajem.spec.ts` "wycena zbiera oferty kilku wypożyczalni i sortuje je od najtańszej"; `ProviderAggregatorTests.RunAsync_AllProvidersRespond_ReturnsOfferFromEach` | czy obce API ma dziś taki model |
| Limit 15 s, wskaźnik czekania, pomijanie wolnych firm | Po Sprawdź ceny widać "Pytamy wypożyczalnie o ceny". Firma, która nie zdąży, jest pod ofertami w "Pominięte wypożyczalnie". | `klient-wynajem.spec.ts` "w trakcie wyceny widać wskaźnik oczekiwania", "wypożyczalnia, która nie odpowiedziała w 15 s, jest pominięta, a reszta ofert zostaje"; `ProviderAggregatorTests.RunAsync_ProviderSlowerThanLimit_SkipsItAndReturnsOthers`, `ProviderAggregatorTests.RunAsync_DefaultSettings_UsesFifteenSecondLimit`; Skrypt mierzy czas | wolna odpowiedź prawdziwego API |
| Komunikat przy braku ofert | Auto z Warszawy wycenić z miastem Zakopane. Ma być "Brak ofert" i powód. | `klient-wynajem.spec.ts` "brak ofert daje czytelny komunikat z powodem"; `CarRentalIntegrationTests.PostOffers_WrongLocation_ReturnsNoOffersWithCarRentalApiMessage`; Skrypt | |
| Logowanie i rejestracja | Zaloguj, konto Microsoft. Po powrocie w menu jest nazwisko i Wyloguj. Własnego ekranu rejestracji nie mamy, konto zakłada się po stronie Microsoft. | `Navbar.test.tsx` "niezalogowany widzi Zaloguj, bez Moich wypożyczeń i Profilu"; `BrokerEndpointTests.GetLogin_ExternalReturnUrl_RedirectsToLocalRoot`; Skrypt sprawdza przekierowanie do Microsoft | samo logowanie w Microsoft, bo wymaga hasła |
| Wynajmij bez logowania | Bez sesji wycenić auto i kliknąć Wynajmij. Po zalogowaniu wracamy na to samo auto. | `wycena.spec.ts` "niezalogowany po kliknięciu Wynajmij trafia do logowania"; `klient-wynajem.spec.ts` "po kliknięciu Wynajmij i zalogowaniu wracamy na to samo auto" | powrót z prawdziwego Entra ID |
| Profil: wiek, staż, miasto | Profil, wpisać datę urodzenia, datę prawa jazdy i miasto, Zapisz. Ma być "Profil jest kompletny", wiek i staż są policzone. | `klient-profil.spec.ts` "pierwsze logowanie: dane z konta są wpisane, a strona mówi, czego brakuje", "uzupełniony profil zapisuje się i wypełnia formularz wyceny"; `UserProfileTests.GetAge_DateOfBirthSet_ReturnsFullYears`; `BrokerEndpointTests.GetProfile_FirstVisit_CreatesProfileWithMissingFields` | |
| Błędy w profilu | Data urodzenia sprzed 10 lat, Zapisz. Przy polu jest komunikat o 18 latach. | `klient-profil.spec.ts` "błąd z serwera (kierowca poniżej 18 lat) widać przy polu, a zmiana się nie zapisuje"; `BrokerEndpointTests.PutProfile_UnderageDateOfBirth_Returns400` | |
| Dane z profilu w wycenie i wynajmie | Z pełnym profilem otworzyć auto. Wiek, staż i miasto są wpisane i można je zmienić. | `klient-profil.spec.ts` "puste pola wyceny Broker uzupełnia z profilu", "bez danych w profilu i w formularzu wycena mówi, co podać"; `BrokerEndpointTests.PostOffers_LoggedInWithCompleteProfile_FillsDriverDataFromProfile` | |
| Wniosek o wynajem | Po zalogowaniu wycenić, Wynajmij, sprawdzić imię, nazwisko i email, Potwierdź wynajem. | `klient-wynajem.spec.ts` "wynajem do końca: dane z profilu, status Pending, potwierdzenie bez odświeżania strony", "formularz wynajmu wymaga imienia, nazwiska i poprawnego emaila"; `RentalEndpointTests.PostRentals_OwnQuote_Returns202PendingAndSavesRental` | |
| Status w tle i komunikat o sukcesie | Po wniosku jest "Czeka na potwierdzenie". Po kilkunastu sekundach samo zmienia się na "Potwierdzone". | `klient-wynajem.spec.ts` "wynajem do końca: dane z profilu, status Pending, potwierdzenie bez odświeżania strony"; `RentalEndpointTests.GetRentals_PendingRental_RefreshesStatusFromCarRentalApi` | czas przejścia przez kolejkę na Azure |
| Odrzucenie z powodem | Trudno wywołać na Azure, bo zajęte auto odpada już przy wycenie. Na mocku: `/__mock/login?as=klient&wniosek=odrzuc`. | `klient-wynajem.spec.ts` "odrzucony wniosek pokazuje powód"; `RentalConfirmationProcessorTests.Process_CarAlreadyRentedInThatTime_Rejects` | |
| Wygasła oferta | Wycenić, odczekać 10 minut, wynająć. Ma być "Oferta wygasła. Sprawdź cenę jeszcze raz." | `klient-wynajem.spec.ts` "po 10 minutach oferta wygasa i trzeba sprawdzić cenę jeszcze raz"; `RentalEndpointTests.PostRentals_ExpiredQuote_Returns410` | |
| Mail z linkiem do wyników | Zalogowany wycenia auto. W skrzynce jest mail z cenami i linkiem. Link pokazuje te same oferty, a po 10 minutach mówi, że wygasł. | `klient-link-z-maila.spec.ts` "link otwiera te same oferty bez logowania i bez nowej wyceny", "zalogowany klient wynajmuje auto prosto z linku", "po 10 minutach link wygasa i można sprawdzić cenę od nowa", "zepsuty link nie wywraca strony auta"; `SearchResultsMailTests.PostOffers_LoggedIn_SendsMailWithLinkToResults` | czy mail doszedł i nie jest w spamie |
| Mail o potwierdzeniu z linkiem | Po potwierdzeniu w skrzynce jest mail z linkiem do Moich wypożyczeń. | `RentalConfirmationProcessorTests.Process_FreeCar_ConfirmsAndSendsConfirmationEmail`; `InvoicePdfTests.RentalConfirmed_LinksToRentalsPageWhenUrlIsSet` | dostarczenie maila i to, czy `Email__RentalsUrl` jest ustawione na Azure |
| Moje wypożyczenia ze wszystkich firm | Moje wypożyczenia. Są bieżące i stare wynajmy z nazwą firmy, terminem, kwotą i statusem, najnowsze na górze. | `klient-wypozyczenia.spec.ts` "lista ma bieżące i historyczne wypożyczenia ze wszystkich firm, od najnowszego"; `klient-wynajem.spec.ts` "wynajem u innej wypożyczalni jest na tej samej liście i też można go oddać"; `klient-wypozyczenia.spec.ts` "klient bez wypożyczeń widzi zachętę do wyszukania auta"; `RentalEndpointTests.GetRentals_OtherUser_SeesOnlyOwnRentals` | |
| Szczegóły wypożyczenia | Na liście kliknąć Szczegóły. Jest auto, firma, termin, kwota, status i numer. | `klient-wypozyczenia.spec.ts` "szczegóły wypożyczenia pokazują wypożyczalnię, termin, kwotę i numer", "cudze albo nieistniejące wypożyczenie daje komunikat, a nie dane" | |
| Zgłoszenie zwrotu z listy | Moje wypożyczenia, Zgłoś zwrot przy wynajmie "Potwierdzone". Status zmienia się na "Zwrot zgłoszony", przychodzi mail. | `klient-wypozyczenia.spec.ts` "zwrot można zgłosić tylko dla aktywnego wypożyczenia i zmienia on status"; `RentalEndpointTests.PostReturn_ConfirmedRental_SendsCustomerEmailAndReturnsReturnRequested`; `RentalsEndpointTests.RequestReturn_ConfirmedRental_SendsReturnRequestedEmail` | dostarczenie maila |
| Zgłoszenie zwrotu na stronie szczegółów | Moje wypożyczenia, Szczegóły, Zgłoś zwrot. Status na tej samej stronie zmienia się na "Zwrot zgłoszony", a przycisk znika. | `klient-wypozyczenia.spec.ts` "zwrot można zgłosić na stronie szczegółów wypożyczenia" | |
| Faktura mailem po zwrocie | Po potwierdzeniu zwrotu przez pracownika w skrzynce jest mail z PDF. Otworzyć i porównać kwotę. | `EmployeeEndpointTests.ConfirmReturn_SendsReturnEmailToCustomer`; `InvoicePdfTests.Create_ReturnsPdfWithInvoiceLines`, `InvoicePdfTests.From_NetAndVatAddUpToTotal` | wygląd faktury |
| Wylogowanie | Wyloguj. Moje wypożyczenia pokazują "Wymagane logowanie". | `klient-wypozyczenia.spec.ts` "wylogowanie zamyka dostęp do wypożyczeń w przeglądarce i w API"; `BrokerEndpointTests.PostLogout_LoggedIn_ClearsSession` | sesja w samym Microsoft zostaje, tak jest zaplanowane |
| Koniec sesji w trakcie pracy | Zalogować się, usunąć ciasteczko w narzędziach przeglądarki, wejść w Moje wypożyczenia. Jest przycisk "Zaloguj się ponownie". | `klient-wypozyczenia.spec.ts` "po wygaśnięciu sesji strona prosi o ponowne logowanie", "po wygaśnięciu sesji komunikat jest po polsku" (oznaczony `test.fail`, znany błąd) | |
| Zły adres strony | Wejść na `/nie-ma-takiej-strony`. Ma być "Nie ma takiej strony" i przycisk na stronę główną. | `dostep.spec.ts` "nieznany adres pokazuje stronę 404 aplikacji"; `BrokerEndpointTests.GetUnknownApiRoute_Returns404ProblemInsteadOfIndexHtml` | |
| Wygląd na telefonie | Otworzyć na telefonie albo zwęzić okno. Menu jest pod przyciskiem, nic nie wystaje w bok. | `telefon.spec.ts` "menu chowa się pod przyciskiem i prowadzi do wyszukiwarki", "strony mieszczą się w szerokości ekranu" | czy strona dobrze wygląda |
| Ciasteczka i prywatność | Pierwsze wejście pokazuje baner. Rozumiem go chowa. W stopce jest polityka prywatności. | `dostep.spec.ts` "baner o ciasteczkach znika po akceptacji i nie wraca po odświeżeniu", "ze stopki wchodzimy na politykę prywatności" | treść polityki |

## Pracownik

| Funkcja | Jak sprawdzić ręcznie | Test automatyczny | Czego nie sprawdzi automat |
|---|---|---|---|
| Panel tylko dla roli Employee | Pracownik ma w menu Panel pracownika. Klient go nie ma, a adres `/employee/rentals` pokazuje mu "Brak dostępu". | `role.spec.ts` "klient nie wchodzi do panelu pracownika ani przez menu, ani z adresu", "pracownik widzi w menu panel i ma też funkcje klienta"; `dostep.spec.ts` "panel pracownika nie jest dostępny bez logowania"; `BrokerEndpointTests.GetEmployeeRentals_UserWithoutEmployeeRole_Returns403`; `EmployeeEndpointTests.List_LoggedInWithoutEmployeeRole_Returns403` | nadanie roli w Entra ID |
| Lista wypożyczeń naszej firmy | Panel pracownika. Jest tabela: auto, klient, termin, status, kwota. | `pracownik.spec.ts` "lista pokazuje auto, klienta, termin, status i kwotę"; `CarRentalIntegrationTests.GetEmployeeRentals_EmployeeViaBroker_ReturnsRentalsFromCarRentalApi` | |
| Nie widać wynajmów innych firm | Klient wynajmuje auto prowadzącego. W panelu go nie ma. | `pracownik.spec.ts` "wynajmów innych firm nie widać" | |
| Filtry aktywne i do odbioru | Kliknąć Aktywne, Do odbioru, Zakończone. W tabeli zostaje jeden status. | `pracownik.spec.ts` "filtry pokazują tylko wypożyczenia z wybranym statusem"; `EmployeeEndpointTests.List_Employee_SeesRentalsAndCanFilterByStatus` | |
| Szczegóły wypożyczenia | Kliknąć Szczegóły. Jest klient, miejsce, broker i czas zgłoszenia zwrotu. | `pracownik.spec.ts` "szczegóły mają dane klienta, termin, miejsce i brokera", "nieznany numer wypożyczenia daje komunikat"; `EmployeeEndpointTests.Details_Employee_ReturnsRental` | |
| Potwierdzenie zwrotu z notatką i plikiem | Do odbioru, Szczegóły, notatka, zdjęcie albo PDF, Potwierdź zwrot. Status zmienia się na "Zakończone". | `pracownik.spec.ts` "potwierdzenie zwrotu z notatką i zdjęciem kończy wypożyczenie", "zwrot można potwierdzić też plikiem PDF"; `EmployeeEndpointTests.ConfirmReturn_WithPdf_CompletesRentalAndStoresFile` | |
| Kontrola notatki i pliku | Spróbować bez notatki, z plikiem txt i z plikiem txt o nazwie zdjecie.jpg. Za każdym razem jest komunikat. | `pracownik.spec.ts` "formularz zwrotu wymaga notatki i dozwolonego pliku", "plik tylko udający zdjęcie jest odrzucony, a zwrot dalej czeka"; `EmployeeEndpointTests.ConfirmReturn_FileWithWrongContent_Returns400` | |
| Zwrotu bez zgłoszenia nie da się potwierdzić | Otworzyć wynajem "Aktywne". Formularza zwrotu nie ma. | `pracownik.spec.ts` "aktywnego wypożyczenia bez zgłoszonego zwrotu nie da się zakończyć"; `EmployeeEndpointTests.ConfirmReturn_ReturnNotRequested_Returns409` | |
| Pobranie załącznika | W zakończonym wynajmie Pobierz załącznik. Plik jest taki sam jak wysłany. | `pracownik.spec.ts` "potwierdzenie zwrotu z notatką i zdjęciem kończy wypożyczenie", "zakończone wypożyczenie pokazuje notatkę, kto odebrał auto, i załącznik"; `EmployeeEndpointTests.ConfirmReturn_WithBlobStorage_FileInContainerAndDownloadOnlyForEmployee` | plik w prawdziwym Blob Storage |
| Cały proces na dwóch kontach | Klient wynajmuje i zgłasza zwrot, pracownik potwierdza, klient odświeża listę i widzi "Zakończone". | `pelny-proces.spec.ts` "klient wynajmuje i zgłasza zwrot, pracownik potwierdza, klient widzi zakończenie"; `RentalFlowScenarioTests.Scenario_ReturnRequestToConfirmedByEmployee_CompletesRentalWithAttachment` | proces na Azure, bo wymaga dwóch kont |
| Kopie maili dla wypożyczalni | Gdy jest ustawione `Email__StaffAddress`, po wynajmie i zwrocie na skrzynce firmy jest kopia maila. | `StaffCopyEmailSenderTests.Send_WithStaffAddress_SendsCustomerMailAndCopy` | dostarczenie maila |
| Zapytania i oferty wystawione przez naszą firmę | Panel pracownika, Zapytania i oferty. Jest auto, broker, wiek i staż kierowcy, termin, cena i stan. Wycenić auto na drugim koncie, oferta pojawia się na górze jako "Ważna". Po wynajmie ma link do wynajmu. | `pracownik-oferty.spec.ts` "z panelu przechodzimy do ofert, lista ma zapytanie, cenę i stan", "wycena i wynajem klienta od razu widać w ofertach, z linkiem do wynajmu"; `EmployeeOffersTests.List_FilterByState_SplitsActiveExpiredAndRented`; `CarRentalIntegrationTests.GetEmployeeOffers_AfterQuoteInBroker_ReturnsInquiryWithOffer` | zapytania z prawdziwego API innej grupy |

Faktury w panelu nie widać. Idzie mailem do klienta i leży w Blob Storage. Osobnego ekranu z podsumowaniem też nie ma, bo opis projektu go nie wymaga.

## Wypożyczalnie i nasze API

| Funkcja | Jak sprawdzić ręcznie | Test automatyczny | Czego nie sprawdzi automat |
|---|---|---|---|
| Połączenie z naszym API | W wyszukiwarce są auta firmy "Car Rentals". | `CarRentalIntegrationTests.GetCars_ThroughBroker_ReturnsSeededCarsFromCarRentalApi`, `CarRentalIntegrationTests.PostOffers_ValidRequest_ReturnsOfferFromCarRentalApiAndSavesQuote`; Skrypt | |
| Połączenie z API prowadzącego | W wyszukiwarce są auta firmy "Wypożyczalnia prowadzącego". Wycenić, wynająć i zgłosić zwrot. Zwrot kończy wynajem od razu. | `LecturerCarRentalClientTests.GetCarsAsync_MapsVehiclesAndUsesOAuthToken`, `LecturerCarRentalClientTests.CreateRentalAsync_SendsStartDateAndReturnsBothIds`, `LecturerCarRentalClientTests.RequestReturnAsync_Ok_CompletesRental` (na fałszywym serwerze) | prawdziwe API, bo wymaga danych logowania zespołu |
| Połączenie z API innej grupy | NIEPODPIĘTE, czekamy na adres i klucz. Potem `scripts/azure/enable-provider.sh` i to samo co wyżej. | `ConfigurableHttpProviderTests.DefaultMapping_ApiShapedLikeOurs_WorksWithBaseUrlAndKeyOnly`, `ConfigurableHttpProviderTests.Aggregator_ThreeProvidersOneSlow_ReturnsTwoAndSkipsSlowOne` (na fałszywym serwerze) | prawdziwe API |
| Lista aut (nasze API) | Swagger, Authorize z kluczem, `GET /api/v1/cars`. 200 i 12 aut. | `CarsEndpointTests.GetCars_WithValidKey_ReturnsWholeFleet`; Skrypt z kluczem w `CARRENTAL_PARTNER_KEY` | |
| Oferta ważna 10 minut | `POST /api/v1/offers`. 201, ceny, `expiresAt` za 10 minut. | `OffersEndpointTests.CreateOffer_Valid_Returns201WithPriceAndExpiry`; Skrypt z kluczem | |
| Cena zależna od wieku i stażu | Ta sama oferta dla wieku 30 i 22 lat. Dla młodszego jest droższa. | `PriceCalculatorTests.YoungAndNewDriver_BothMultipliersApply`, `OffersEndpointTests.CreateOffer_YoungNewDriver_PaysMore` | |
| Wniosek i status | `POST /api/v1/rentals` daje 202 Pending. `GET /api/v1/rentals/{rentalId}` po chwili daje Confirmed. | `RentalsEndpointTests.CreateRental_ValidOffer_Returns202Pending`, `RentalsEndpointTests.GetRental_BeforeAndAfterBackgroundConfirmation` | |
| Dostępność sprawdzana przy wynajmie | Dwie oferty na to samo auto i termin. Drugi wniosek dostaje 409. | `RentalsEndpointTests.CreateRental_CarTakenInTheMeantime_Returns409`; `RentalServiceDbTests.CreateAsync_OverlappingOfferForSameCar_ReturnsConflict` | |
| Zwrot przez API | `POST /api/v1/rentals/{rentalId}/return` z emailem z wniosku. Z innym emailem jest 403. | `RentalsEndpointTests.RequestReturn_ConfirmedRental_ReturnsReturnRequested`, `RentalsEndpointTests.RequestReturn_WrongEmail_Returns403` | |
| Dostęp dla innej grupy | `bash scripts/azure/issue-partner-key.sh <nazwa>`, potem Swagger z tym kluczem. Cudzy wynajem daje 404. | `CarsEndpointTests.GetCars_OtherGroupKey_AlsoWorks`, `RentalsEndpointTests.GetRental_OfAnotherBroker_Returns404`; Skrypt sprawdza 401 bez klucza i ze złym | wydanie klucza na Azure |
| Rozliczenie wcześniejszego zwrotu | Wynająć auto na 3 dni i od razu zgłosić zwrot. Kwota spada do ceny jednego dnia, a komunikat mówi, ile było w ofercie. Pracownik widzi obie ceny, faktura ma jeden dzień. | `DomainTests.RequestReturn_DifferentDays_ChargesActualDaysBetweenOneAndPlanned`, `RentalsEndpointTests.RequestReturn_BeforeEndDate_LowersPriceToActualDays`, `InvoicePdfTests.Create_ReturnedEarly_ChargesActualDaysAndSaysWhy`, `RentalEndpointTests.PostReturn_ProviderSettlesEarlyReturn_SavesAndReturnsLowerPrice`; `klient-wypozyczenia.spec.ts` "zwrot można zgłosić tylko dla aktywnego wypożyczenia i zmienia on status" | |
| Swagger i opis dla innej grupy | https://app-carrentals-api.azurewebsites.net/swagger, na liście u góry "Dla brokerów innych grup". Jest 6 operacji bez panelu pracownika. | `PartnerApiDocumentTests.PartnerDocument_HasOnlyBrokerOperations`; Skrypt | |
| Postman | Import z `docs/postman`, environment `local`, Runner. Foldery "proces wynajmu" i "Broker API: klient", potem "pracownik". | kolekcja ma testy w każdym zapytaniu, ale pipeline jej nie uruchamia | |

## Backend, baza i bezpieczeństwo

| Funkcja | Jak sprawdzić ręcznie | Test automatyczny | Czego nie sprawdzi automat |
|---|---|---|---|
| Wysyłanie maili | Przejść cały proces i policzyć maile: wyniki, potwierdzenie, przyjęcie zwrotu, faktura. Azure wpuszcza 10 maili na godzinę, następne dochodzą później. | testy maili z tabel wyżej, na fałszywym nadawcy; `EmailQueueWorkerTests.Deliver_Throttled_WaitsAndSendsAgain` | Azure Communication Services i dostarczenie |
| Mail okresowy | Wynajem do jutra. O 7:00 UTC przychodzi przypomnienie o zwrocie. Godzinę zmienia `Worker__ReminderHourUtc`. | `ReturnReminderTests.Send_DayBeforeEnd_SendsReminderToCustomer`, `ReturnReminderTests.Schedule_OnlyOncePerDayInConfiguredHour` | samo zadanie w Workerze |
| Czyszczenie starych danych | W sqldb-broker: `SELECT MIN(ExpiresAtUtc) FROM Quotes`. Nie ma ofert starszych niż dobę. | `QuoteCleanupWorkerTests.DeleteExpiredAsync_QuotesExpiredLongerThanRetention_DeletesOnlyThose`, `QuoteCleanupWorkerTests.DeleteExpiredAsync_QuoteWithRental_DeletesQuoteAndKeepsRentalWithoutQuoteId` | |
| Kolejka i Worker | Portal, Service Bus, kolejka `rental-requests`. Po wynajmie rośnie liczba wiadomości przychodzących, dead-letter jest pusty. | `RentalQueueTests.CreateRental_WithQueue_Returns202AndSendsMessage`, `RentalQueueTests.CreateRental_QueueDown_StillReturns202`, `RentalConfirmationProcessorTests.ProcessPending_WaitsForDelay` | odbieranie z prawdziwej kolejki (`RentalRequestConsumer` nie ma testu) |
| Audyt wywołań | App Insights, Logs: `traces \| where message has "Audit"`. Wpis ma metodę, ścieżkę, kod, czas, nagłówki i treść z maskowanymi danymi. | `AuditMiddlewareTests.InvokeAsync_JsonBodyWithPersonalData_LogsMaskedBodyAndKeepsOriginalForController`, `AuditMiddlewareTests.InvokeAsync_JsonResponse_LogsMaskedCopyAndSendsOriginalToClient` (Car Rental API) | audyt w Brokerze nie ma testu i nie zapisuje nagłówków ani treści |
| Śledzenie operacji między usługami | App Insights, Transaction search, wybrać `POST /api/v1/rentals`. W jednym drzewie ma być Broker, Car Rental API i SQL. | brak testu | całość, tylko ręcznie w App Insights |
| Pliki w chmurze | Po zwrocie w kontenerze `attachments` są dwa nowe pliki: załącznik i faktura. | `BlobFileStorageTests.Save_UploadsWithGeneratedKeyAndContentType`, `EmployeeEndpointTests.ConfirmReturn_WithBlobStorage_FileInContainerAndDownloadOnlyForEmployee` (na fałszywym Blob) | prawdziwe konto Storage |
| Faktura: zapis i mail równolegle | Kod: `EmployeeRentalService.SendInvoiceAsync`, `Task.WhenAll`. W bazie jest `InvoiceNumber` i `InvoiceKey`. | `EmployeeEndpointTests.ConfirmReturn_SendsReturnEmailToCustomer` sprawdza wynik, samej równoległości test nie mierzy | |
| 401 i 403 na właściwych trasach | Bez sesji otworzyć `/api/v1/rentals`. Ma być 401, a nie przekierowanie. | `dostep.spec.ts` "API nie oddaje wynajmów ani panelu pracownika bez sesji", "Moje wypożyczenia wymagają logowania"; `BrokerEndpointTests.GetEmployeeRentals_Anonymous_Returns401`, `RentalEndpointTests.PostRentals_Anonymous_Returns401`; Skrypt sprawdza wszystkie trasy | |
| Ochrona przed CSRF | Postman, "Wycena bez nagłówka X-CSRF". Ma być 400. | `BrokerEndpointTests.PostOffers_WithoutCsrfHeader_Returns400`, `RentalEndpointTests.PostRentals_WithoutCsrfHeader_Returns400AndDoesNotCallCarRentalApi`; `client.test.ts` "dodaje X-CSRF: 1 i credentials same-origin dla POST"; Skrypt | |
| Nagłówki bezpieczeństwa i HTTPS | Narzędzia przeglądarki, Network, nagłówki odpowiedzi. Adres z `http://` przechodzi na `https://`. | `BrokerEndpointTests.GetHealth_Anonymous_HasSecurityHeaders`, `CarsEndpointTests.GetCars_AnyResponse_HasSecurityHeaders`; Skrypt (też HSTS i przekierowanie) | |
| Dane osobowe i sekrety | W logach emaile są maskowane, a kluczy nie ma. W repo są tylko klucze "change-me". | `AuditMiddlewareTests.InvokeAsync_RequestWithSecretHeaders_DoesNotLogSecrets`, `AuditMiddlewareTests.MaskEmail_VariousInputs_HidesLocalPart` | skanu sekretów w pipeline nie ma |
| Logowanie bez hasła wyłączone w chmurze | Na Azure `/api/v1/auth/dev-login?name=test` daje 404. | Skrypt | |
| Migracje i dane startowe | Świeża baza po `docker compose up` ma 12 aut. | `CarRentalDbTests.InitializeDatabase_EmptyServer_CreatesSchemaWithTwelveSeededCars`, `QuoteCleanupWorkerTests.ProvidersSeed_NewDatabase_HasOurEnabledAndOthersDisabled` | migracje Broker DB na SQL Server (testy Brokera są na SQLite) |
| Indeksy, klucze obce, unikalność | Edytor zapytań: `SELECT name FROM sys.indexes WHERE name LIKE 'IX%'`. | `CarRentalDbTests.InitializeDatabase_EmptyServer_CreatesQueryIndexes`, `CarRentalDbTests.SaveChanges_SecondRentalForSameOffer_ThrowsDbUpdateException`, `CarRentalDbTests.Remove_CarWithOffers_ThrowsDbUpdateExceptionAndKeepsCar` | czy indeksy pasują do zapytań |
| Encje osobno od modeli, konfiguracja fluent | Porównać foldery `Domain`, `Contracts` i `Data/Configurations`. Na encjach nie ma atrybutów. | brak testu | całość, to przegląd kodu |
| Szybkość strony | Drugie wejście na stronę bierze JS z cache. | `StaticFileCachingTests.CacheControlFor_DependsOnPathAndFile`, `CatalogServiceTests.SearchAsync_SecondCall_UsesCacheInsteadOfProvider`; `cache.test.ts` "łączy żądania w toku i nie pyta drugi raz przez minutę"; Skrypt mierzy czasy i kompresję | |
| 50 użytkowników naraz | `scripts\load-test.ps1`, wynik porównać z [load-test-km4.md](load-test-km4.md). | brak w pipeline, tylko ten skrypt | wycena i wynajem pod obciążeniem |
| Docker | `docker compose up --build`, potem `scripts\smoke-test.ps1`. | `smoke-test.ps1`, w pipeline zadanie DockerBuild buduje obrazy | |

## Pipeline i Azure DevOps

| Funkcja | Jak sprawdzić ręcznie | Test automatyczny | Czego nie sprawdzi automat |
|---|---|---|---|
| Build i testy przy każdym PR | Otworzyć PR. Check Jagna676.CarRentals musi być zielony. | etapy Build i Test w `azure-pipelines.yml` | |
| Analiza kodu | Log kroków "dotnet build (z analizatorami Roslyn)" i "npm run lint". | te same kroki | ostrzeżenia nie zatrzymują builda .NET |
| Skan bezpieczeństwa paczek | Log kroków "Skan bezpieczeństwa paczek npm" i "Skan bezpieczeństwa paczek NuGet". | te same kroki, podatność zatrzymuje build | |
| Pokrycie testami, próg 40% | Zakładka Code Coverage w przebiegu. | krok "Próg pokrycia" | |
| Testy w przeglądarce | Zakładka Tests, "Testy E2E (mock)" i "Testy E2E (dev)". Raport ze zrzutami jest w artefaktach. | zadanie TestE2E i etap E2E | na dev testy z logowaniem są pomijane |
| Wdrożenie z aktualizacją bazy | Merge do main. Etap Deploy ma kroki migracji obu baz i wdrożenia trzech aplikacji. | kroki "Czekamy na ..." i "Smoke test listy aut" | |
| Wersje | Numer builda, stopka strony i `/health` mają ten sam numer. | Skrypt wypisuje wersje obu usług | porównanie z numerem builda |
| Reguły gałęzi i PR z recenzją | GitHub, Settings, Rules. Push prosto na main jest odrzucany. | brak testu | całość, opis w [github-ruleset.md](github-ruleset.md) |
| Tablica, sprinty, zestaw testów | ADO Boards i Test Plans. Przypadki są w [ado/test-cases.md](ado/test-cases.md). | brak testu | całość |

## Czego brakuje

Nie ma w kodzie:

- połączenia z API innej grupy (kod jest gotowy, brakuje adresu i klucza),
- dopłaty za zwrot po terminie. Klient płaci wtedy tyle, ile było w ofercie,
- nagłówków i treści żądań w audycie Brokera (w Car Rental API są).

Jest w kodzie, ale bez testu automatycznego:

- odbieranie wiadomości z kolejki w Workerze (`RentalRequestConsumer`),
- pętle zadań w tle (`PendingRentalSweeper`, `ReturnReminderJob`, `CatalogWarmupWorker`). Testy mają tylko metody, które te pętle wołają,
- audyt w Brokerze,
- śledzenie jednej operacji przez wszystkie usługi,
- migracje Broker DB na prawdziwym SQL Server.

Tylko ręcznie, bo wymaga kont albo skrzynki:

- logowanie Entra ID i wszystko po zalogowaniu na stronie na Azure,
- dostarczenie maili,
- prawdziwe API prowadzącego.
