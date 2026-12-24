# Decisions & risks (KM4, 17.12.2026)

## Decyzja 1: testy E2E w Playwright, te same testy na mocku i na dev

Kontekst: arkusz chce testów E2E dla co najmniej 3 funkcji. Prawdziwe E2E potrzebuje działającego Brokera, API i bazy, a tego przy PR nie mamy. Z kolei testy tylko po wdrożeniu łapią błąd za późno.

Decyzja: testy są w `tests/e2e` (Playwright, Chromium) i chodzą w dwóch trybach z tym samym kodem. Przy każdym PR idą na zbudowanym React i udawanym Brokerze (`mock-broker.mjs`, auta i ceny z seeda). Po wdrożeniu z main idą jeszcze raz na prawdziwym dev (React, Broker API, Car Rental API, Azure SQL), adres w zmiennej `E2E_BASE_URL`. Pokryte funkcje: wyszukiwanie aut (filtry, stronicowanie), szczegóły auta z wyceną, dostęp i prywatność (strony po zalogowaniu, baner ciasteczek).

Konsekwencje: PR nie przejdzie, jak zepsujemy coś w interfejsie. Etap E2E po Deploy pokazuje, czy wdrożona wersja naprawdę działa od przeglądarki do bazy. Scenariusze z logowaniem (wynajem, zwrot, panel pracownika) chodzą w przeglądarce tylko na mocku, a na dev są pomijane, bo logowanie Entra w testach wymagałoby trzymania hasła w pipeline. Reguły po stronie serwera sprawdzają testy integracyjne .NET.

## Decyzja 2: mail na każdym kroku wynajmu, wysyła go nasza wypożyczalnia

Kontekst: opis projektu wymaga maila po potwierdzeniu wynajmu, po rozpoczęciu zwrotu i po jego zakończeniu. Trzeba było ustalić, która aplikacja je wysyła.

Decyzja: maile wysyła Car Rental API i CarRental.Worker, a nie Broker, bo to wypożyczalnia zmienia status wynajmu i zna jego wynik. Na KM4 doszedł brakujący mail o przyjęciu zgłoszenia zwrotu. Razem są cztery: wynajem potwierdzony (z linkiem do strony wynajmów, gdy jest ustawione `Email:RentalsUrl`), wynajem odrzucony, zgłoszenie zwrotu przyjęte, zwrot potwierdzony (z fakturą PDF w załączniku). Idą przez Azure Communication Services Email na adres, który klient podał we wniosku. Wypożyczalnia dostaje kopię każdego z nich na swoją skrzynkę, gdy jest ustawione `Email:StaffAddress`. Zrobiliśmy to dekoratorem na `IEmailSender`, więc serwisy nie wiedzą o kopii.

Konsekwencje: Broker nie potrzebuje własnej usługi mailowej. Problem z mailem nie cofa zmiany statusu, błąd trafia tylko do logu.

## Decyzja 3: faktura PDF pisana ręcznie, bez biblioteki, zapis i wysyłka równolegle

Kontekst: opis projektu wymaga faktury mailem po potwierdzeniu zwrotu. Na KM3 przesunęliśmy ją na KM4. Biblioteki do PDF (QuestPDF, iText) to nowa zależność, licencja do sprawdzenia i natywne pliki na Linuksie, a nasza faktura to jedna strona tekstu.

Decyzja: `InvoicePdf` (backend/CarRental.Api/Invoices) sam składa plik PDF 1.4 z wbudowanymi fontami Helvetica. Polskie litery dostają własne kody w `/Differences`, bo nie mieszczą się w standardowym kodowaniu. Po potwierdzeniu zwrotu Car Rental API robi fakturę (ceny z oferty, netto i VAT 23% liczone z kwoty brutto), a potem równolegle (`Task.WhenAll`) zapisuje ją w magazynie plików i wysyła klientowi w mailu jako załącznik. Błąd faktury albo maila nie cofa zwrotu, trafia do logu.

Konsekwencje: zero nowych paczek, faktura działa tak samo lokalnie i na Azure. Układ faktury jest prosty i przy bardziej złożonym dokumencie (logo, tabele na wiele stron) trzeba by jednak wziąć bibliotekę. Numer faktury, klucz pliku PDF i datę wystawienia zapisujemy w tabeli Rentals (kolumny InvoiceNumber, InvoiceKey, InvoiceIssuedAtUtc, migracja AddRentalInvoice). Na początku chcieliśmy obejść się bez migracji, ale wtedy faktury w Blobie nie dało się powiązać z wynajmem inaczej niż przez log. Teraz widać to jednym zapytaniem SQL. Dane zapisujemy także wtedy, gdy plik się zapisał, a mail nie wyszedł.

## Decyzja 4: mail okresowy z przypomnieniem o zwrocie, bez nowej kolumny w bazie

Arkusz oceny ma osobny punkt za maile wysyłane okresowo. Worker raz dziennie (domyślnie o 7:00 UTC, czyli o 8:00 u nas zimą) wysyła przypomnienie klientom, których potwierdzony wynajem kończy się jutro. Wynajmy po zgłoszeniu zwrotu, zakończone i odrzucone pomijamy, bo tam przypomnienie nie ma sensu.

