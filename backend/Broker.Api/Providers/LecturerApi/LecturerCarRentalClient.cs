using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Broker.Api.Contracts;
using Broker.Api.Providers.Generic;

namespace Broker.Api.Providers.LecturerApi;

/// <summary>
/// Adapter do API prowadzącego (MiNI.RentApp). Ma własną klasę, bo samo mapowanie pól nie wystarcza:
/// logowanie to OAuth2 (client credentials), wycena idzie po id auta i liczbie dni, wynajem trzeba osobno
/// zaakceptować, a do statusu wynajmu potrzebne są dwa identyfikatory (oferty i wynajmu).
/// Ustawienia: sekcja Providers:Lecturer z Type = Lecturer (BaseUrl, Auth:TokenUrl, Auth:ClientId, Auth:ClientSecret, Auth:Scope).
/// Błędy tak jak w pozostałych adapterach: odmowa to ProviderRejectedException, awaria to HttpRequestException albo JsonException.
/// </summary>
public sealed class LecturerCarRentalClient(
    string key,
    GenericProviderOptions settings,
    HttpClient http,
    OAuthTokenCache tokens,
    TimeProvider clock,
    ILogger<LecturerCarRentalClient> logger) : ICarRentalProvider
{
    /// <summary>Wartość Type w sekcji Providers:&lt;Klucz&gt;, która włącza ten adapter.</summary>
    public const string LecturerType = "Lecturer";

    private const string DefaultCurrency = "PLN";
    private const int OfferValidityMinutes = 10;

    // Oferta w Brokerze to "<id oferty>@<data startu>", bo API prowadzącego chce daty startu dopiero przy wynajmie.
    private const char OfferSeparator = '@';

    // Wynajem w Brokerze to "<id oferty>|<id wynajmu>", bo status wynajmu wymaga obu identyfikatorów.
    private const char RentalSeparator = '|';

    private static readonly int[] RejectCodes = [400, 404, 409, 422];

    // Czy pole price to cena za cały okres (true), czy za dobę (false). Swagger tego nie mówi,
    // więc sprawdzamy raz przy pierwszej wycenie dłuższej niż dzień i zapamiętujemy dla danego adresu.
    private static readonly ConcurrentDictionary<string, bool> PriceIsTotal = new(StringComparer.OrdinalIgnoreCase);

    public string Key { get; } = key;

    public string Code { get; } = ConfigurableHttpProvider.ResolveCode(key, settings);

    public string DisplayName => string.IsNullOrWhiteSpace(settings.DisplayName) ? Key : settings.DisplayName;

    public bool IsEnabled => settings.Enabled ?? false;

    public bool IsConfigured => settings.IsConfigured;

    /// <summary>Nazwa HttpClienta w IHttpClientFactory dla danej sekcji.</summary>
    public static string HttpClientName(string key) => $"provider-lecturer:{key}";

    public async Task<IReadOnlyList<ProviderCar>> GetCarsAsync(CancellationToken cancellationToken)
    {
        // Lista aut jest publiczna, ale token nie przeszkadza i sprawdza przy okazji dane logowania
        return await SendAsync(HttpMethod.Get, "vehicles", body: null, cancellationToken, async (response, ct) =>
        {
            await EnsureSuccessAsync(response, ct);
            using var document = await ReadJsonAsync(response, ct);
            var list = JsonPath.Find(document.RootElement, "vehicles");
            if (list is not { ValueKind: JsonValueKind.Array } array)
            {
                throw new JsonException($"{DisplayName}: w odpowiedzi nie ma listy aut (vehicles).");
            }

            var cars = new List<ProviderCar>();
            foreach (var item in array.EnumerateArray())
            {
                var id = JsonPath.AsString(JsonPath.Find(item, "id"));
                var make = JsonPath.AsString(JsonPath.Find(item, "brandName"));
                var model = JsonPath.AsString(JsonPath.Find(item, "modelName"));
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(make) || string.IsNullOrWhiteSpace(model))
                {
                    continue;
                }

                // API nie podaje miasta, więc Location jest puste i auto pasuje do każdego miasta
                cars.Add(new ProviderCar(id, make.Trim(), model.Trim(), JsonPath.AsInt(JsonPath.Find(item, "year")) ?? 0, null, true));
            }

            return (IReadOnlyList<ProviderCar>)cars;
        });
    }

    public async Task<ProviderCar?> GetCarAsync(string carId, CancellationToken cancellationToken)
    {
        // API nie ma szczegółów jednego auta, więc szukamy go na liście
        var cars = await GetCarsAsync(cancellationToken);
        return cars.FirstOrDefault(c => string.Equals(c.CarId, carId, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<ProviderQuote> CreateOfferAsync(OfferQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var days = Math.Max(1, query.EndDate.DayNumber - query.StartDate.DayNumber);
        var price = await GetPriceAsync(query, days, cancellationToken);

        decimal total;
        decimal daily;
        if (days == 1)
        {
            total = price.Price;
            daily = price.Price;
        }
        else
        {
            var isTotal = await IsPriceTotalAsync(query, days, price.Price, cancellationToken);
            total = isTotal ? price.Price : price.Price * days;
            daily = isTotal ? Math.Round(price.Price / days, 2, MidpointRounding.AwayFromZero) : price.Price;
        }

        var offerId = $"{price.QuoteId}{OfferSeparator}{query.StartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";
        return new ProviderQuote(
            offerId,
            query.CarId,
            daily,
            0m, // API prowadzącego nie rozdziela ubezpieczenia
            total,
            price.Currency,
            query.StartDate,
            query.EndDate,
            days,
            price.ExpiresAtUtc);
    }

    public async Task<ProviderRental> CreateRentalAsync(RentalOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);

        var (quoteId, startDate) = SplitOfferId(order.OfferId);
        var midnight = startDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T00:00:00";

        try
        {
            return await RentAsync(quoteId, midnight, cancellationToken);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.InternalServerError)
        {
            // Swagger mówi tylko "date-time". Data bez strefy działa (sprawdzone 24.12.2026), a na datę z "Z" serwer
            // odpowiadał 500. Gdyby po ich zmianie było odwrotnie, próbujemy raz ze strefą.
            // Podwójnego wynajmu z tego nie będzie: druga próba na wynajętej już ofercie dostaje 409.
            logger.LogWarning("Wypożyczalnia {Provider} zwróciła 500 na wynajem, ponawiam z datą ze strefą.", Code);
            return await RentAsync(quoteId, midnight + "Z", cancellationToken);
        }
    }

    private async Task<ProviderRental> RentAsync(string quoteId, string startDate, CancellationToken cancellationToken)
    {
        var body = new JsonObject { ["startDate"] = startDate };

        return await SendAsync(HttpMethod.Post, $"vehicles/Quote/{Esc(quoteId)}/Rent", body, cancellationToken, async (response, ct) =>
        {
            await ThrowIfRejectedAsync(response, "Wypożyczalnia odrzuciła wniosek o wynajem.", ct);
            await EnsureSuccessAsync(response, ct);
            using var document = await ReadJsonAsync(response, ct);
            var rentId = JsonPath.AsString(JsonPath.Find(document.RootElement, "rentId"));
            if (string.IsNullOrWhiteSpace(rentId))
            {
                throw new JsonException($"{DisplayName}: odpowiedź na wynajem nie ma rentId.");
            }

            var (status, reason) = MapStatus(JsonPath.Find(document.RootElement, "status"));
            return new ProviderRental($"{quoteId}{RentalSeparator}{rentId}", status, reason);
        });
    }

    public async Task<ProviderRental?> GetRentalAsync(string rentalId, CancellationToken cancellationToken)
    {
        var (quoteId, rentId) = SplitRentalId(rentalId);
        var process = await GetProcessAsync(quoteId, rentId, cancellationToken);
        if (process is null)
        {
            return null;
        }

        // Wypożyczalnia czeka na decyzję klienta. Klient kliknął już "Wynajmij" w Brokerze, więc akceptujemy za niego.
        if (process.Value.WaitsForDecision && !string.IsNullOrWhiteSpace(process.Value.AcceptCode))
        {
            var accepted = await AcceptAsync(quoteId, rentId, process.Value.AcceptCode, cancellationToken);
            if (accepted)
            {
                process = await GetProcessAsync(quoteId, rentId, cancellationToken) ?? process;
            }
        }

        return new ProviderRental(rentalId, process.Value.Status, process.Value.Reason);
    }

    public async Task<ProviderRental> RequestReturnAsync(string rentalId, string email, CancellationToken cancellationToken)
    {
        var (_, rentId) = SplitRentalId(rentalId);
        return await SendAsync(HttpMethod.Post, $"vehicles/Return/{Esc(rentId)}", body: null, cancellationToken, async (response, ct) =>
        {
            await ThrowIfRejectedAsync(response, "Wypożyczalnia nie przyjęła zwrotu.", ct);
            await EnsureSuccessAsync(response, ct);

            // U prowadzącego zwrot kończy wynajem od razu, nie ma osobnego odbioru przez pracownika
            return new ProviderRental(rentalId, RentalStatus.Completed);
        });
    }

    // ---------- Wycena ----------

    private async Task<PriceResult> GetPriceAsync(OfferQuery query, int days, CancellationToken cancellationToken)
    {
        var body = new JsonObject
        {
            ["age"] = query.Age,
            ["yearsOfHavingDriverLicense"] = query.LicenseYears,
            ["rentDuration"] = days,
            ["location"] = query.Location
        };

        return await SendAsync(HttpMethod.Post, $"vehicle/{Esc(query.CarId)}/GetPrice", body, cancellationToken, async (response, ct) =>
        {
            await ThrowIfRejectedAsync(response, "Wypożyczalnia odrzuciła zapytanie o cenę.", ct);
            await EnsureSuccessAsync(response, ct);
            using var document = await ReadJsonAsync(response, ct);
            var root = document.RootElement;

            var price = JsonPath.AsDecimal(JsonPath.Find(root, "price"));
            // W Swaggerze pole nazywa się quotaId (literówka), na wszelki wypadek czytamy też quoteId
            var quoteId = JsonPath.AsString(JsonPath.Find(root, "quotaId")) ?? JsonPath.AsString(JsonPath.Find(root, "quoteId"));
            if (price is null || string.IsNullOrWhiteSpace(quoteId))
            {
                throw new JsonException($"{DisplayName}: odpowiedź z wyceną nie ma ceny albo numeru oferty.");
            }

            var currency = JsonPath.AsString(JsonPath.Find(root, "currency"));
            var now = clock.GetUtcNow().UtcDateTime;
            var expires = JsonPath.AsUtcDateTime(JsonPath.Find(root, "expiredAt"));
            if (expires is null || expires <= now)
            {
                expires = now.AddMinutes(OfferValidityMinutes);
            }

            return new PriceResult(price.Value, string.IsNullOrWhiteSpace(currency) ? DefaultCurrency : currency.Trim(), quoteId, expires.Value);
        });
    }

    /// <summary>
    /// Ustala, czy price to cena za cały okres. Pytamy o to samo auto na jeden dzień i porównujemy:
    /// cena za okres rośnie z liczbą dni, cena za dobę zostaje podobna.
    /// </summary>
    private async Task<bool> IsPriceTotalAsync(OfferQuery query, int days, decimal priceForPeriod, CancellationToken cancellationToken)
    {
        var cacheKey = settings.BaseUrl ?? Key;
        if (PriceIsTotal.TryGetValue(cacheKey, out var known))
        {
            return known;
        }

        var oneDay = await GetPriceAsync(query, 1, cancellationToken);
        if (oneDay.Price <= 0)
        {
            return true;
        }

        var isTotal = IsTotalPrice(oneDay.Price, priceForPeriod, days);
        PriceIsTotal[cacheKey] = isTotal;
        logger.LogInformation("Wypożyczalnia {Provider}: pole price to cena {Kind}.", Code, isTotal ? "za cały okres" : "za dobę");
        return isTotal;
    }

    /// <summary>Próg w połowie drogi między "taka sama cena" a "cena razy liczba dni".</summary>
    internal static bool IsTotalPrice(decimal priceForOneDay, decimal priceForPeriod, int days) =>
        priceForPeriod >= priceForOneDay * (1 + ((days - 1) * 0.5m));

    /// <summary>Tylko do testów: zapomina, co ustaliliśmy o cenie.</summary>
    internal static void ResetPriceDetection() => PriceIsTotal.Clear();

    // ---------- Wynajem ----------

    private async Task<ProcessData?> GetProcessAsync(string quoteId, string rentId, CancellationToken cancellationToken)
    {
        return await SendAsync<ProcessData?>(HttpMethod.Get, $"vehicles/Quote/{Esc(quoteId)}/Rent/{Esc(rentId)}", body: null, cancellationToken, async (response, ct) =>
        {
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            await EnsureSuccessAsync(response, ct);
            using var document = await ReadJsonAsync(response, ct);
            var root = document.RootElement;
            var raw = JsonPath.Find(root, "status");
            var (status, reason) = MapStatus(raw);
            var code = ReadCode(JsonPath.AsString(JsonPath.Find(root, "acceptanceLink")));
            return new ProcessData(status, reason, IsWaiting(raw), code);
        });
    }

    private async Task<bool> AcceptAsync(string quoteId, string rentId, string code, CancellationToken cancellationToken)
    {
        try
        {
            // Adres składamy sami z BaseUrl i kodu. Linku z odpowiedzi nie otwieramy, żeby nie wysłać tokena pod obcy adres.
            var path = $"vehicles/Quote/{Esc(quoteId)}/Rent/{Esc(rentId)}/Accept?code={Esc(code)}";
            return await SendAsync(HttpMethod.Get, path, body: null, cancellationToken, (response, _) =>
            {
                if (!response.IsSuccessStatusCode)
                {
                    logger.LogWarning("Wypożyczalnia {Provider} nie przyjęła akceptacji wynajmu ({Status}).", Code, (int)response.StatusCode);
                }

                return Task.FromResult(response.IsSuccessStatusCode);
            });
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning(ex, "Nie udało się zaakceptować wynajmu u {Provider}.", Code);
            return false;
        }
    }

    /// <summary>Kod akceptacji z parametru code w linku od wypożyczalni.</summary>
    internal static string? ReadCode(string? link)
    {
        if (string.IsNullOrWhiteSpace(link))
        {
            return null;
        }

        var question = link.IndexOf('?', StringComparison.Ordinal);
        if (question < 0)
        {
            return null;
        }

        foreach (var pair in link[(question + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            if (parts.Length == 2 && string.Equals(parts[0], "code", StringComparison.OrdinalIgnoreCase))
            {
                var value = Uri.UnescapeDataString(parts[1]);
                return Guid.TryParse(value, out _) ? value : null;
            }
        }

        return null;
    }

    /// <summary>
    /// Statusy procesu wynajmu u prowadzącego: InProgress i WaitingForDecision to u nas Pending,
    /// Completed to potwierdzony wynajem, Expired i Rejected to odrzucenie. Status może przyjść jako tekst albo liczba.
    /// </summary>
    internal static (RentalStatus Status, string? Reason) MapStatus(JsonElement? raw)
    {
        return Normalize(raw) switch
        {
            "completed" or "2" => (RentalStatus.Confirmed, null),
            "expired" or "3" => (RentalStatus.Rejected, "Wynajem nie został potwierdzony na czas."),
            "rejected" or "4" => (RentalStatus.Rejected, "Wypożyczalnia odrzuciła wynajem."),
            _ => (RentalStatus.Pending, null)
        };
    }

    private static bool IsWaiting(JsonElement? raw) => Normalize(raw) is "waitingfordecision" or "1";

    private static string Normalize(JsonElement? raw) => raw?.ValueKind switch
    {
        JsonValueKind.String => (raw.Value.GetString() ?? string.Empty).Trim().ToLowerInvariant(),
        JsonValueKind.Number => raw.Value.GetRawText(),
        _ => string.Empty
    };

    private static (string QuoteId, DateOnly StartDate) SplitOfferId(string offerId)
    {
        var parts = (offerId ?? string.Empty).Split(OfferSeparator);
        if (parts.Length == 2
            && Guid.TryParse(parts[0], out _)
            && DateOnly.TryParseExact(parts[1], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start))
        {
            return (parts[0], start);
        }

        throw new ProviderRejectedException("Nieprawidłowy numer oferty wypożyczalni.", StatusCodes.Status400BadRequest);
    }

    private static (string QuoteId, string RentId) SplitRentalId(string rentalId)
    {
        var parts = (rentalId ?? string.Empty).Split(RentalSeparator);
        if (parts.Length == 2 && Guid.TryParse(parts[0], out _) && Guid.TryParse(parts[1], out _))
        {
            return (parts[0], parts[1]);
        }

        throw new ProviderRejectedException("Nieprawidłowy numer wynajmu wypożyczalni.", StatusCodes.Status404NotFound);
    }

    // ---------- HTTP ----------

    /// <summary>Żądanie z tokenem OAuth2 i limitem TimeoutSeconds. Przy 401 bierze nowy token i próbuje raz jeszcze.</summary>
    private async Task<T> SendAsync<T>(
        HttpMethod method,
        string path,
        JsonObject? body,
        CancellationToken cancellationToken,
        Func<HttpResponseMessage, CancellationToken, Task<T>> read)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));

        try
        {
            for (var attempt = 1; ; attempt++)
            {
                using var request = new HttpRequestMessage(method, BuildUri(path));
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                if (body is not null)
                {
                    request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
                }

                var token = await tokens.GetTokenAsync(Key, settings.Auth, timeout.Token);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

                using var response = await http.SendAsync(request, timeout.Token);
                if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 1)
                {
                    tokens.Invalidate(Key, settings.Auth);
                    continue;
                }

                return await read(response, timeout.Token);
            }
        }
        catch (OperationCanceledException ex) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Wypożyczalnia {Provider} nie odpowiedziała w {Seconds} s.", Code, settings.TimeoutSeconds);
            throw new TaskCanceledException($"{DisplayName}: brak odpowiedzi w {settings.TimeoutSeconds} s.", new TimeoutException(ex.Message, ex));
        }
    }

    private Uri BuildUri(string path)
    {
        var baseUri = new Uri((settings.BaseUrl ?? string.Empty).TrimEnd('/') + "/");
        return new Uri(baseUri, path.TrimStart('/'));
    }

    private static string Esc(string value) => Uri.EscapeDataString(value);

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        return JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "null" : text);
    }

    private static async Task ThrowIfRejectedAsync(HttpResponseMessage response, string fallback, CancellationToken cancellationToken)
    {
        var code = (int)response.StatusCode;
        if (!RejectCodes.Contains(code))
        {
            return;
        }

        throw new ProviderRejectedException(await ReadMessageAsync(response, fallback, cancellationToken), code);
    }

    private async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var message = await ReadMessageAsync(response, response.ReasonPhrase ?? "Błąd", cancellationToken);
        throw new HttpRequestException($"{DisplayName} zwróciło {(int)response.StatusCode}: {message}", null, response.StatusCode);
    }

    /// <summary>Komunikat z ProblemDetails (detail, title) albo domyślny.</summary>
    private static async Task<string> ReadMessageAsync(HttpResponseMessage response, string fallback, CancellationToken cancellationToken)
    {
        try
        {
            using var document = await ReadJsonAsync(response, cancellationToken);
            foreach (var field in new[] { "detail", "title", "message" })
            {
                var text = JsonPath.AsString(JsonPath.Find(document.RootElement, field));
                if (!string.IsNullOrWhiteSpace(text))
                {
                    return text;
                }
            }
        }
        catch (JsonException)
        {
            // Odpowiedź nie jest JSON-em, zostaje komunikat domyślny
        }

        return fallback;
    }

    private readonly record struct PriceResult(decimal Price, string Currency, string QuoteId, DateTime ExpiresAtUtc);

    private readonly record struct ProcessData(RentalStatus Status, string? Reason, bool WaitsForDecision, string? AcceptCode);
}
