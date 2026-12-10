# Decisions & risks (KM3, 10.12.2026)

## Decyzja 1: obce API podpinamy konfiguracją, nie nową klasą

Kontekst: na KM3 mamy połączyć się z API prowadzącego i z API drugiej grupy. Każde API ma trochę inny kształt, a my nie znamy ich jeszcze na pewno. Pisanie osobnej klasy na każde z nich byłoby wolne i trzeba by czekać na ich dokumentację.

Decyzja: jest jeden `ConfigurableHttpProvider` (backend/Broker.Api/Providers/Generic). Ścieżki, metody HTTP, uwierzytelnienie i nazwy pól bierze z sekcji `Providers:<Klucz>` w konfiguracji. Domyślne wartości są takie jak w naszym API, więc jak obce API ma podobny kształt, wystarczy adres, klucz i `Enabled = true`. Nowej klasy piszemy tylko, gdy mapowanie nie wystarczy. Sekcje `Providers:Lecturer` i `Providers:OtherGroup` są gotowe i wyłączone.

Konsekwencje: podpięcie nowej wypożyczalni to zmiana w App Settings, bez wdrożenia nowego kodu. Opis w docs/podpiecie-zewnetrznego-api.md.

## Decyzja 2: wynajem i zwrot przez kolejkę Service Bus z Workerem

Kontekst: potwierdzenie wynajmu i obsługa po zgłoszeniu zwrotu nie muszą blokować żądania klienta. Jak coś padnie, nie chcemy gubić wniosków.

Decyzja: API wrzuca wniosek do kolejki Service Bus (`rental-requests`), a osobny CarRental.Worker go odbiera i potwierdza. Błąd to Abandon i ponowna próba, po kilku próbach dead-letter. Worker co minutę zbiera też wnioski, które czekają za długo. Bez connection stringa do Service Bus działa proces w tle w samym API (ta sama logika w RentalConfirmationProcessor), więc lokalnie i w testach nic nie trzeba stawiać.

Konsekwencje: jeden plan App Service na trzy aplikacje mieści się w kredytach studenckich. Logika potwierdzania jest wspólna, Worker linkuje te pliki w swoim csproj.

## Decyzja 3: faktury PDF poza zakresem KM3

Kontekst: arkusz wymienia fakturę w mailu po zwrocie i równoległe operacje przy fakturach. To duży kawałek (generowanie PDF, nowa paczka, nowy mail).

Decyzja: na KM3 faktur PDF nie robimy. Zwrot kończy się statusem Completed, załącznik pracownika (zdjęcie albo PDF stanu auta) ląduje w prywatnym kontenerze Blob, a klient dostaje mail o zakończeniu zwrotu. Fakturę PDF zostawiamy na KM4, bo nie zmienia przepływu, a tylko dokłada dokument.

Konsekwencje: równoległość (Task.WhenAll) pokazujemy tam, gdzie już jest, czyli w równoległym odpytywaniu dostawców z limitem czasu. Fakturę dopisujemy później bez zmian w modelu.

## Najważniejsze ryzyka

| Ryzyko | Mitygacja |
|---|---|
| Nie mamy jeszcze kontraktu API prowadzącego ani drugiej grupy (adres, klucz, Swagger). Bez tego nie ruszymy prawdziwej integracji. | Kod jest gotowy, włączenie to sama konfiguracja. Poprosiliśmy o dane. Jak nie dojdą na czas, na demo pokazujemy drugiego dostawcę na naszym API z osobnym kluczem jako atrapę i mówimy, że czekamy na kontrakt. |
| Test Plans w ADO wymagają licencji, której możemy nie mieć. | Przypadki testowe TC1-TC12 są gotowe jako treść. Jak prowadzący da trial, zakładamy Test Plan "KM3". Jak nie, zostajemy przy przypadkach i zapisujemy to jako ryzyko. |
| Jeden agent w pipeline, buildy idą po kolei. Przy końcu sprintu kolejka może rosnąć. | Wdrażamy z main rzadziej i większymi porcjami. Zielony build przed każdym PR. |
| Logowanie w aplikacji stoi na osobnym tenancie Entra (carrentalsjkm) z jednym kontem admina. Zgubione hasło blokuje zmiany w użytkownikach. | Konta testowe i sekrety są w carrentals-secrets.env. Dostęp do zasobów Azure mają już wszyscy przez IAM. Do Entra dopisujemy konta zespołu jako adminów, żeby nie zależeć od jednego hasła. |
| Pokrycie testami po dołożeniu scenariuszy nie może spaść poniżej progu. | Próg jest w zmiennej pipeline. Doszły dwa testy scenariuszowe (wycena do Confirmed, zwrot do Completed). Progu nie wyłączamy. |