Dzień ostatniej wysyłki trzymamy w pamięci Workera, a nie w bazie. Nie chcieliśmy nowej kolumny i migracji tylko po to. Żeby restart Workera nie wysłał maili drugi raz, wysyłka rusza tylko w tej jednej ustawionej godzinie. Jak Worker zrestartuje się akurat w tej godzinie, klient może dostać przypomnienie dwa razy. Uznaliśmy, że to mniejsze zło niż brak przypomnienia.

Godzinę zmienia `Worker__ReminderHourUtc` (wartość -1 wyłącza przypomnienia). Kto dostaje maila, decyduje `ReturnReminderService`, a testy sprawdzają to na zegarze testowym.

## Decyzja 5: zdjęcia aut w proporcji 16:9 bez przycinania

Zdjęcia w Blob Storage mają proporcje od 1,6:1 do 2:1. Wcześniej ramka miała 3:2 i `object-fit: cover`, więc przód i tył auta były ucięte. Teraz ramka ma 16:9 i `object-fit: contain`. Auto widać całe, a przy węższych zdjęciach zostaje wąski pasek tła.

## Decyzja 6: mail z linkiem do wyników wyszukiwania wysyła Broker

Opis projektu mówi, że gdy adres email jest dostępny, użytkownik dostaje link do wyników wyszukiwania ważny 10 minut. Wyniki zna tylko Broker (zbiera oferty z kilku wypożyczalni), więc ten jeden mail wysyła Broker. Maile o wynajmie i zwrocie dalej wysyła wypożyczalnia.

- Mail idzie tylko do zalogowanego użytkownika, na adres z profilu. Anonim nie podaje adresu, więc maila nie dostaje.
- Link prowadzi na stronę auta z parametrem `wyniki` (identyfikatory zapisanych ofert). Strona pokazuje te same oferty bez pytania wypożyczalni jeszcze raz.
- Link działa 10 minut od wyceny. Potem `GET /api/v1/offers/saved` zwraca 410, a strona prosi o sprawdzenie ceny jeszcze raz.
- Odczyt zapisanych ofert nie wymaga logowania. Identyfikatory są losowe (GUID), a w odpowiedzi są tylko ceny, bez danych osobowych. Wynająć z takiej oferty może dalej tylko zalogowany użytkownik.
- Broker używa tego samego zasobu Azure Communication Services co wypożyczalnia. Bez ustawień mail trafia tylko do logu. Błąd wysyłki nie psuje wyceny.

## Decyzja 7: szybsza strona

Strona ładowała się wolno z trzech powodów: plik JS szedł bez kompresji i bez cache (304 KB przy każdym wejściu), co 10 minut ktoś czekał na katalog od wszystkich wypożyczalni, a front pobierał te same dane przy każdym przejściu.

- Broker kompresuje pliki strony (Brotli), JS ma teraz 94 KB. Pliki z `/assets` przeglądarka trzyma rok, bo nowa wersja ma nową nazwę. Odpowiedzi API zostają bez kompresji ze względu na atak BREACH.
- `CatalogWarmupWorker` odświeża katalog w tle, zanim wygaśnie. Limit 30 minut z wymagań dalej jest zachowany.
- Front pamięta katalog przez minutę, następną stronę wyników pobiera na zapas, a stronę auta pokazuje od razu z danych z listy. Dostępność w terminie i tak sprawdza wycena.
- Mail z linkiem do wyników idzie przez kolejkę w pamięci, więc wycena na niego nie czeka. Po restarcie mail z kolejki przepada, ale link i tak działa tylko 10 minut.
- `scripts/azure/speed-up.sh` włącza Always On i HTTP/2 i zmniejsza zdjęcia aut.

## Decyzja 8: start aplikacji na planie B1

Plan B1 ma jeden rdzeń, a stoją na nim trzy aplikacje. Po wdrożeniu startowały wszystkie naraz i każda sama kompilowała swój kod (JIT). Start API trwał wtedy do 230 sekund. Tyle wynosi domyślny limit App Service, więc platforma zabijała kontener i odpalała go od nowa, a to znowu zajmowało cały procesor. 24.12 API nie działało przez to 20 minut, a E2E po wdrożeniu były czerwone.

- Paczki do wdrożenia są kompilowane w pipeline do kodu maszynowego (ReadyToRun), więc start zużywa dużo mniej procesora.
- Pipeline wdraża aplikacje po kolei i czeka, aż `/health` pokaże nową wersję, zanim ruszy następną.
- `WEBSITES_CONTAINER_START_TIME_LIMIT` ma 900 sekund, więc wolny start nie kończy się pętlą restartów.
- Numer wersji w `/health` pochodzi z assembly. Wcześniej ustawialiśmy `APP_VERSION` w App Service, a każda zmiana ustawień to dodatkowy restart.
- Po wdrożeniu pipeline sprawdza listę aut przez Brokera z naszą wypożyczalnią, a nie tylko `/health`.
- Gdy wypożyczalnia nie odpowie, Broker przez 30 sekund już o nią nie pyta i pokazuje resztę ofert od razu. Wcześniej każde wejście na listę czekało pełne 15 sekund. Ostatni pobrany katalog zostaje w cache najwyżej 30 minut, tak jak w wymaganiach.

Mocniejszy plan (B2, dwa rdzenie) też by pomógł, ale kosztuje dwa razy tyle z kredytu studenckiego.

## Decyzja 9: maile w kolejce i wynajem, którego nie gubi zamknięta karta

Testy na żywej stronie 24.12 pokazały dwa problemy. Po kilku mailach w godzinie Azure odmawiał wysyłki (429), a nasze API czekało na nią w trakcie żądania, więc pracownik dostawał błąd, choć zwrot był zapisany. Drugi: klient, który zamknął stronę w trakcie zgłaszania zwrotu, zostawał z aktywnym wynajmem, a wypożyczalnia miała już zwrot.

- Maile z Car Rental API i Workera idą przez kolejkę w pamięci (`EmailQueueWorker`). Po odmowie czekamy tyle, ile każe Azure, i próbujemy jeszcze raz. Restart gubi maile z kolejki, ale dane i faktura są wtedy zapisane.
- Darmowa domena Azure ma limit 5 maili na minutę i 10 na godzinę na całą subskrypcję. Kopie dla wypożyczalni pomijamy, gdy w ostatniej godzinie wyszły już 4 maile, żeby limitu starczyło dla klientów.
- Broker nie przerywa wynajmu ani zwrotu, gdy klient zamknie kartę. Gdy wypożyczalnia mówi, że zwrot już ma, Broker bierze jej status.
- Czekające wnioski Broker sprawdza co 20 sekund w tle (`PendingRentalWorker`). Prowadzący wymaga akceptacji w ciągu kilku minut, a wcześniej wysyłaliśmy ją tylko przy otwartej stronie.

## Decyzja 10: wcześniejszy zwrot rozliczamy za faktyczne dni

Opis projektu nie mówi, ile płaci klient, który oddał auto przed końcem terminu. Do tej pory faktura miała zawsze pełną kwotę z oferty.

- Klient płaci za faktyczne dni razy cena dzienna z ubezpieczeniem, co najmniej za jeden dzień. Dni liczymy tak samo jak w ofercie, czyli dzień oddania auta jest bez opłaty.
- Liczy się dzień zgłoszenia zwrotu, bo na to, kiedy pracownik obejrzy auto, klient nie ma wpływu.
- Cenę liczy wypożyczalnia (`Rental.SettlePrice`), a Broker bierze ją z odpowiedzi. Prowadzący i inne grupy rozliczają się po swojemu, więc ich cen nie ruszamy.
- `Rental.TotalPrice` ma cenę po rozliczeniu, a cena z oferty zostaje w `Offer.TotalPrice`. Dzięki temu nie trzeba nowej kolumny ani migracji.
- Zwrot po terminie nie podnosi ceny. Dopłaty nie ma w wymaganiach, a pracownik może opisać spóźnienie w notatce.

To nasza zasada, prowadzący jej jeszcze nie potwierdził. Gdy będzie chciał inaczej, zmiana jest w jednej metodzie.

## Najważniejsze ryzyka

| Ryzyko | Mitygacja |
|---|---|
| Do KM4 nie dostaliśmy adresu ani klucza API prowadzącego i drugiej grupy. Punkty za dwa obce API mogą przepaść. | Dostawca z konfiguracji (`ConfigurableHttpProvider`) jest gotowy i przetestowany na atrapie HTTP. Włączenie to jedno polecenie (`scripts/azure/enable-provider.sh`). Jak dane dojdą nawet w dniu oddania, podpinamy bez wdrożenia kodu. |
| Maile idą z domeny Azure managed (`azurecomm.net`), więc mogą wpadać do spamu, a limit to 5 maili na minutę i 10 na godzinę. | Na demo podajemy we wniosku własny adres i sprawdzamy też spam. Limit starcza na dwa pełne wynajmy w godzinie, reszta maili czeka w kolejce i dochodzi później. Własna domena to zmiana samej konfiguracji ACS. |
| Testy E2E po wdrożeniu zależą od Azure (zimny start App Service, sieć agenta). Czerwony etap E2E nie zawsze znaczy błąd w kodzie. | Jedna ponowna próba w CI, limit 60 sekund na test, raport HTML ze zrzutem ekranu jako artefakt. Te same testy przechodzą wcześniej na mocku, więc widać, czy problem jest w kodzie, czy w środowisku. |
| Zapora Azure SQL wpuszcza tylko dodane adresy IP, a nasze adresy się zmieniają. | Aplikacje łączą się przez regułę dla usług Azure, więc demo nie zależy od zapory. Podgląd bazy z portalu wymaga dodania bieżącego IP, robimy to przed demo. |
| Kredyt Azure for Students się kończy albo subskrypcja wygasa przed oceną. | Sprawdzamy stan kredytu przed demo. Plan B to `docker compose up` lokalnie, opisany w README. |
