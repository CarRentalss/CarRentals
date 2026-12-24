# Sprawdza na działającej stronie wszystko, co da się sprawdzić bez logowania.
# Tylko czyta i wycenia: nie składa wniosków, nie zgłasza zwrotów i niczego nie usuwa.
# Wycena zapisuje w bazie ofertę ważną 10 minut, tak jak przy zwykłym wejściu na stronę auta.
#
# Uruchomienie z katalogu repo (Windows PowerShell 5.1 albo nowszy):
#   powershell -ExecutionPolicy Bypass -File .\scripts\test-wszystkiego.ps1
#   powershell -ExecutionPolicy Bypass -File .\scripts\test-wszystkiego.ps1 -BrokerUrl http://localhost:5100 -ApiUrl http://localhost:5080
#
# Endpointy dla brokera innej grupy wymagają klucza. Podajemy go tylko w zmiennej środowiskowej,
# żeby nie został w historii poleceń ani w pliku. Read-Host bierze go bez pokazywania na ekranie:
#   $k = Read-Host 'Klucz' -AsSecureString
#   $env:CARRENTAL_PARTNER_KEY = (New-Object System.Net.NetworkCredential('', $k)).Password
#   ... uruchomienie skryptu ...
#   Remove-Item Env:CARRENTAL_PARTNER_KEY
#
# Cały proces z wynajmem (lokalnie, docker compose) sprawdza scripts\smoke-test.ps1.
# Wynik: tabela na ekranie i w pliku, kod wyjścia 1, gdy coś nie działa.

param(
    [string]$BrokerUrl = 'https://app-carrentals-broker.azurewebsites.net',
    [string]$ApiUrl = 'https://app-carrentals-api.azurewebsites.net',
    [string]$Log = (Join-Path $PSScriptRoot 'test-wszystkiego.log')
)

$ErrorActionPreference = 'Continue'
$Log = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Log)
$BrokerUrl = $BrokerUrl.TrimEnd('/')
$ApiUrl = $ApiUrl.TrimEnd('/')
$brokerIsLocal = $BrokerUrl -match '^http://(localhost|127\.0\.0\.1)(:|$)'
$apiIsLocal = $ApiUrl -match '^http://(localhost|127\.0\.0\.1)(:|$)'

# Klucz idzie do curl przez wejście standardowe, więc nie widać go na liście procesów
$partnerKey = "$env:CARRENTAL_PARTNER_KEY".Trim()
$OutputEncoding = New-Object System.Text.ASCIIEncoding

# W PowerShell 5.1 samo "curl" to Invoke-WebRequest, dlatego curl.exe (jest w Windows 10 i 11)
$curl = 'curl'
if (Get-Command 'curl.exe' -ErrorAction SilentlyContinue) { $curl = 'curl.exe' }

$inv = [System.Globalization.CultureInfo]::InvariantCulture
$randomId = [guid]::NewGuid().ToString()
$results = New-Object System.Collections.ArrayList
$area = ''

# ---------- Pomocnicze ----------

function Add-Result([string]$name, [string]$status, [string]$details) {
    $row = New-Object PSObject -Property @{ Obszar = $script:area; Test = $name; Wynik = $status; Szczegoly = $details }
    [void]$script:results.Add($row)
    $color = 'Green'
    if ($status -eq 'BLAD') { $color = 'Red' }
    if ($status -eq 'POMINIETO') { $color = 'Yellow' }
    $line = "{0,-10} {1}" -f $status, $name
    if ($details) { $line = "$line ($details)" }
    Write-Host $line -ForegroundColor $color
}

function Check([string]$name, [bool]$ok, [string]$details = '') {
    if ($ok) { Add-Result $name 'OK' $details } else { Add-Result $name 'BLAD' $details }
}

function Skip([string]$name, [string]$details) { Add-Result $name 'POMINIETO' $details }

function Start-Area([string]$name) {
    $script:area = $name
    Write-Host ''
    Write-Host "=== $name ==="
}

# Jedno żądanie. Zwraca kod HTTP (0 = brak połączenia), czas w ms, nagłówki, treść i rozmiar.
# PowerShell 5.1 przy kodach 4xx rzuca wyjątek z Invoke-WebRequest, dlatego używamy curl.
function Call([string]$method, [string]$url, [string[]]$headers = @(), [string]$body = '', [string]$key = '', [string[]]$extra = @()) {
    $bodyFile = [System.IO.Path]::GetTempFileName()
    $headFile = [System.IO.Path]::GetTempFileName()
    $sendFile = [System.IO.Path]::GetTempFileName()
    try {
        $curlArgs = @('-s', '--max-time', '60', '-o', $bodyFile, '-D', $headFile, '-w', '%{http_code} %{time_total} %{size_download}', '-X', $method)
        foreach ($h in $headers) { $curlArgs += @('-H', $h) }
        if ($body) {
            # WriteAllText zapisuje UTF-8 bez BOM
            [System.IO.File]::WriteAllText($sendFile, $body)
            $curlArgs += @('-H', 'Content-Type: application/json', '--data-binary', "@$sendFile")
        }
        if ($extra.Count -gt 0) { $curlArgs += $extra }

        if ($key) {
            $escaped = $key.Replace('\', '\\').Replace('"', '\"')
            $curlArgs += @('-K', '-', $url)
            $out = ('header = "x-api-key: ' + $escaped + '"') | & $curl @curlArgs
        }
        else {
            $curlArgs += $url
            $out = & $curl @curlArgs
        }

        $code = 0; $ms = 0; $size = 0
        $parts = @("$out".Trim() -split '\s+')
        if ($parts.Count -ge 3) {
            $code = [int]$parts[0]
            $ms = [int]([double]::Parse($parts[1].Replace(',', '.'), $inv) * 1000)
            $size = [long][double]::Parse($parts[2].Replace(',', '.'), $inv)
        }

        # Nazwy nagłówków w HTTP/2 są małymi literami, a klucze w @{} nie zależą od wielkości liter
        $head = @{}
        foreach ($line in @(Get-Content $headFile -ErrorAction SilentlyContinue)) {
            $colon = $line.IndexOf(':')
            if ($colon -gt 0) { $head[$line.Substring(0, $colon).Trim()] = $line.Substring($colon + 1).Trim() }
        }
        $text = [System.IO.File]::ReadAllText($bodyFile, [System.Text.Encoding]::UTF8)
        return New-Object PSObject -Property @{ Code = $code; Ms = $ms; Size = $size; Head = $head; Body = $text }
    }
    finally {
        Remove-Item $bodyFile, $headFile, $sendFile -ErrorAction SilentlyContinue
    }
}

function Json([string]$text) {
    try { return (ConvertFrom-Json -InputObject $text) } catch { return $null }
}

# Tablica z JSON-a element po elemencie (PowerShell 5.1 i 7 zwracają ją z ConvertFrom-Json inaczej)
function JsonList([string]$text) {
    $parsed = Json $text
    foreach ($item in $parsed) { $item }
}

function Utc($value) {
    if ($value -is [datetime]) { return $value.ToUniversalTime() }
    $styles = [System.Globalization.DateTimeStyles]'AdjustToUniversal, AssumeUniversal'
    return [datetime]::Parse("$value", $inv, $styles)
}

function Day([int]$offset) { return (Get-Date).AddDays($offset).ToString('yyyy-MM-dd', $inv) }

function CarKeys($items) { return (@($items | ForEach-Object { "$($_.provider)/$($_.carId)" }) -join ',') }

function CheckHeader([string]$name, $response, [string]$header, [string]$expected, [string]$hint = '') {
    $value = "$($response.Head[$header])"
    $details = "$header`: $value"
    if (-not $value) { $details = "brak nagłówka $header" }
    $ok = $value -match $expected
    if (-not $ok -and $hint) { $details = "$details. $hint" }
    Check $name $ok $details
}

# Podsumowanie na ekranie i w pliku, a potem koniec z kodem 0 albo 1
function Complete-Test {
    $bad = @($results | Where-Object { $_.Wynik -eq 'BLAD' })
    $good = @($results | Where-Object { $_.Wynik -eq 'OK' })
    $left = @($results | Where-Object { $_.Wynik -eq 'POMINIETO' })
    $summary = "OK: $($good.Count), BLAD: $($bad.Count), POMINIETO: $($left.Count)"

    Write-Host ''
    Write-Host '=== Podsumowanie ==='
    $results | Select-Object Wynik, Obszar, Test | Format-Table -AutoSize | Out-String -Width 160 | Write-Host
    if ($bad.Count -gt 0) {
        Write-Host 'Nie działa:' -ForegroundColor Red
        foreach ($b in $bad) { Write-Host "  $($b.Obszar): $($b.Test) ($($b.Szczegoly))" -ForegroundColor Red }
    }
    Write-Host $summary

    $table = $results | Select-Object Wynik, Obszar, Test, Szczegoly | Format-Table -AutoSize | Out-String -Width 400
    $tableLines = @($table -split "`r?`n" | ForEach-Object { $_.TrimEnd() } | Where-Object { $_ })
    $content = @("Test z $(Get-Date -Format 'yyyy-MM-dd HH:mm')", "Broker: $BrokerUrl", "Car Rental API: $ApiUrl", '') + $tableLines + @('', $summary)
    [System.IO.File]::WriteAllLines($Log, [string[]]$content, (New-Object System.Text.UTF8Encoding($true)))
    Write-Host "Wynik zapisany w $Log"

    if ($bad.Count -gt 0) { exit 1 }
    exit 0
}

# Limit w ms. Pierwsze żądanie rozgrzewa aplikację, potem trzy pomiary i środkowy wynik.
function CheckTime([string]$name, [string]$url, [int]$limit, [string]$key = '') {
    [void](Call GET $url @() '' $key)
    $times = @()
    for ($i = 0; $i -lt 3; $i++) {
        $answer = Call GET $url @() '' $key
        if ($answer.Code -ne 200) { Check $name $false "kod $($answer.Code)"; return }
        $times += $answer.Ms
    }
    $middle = @($times | Sort-Object)[1]
    Check $name ($middle -le $limit) "$middle ms, limit $limit ms, pomiary: $($times -join ', ')"
}

$csrf = 'X-CSRF: 1'
# Losowy termin, żeby nie trafiać zawsze na te same dni (auto może być wtedy zajęte)
$offset = Get-Random -Minimum 60 -Maximum 300
$start = Day $offset
$end = Day ($offset + 3)

Write-Host "Broker: $BrokerUrl"
Write-Host "Car Rental API: $ApiUrl"
if ($partnerKey) { Write-Host 'Klucz partnera: ustawiony' } else { Write-Host 'Klucz partnera: brak (CARRENTAL_PARTNER_KEY)' }

# Bez połączenia nie ma czego sprawdzać, a każde żądanie czekałoby do minuty
Start-Area 'Połączenie'
foreach ($base in @($BrokerUrl, $ApiUrl)) {
    $r = Call GET "$base/health"
    if ($r.Code -eq 0) {
        Check "połączenie z $base" $false 'serwer nie odpowiada, sprawdź adres i internet'
        Complete-Test
    }
    Check "połączenie z $base" $true "$($r.Ms) ms (pierwsze żądanie, może budzić aplikację)"
}

# ==================== Broker ====================

Start-Area 'Broker: stan i strona'

$r = Call GET "$BrokerUrl/health"
$health = Json $r.Body
Check 'health 200 i Healthy' ($r.Code -eq 200 -and $health.status -eq 'Healthy') "kod $($r.Code)"
Check 'health podaje wersję' ([bool]$health.version) "wersja $($health.version)"

$page = Call GET "$BrokerUrl/"
Check 'strona główna oddaje Reacta' ($page.Code -eq 200 -and $page.Body -match 'id="root"') "kod $($page.Code)"

$r = Call GET "$BrokerUrl/cars/our/1"
Check 'odświeżenie strony auta oddaje Reacta, a nie 404' ($r.Code -eq 200 -and $r.Body -match 'id="root"') "kod $($r.Code)"

$r = Call GET "$BrokerUrl/api/v1/nie-ma-takiego"
Check 'nieznany endpoint to 404 w JSON, a nie strona HTML' ($r.Code -eq 404 -and "$($r.Head['Content-Type'])" -match 'json') "kod $($r.Code), $($r.Head['Content-Type'])"

if ($brokerIsLocal) {
    Skip 'przekierowanie z http na https' 'lokalnie nie ma https'
}
else {
    $r = Call GET ($BrokerUrl -replace '^https:', 'http:')
    Check 'http przekierowuje na https' ($r.Code -ge 301 -and $r.Code -le 308 -and "$($r.Head['Location'])" -match '^https:') "kod $($r.Code), $($r.Head['Location'])"
}

Start-Area 'Broker: nagłówki, kompresja i cache'

CheckHeader 'X-Content-Type-Options' $page 'X-Content-Type-Options' '^nosniff$'
CheckHeader 'X-Frame-Options' $page 'X-Frame-Options' '^DENY$'
CheckHeader 'Referrer-Policy' $page 'Referrer-Policy' '^strict-origin-when-cross-origin$'
CheckHeader 'Content-Security-Policy' $page 'Content-Security-Policy' "default-src 'self'.*frame-ancestors 'none'"
if ($brokerIsLocal) { Skip 'HSTS' 'lokalnie nie ma https' }
else { CheckHeader 'HSTS' $page 'Strict-Transport-Security' 'max-age=\d+' }
CheckHeader 'index.html sprawdzany przy każdym wejściu' $page 'Cache-Control' 'no-cache'

$script1 = [regex]::Match($page.Body, '/assets/[^"]+\.js').Value
if ($script1) {
    $plain = Call GET "$BrokerUrl$script1"
    $packed = Call GET "$BrokerUrl$script1" @('Accept-Encoding: br, gzip')
    Check 'plik JS strony się pobiera' ($plain.Code -eq 200) "$script1, kod $($plain.Code)"
    CheckHeader 'plik JS jest w cache przeglądarki rok' $plain 'Cache-Control' 'max-age=31536000.*immutable'
    CheckHeader 'plik JS idzie skompresowany' $packed 'Content-Encoding' '^(br|gzip)$'
    Check 'kompresja zmniejsza plik JS co najmniej o połowę' ($packed.Size -gt 0 -and $packed.Size * 2 -le $plain.Size) "$($plain.Size) B, po kompresji $($packed.Size) B"
}
else {
    Check 'strona ma plik JS w /assets' $false 'nie znaleziono /assets/*.js w index.html'
}

Start-Area 'Klient: katalog aut'

$r = Call GET "$BrokerUrl/api/v1/cars?page=1&pageSize=5"
$first = Json $r.Body
$total = [int]$first.totalCount
$pages = [int]$first.totalPages
Check 'lista aut, najwyżej 5 na stronie' ($r.Code -eq 200 -and @($first.items).Count -gt 0 -and @($first.items).Count -le 5) "kod $($r.Code), aut razem $total"
Check 'liczba stron zgadza się z liczbą aut' ($pages -eq [math]::Ceiling([double]$total / 5)) "$total aut, $pages stron"
$missing = @($first.skippedProviders | ForEach-Object { $_.providerName }) -join ', '
Check 'wszystkie podłączone wypożyczalnie oddały katalog' ($r.Code -eq 200 -and -not $missing) "pominięte: $(if ($missing) { $missing } else { 'żadna' })"

if ($pages -ge 2) {
    $r = Call GET "$BrokerUrl/api/v1/cars?page=2&pageSize=5"
    $second = Json $r.Body
    Check 'druga strona ma inne auta' ($r.Code -eq 200 -and @($second.items).Count -gt 0 -and (CarKeys $second.items) -ne (CarKeys $first.items)) "kod $($r.Code)"
}
$r = Call GET "$BrokerUrl/api/v1/cars?page=9999&pageSize=5"
$last = Json $r.Body
Check 'strona za ostatnią jest pusta, bez błędu' ($r.Code -eq 200 -and @($last.items | Where-Object { $_ }).Count -eq 0 -and [int]$last.totalCount -eq $total) "kod $($r.Code)"
$r = Call GET "$BrokerUrl/api/v1/cars?pageSize=100"
Check 'za duża strona to 400' ($r.Code -eq 400 -and $r.Body -match 'pageSize') "kod $($r.Code)"

$r = Call GET "$BrokerUrl/api/v1/cars?pageSize=50"
$all = @((Json $r.Body).items | Where-Object { $_ })
$providers = @($all | ForEach-Object { $_.providerName } | Sort-Object -Unique)
Check 'katalog ma auta naszej wypożyczalni' (@($all | Where-Object { $_.provider -eq 'our' }).Count -gt 0) "wypożyczalnie: $($providers -join ', ')"

$r = Call GET "$BrokerUrl/api/v1/cars?make=toyota&pageSize=50"
$found = @((Json $r.Body).items | Where-Object { $_ })
Check 'filtr po marce, bez wielkości liter' ($found.Count -gt 0 -and @($found | Where-Object { $_.make -ne 'Toyota' }).Count -eq 0) "aut: $($found.Count)"
$r = Call GET "$BrokerUrl/api/v1/cars?make=Toyota&model=Corolla&pageSize=50"
$found = @((Json $r.Body).items | Where-Object { $_ })
Check 'filtr po marce i modelu' ($found.Count -gt 0 -and @($found | Where-Object { $_.model -ne 'Corolla' }).Count -eq 0) "aut: $($found.Count)"
$r = Call GET "$BrokerUrl/api/v1/cars?year=2023&pageSize=50"
$found = @((Json $r.Body).items | Where-Object { $_ })
Check 'filtr po roku' ($found.Count -gt 0 -and @($found | Where-Object { $_.year -ne 2023 }).Count -eq 0) "aut: $($found.Count)"
$r = Call GET "$BrokerUrl/api/v1/cars?location=Warszawa&pageSize=50"
$found = @((Json $r.Body).items | Where-Object { $_ })
Check 'filtr po mieście' ($found.Count -gt 0 -and @($found | Where-Object { $_.location -and $_.location -ne 'Warszawa' }).Count -eq 0) "aut: $($found.Count)"
$r = Call GET "$BrokerUrl/api/v1/cars?year=1991"
$none = Json $r.Body
Check 'filtr bez wyników to pusta lista, a nie błąd' ($r.Code -eq 200 -and [int]$none.totalCount -eq 0) "kod $($r.Code)"

$r = Call GET "$BrokerUrl/api/v1/cars/makes"
$makes = @(JsonList $r.Body)
$toyota = @($makes | Where-Object { $_.make -eq 'Toyota' })
Check 'marki z modelami' ($r.Code -eq 200 -and $toyota.Count -eq 1 -and @($toyota[0].models) -contains 'Corolla') "marek: $($makes.Count)"

$r = Call GET "$BrokerUrl/api/v1/cars/our/1"
$car = Json $r.Body
Check 'szczegóły auta' ($r.Code -eq 200 -and $car.make -and $car.model -and $car.year -and $car.location) "$($car.make) $($car.model) $($car.year), $($car.location)"
if ($car.imageUrl) {
    $r = Call GET $car.imageUrl
    Check 'zdjęcie auta się pobiera' ($r.Code -eq 200 -and "$($r.Head['Content-Type'])" -match '^image/') "kod $($r.Code), $([int]($r.Size / 1024)) KB"
}
else {
    Skip 'zdjęcie auta' 'API nie podaje imageUrl (Images__BaseUrl)'
}
$r = Call GET "$BrokerUrl/api/v1/cars/our/999999"
Check 'nieznane auto to 404' ($r.Code -eq 404) "kod $($r.Code)"
$r = Call GET "$BrokerUrl/api/v1/cars/nie-ma-takiej/1"
Check 'nieznana wypożyczalnia to 404' ($r.Code -eq 404) "kod $($r.Code)"

Start-Area 'Klient: wycena bez logowania'

$city = "$($car.location)"
function QuoteBody([string]$from, [string]$to, [string]$place) {
    return (ConvertTo-Json -Compress -InputObject @{
        provider = 'our'; carId = '1'; startDate = $from; endDate = $to; age = 30; licenseYears = 8; location = $place
    })
}

$r = Call POST "$BrokerUrl/api/v1/offers" @($csrf) (QuoteBody $start $end $city)
$quote = Json $r.Body
$offers = @($quote.offers | Where-Object { $_ })
$skipped = @($quote.skippedProviders | Where-Object { $_ })
$names = @($offers | ForEach-Object { $_.providerName }) -join ', '
$skippedText = @($skipped | ForEach-Object { "$($_.providerName): $($_.message)" }) -join '; '
Check 'wycena daje oferty' ($r.Code -eq 200 -and $offers.Count -gt 0) "kod $($r.Code), oferty: $names, pominięte: $(if ($skippedText) { $skippedText } else { 'brak' })"
Check 'wycena trwa mniej niż 15 s' ($r.Code -eq 200 -and $r.Ms -lt 15000) "$($r.Ms) ms"

$offer = @($offers | Where-Object { $_.provider -eq 'our' })[0]
if ($offer) {
    $sum = ([double]$offer.dailyPrice + [double]$offer.dailyInsurancePrice) * [int]$offer.days
    Check 'oferta ma cenę za dzień i ubezpieczenie, a suma się zgadza' ([double]$offer.dailyPrice -gt 0 -and [double]$offer.dailyInsurancePrice -gt 0 -and [math]::Abs($sum - [double]$offer.totalPrice) -lt 0.01) "$($offer.dailyPrice) + $($offer.dailyInsurancePrice) za dzień, $($offer.days) dni, razem $($offer.totalPrice) $($offer.currency)"
    # Czas liczymy względem zegara serwera, bo zegar komputera może się spieszyć albo spóźniać
    $serverNow = (Get-Date).ToUniversalTime()
    if ($r.Head['Date']) { $serverNow = Utc $r.Head['Date'] }
    $minutes = [math]::Round(((Utc $offer.expiresAt) - $serverNow).TotalMinutes, 1)
    # Próg 9,5, bo oferta powstaje, zanim odpowiedzą pozostałe wypożyczalnie
    Check 'oferta jest ważna 10 minut od wyceny' ($minutes -ge 9.5) "$minutes min przy odbiorze"

    $r = Call GET "$BrokerUrl/api/v1/offers/saved?ids=$($offer.quoteId)"
    $saved = @((Json $r.Body).offers | Where-Object { $_ })
    Check 'link do wyników oddaje tę samą ofertę' ($r.Code -eq 200 -and $saved.Count -eq 1 -and $saved[0].quoteId -eq $offer.quoteId -and $saved[0].totalPrice -eq $offer.totalPrice) "kod $($r.Code)"
}
else {
    Check 'jest oferta naszej wypożyczalni' $false $skippedText
}
$sorted = @($offers | ForEach-Object { [double]$_.totalPrice } | Sort-Object) -join ' '
Check 'oferty są od najtańszej' ($offers.Count -gt 0 -and $sorted -eq (@($offers | ForEach-Object { [double]$_.totalPrice }) -join ' ')) "ofert: $($offers.Count)"

$r = Call GET "$BrokerUrl/api/v1/offers/saved?ids=$randomId"
Check 'link z nieznanym numerem to 404' ($r.Code -eq 404) "kod $($r.Code)"
$r = Call GET "$BrokerUrl/api/v1/offers/saved?ids=zepsuty"
Check 'zepsuty link to 400' ($r.Code -eq 400) "kod $($r.Code)"

$r = Call POST "$BrokerUrl/api/v1/offers" @() (QuoteBody $start $end $city)
Check 'wycena bez X-CSRF to 400' ($r.Code -eq 400 -and $r.Body -match 'X-CSRF') "kod $($r.Code)"
$r = Call POST "$BrokerUrl/api/v1/offers" @($csrf) (ConvertTo-Json -Compress -InputObject @{ provider = 'our'; carId = '1'; startDate = $start; endDate = $end })
Check 'wycena bez danych kierowcy to 400 z nazwą pola' ($r.Code -eq 400 -and (Json $r.Body).errors.age) "kod $($r.Code)"
$r = Call POST "$BrokerUrl/api/v1/offers" @($csrf) (QuoteBody (Day (-5)) (Day 2) $city)
Check 'data w przeszłości to 400' ($r.Code -eq 400 -and (Json $r.Body).errors.startDate) "kod $($r.Code)"
$r = Call POST "$BrokerUrl/api/v1/offers" @($csrf) (QuoteBody $end $start $city)
Check 'koniec przed początkiem to 400' ($r.Code -eq 400 -and (Json $r.Body).errors.endDate) "kod $($r.Code)"
$r = Call POST "$BrokerUrl/api/v1/offers" @($csrf) (QuoteBody $start $end 'Zakopane')
$refused = @((Json $r.Body).skippedProviders | Where-Object { $_.provider -eq 'our' -and $_.reason -eq 'Rejected' })
Check 'złe miasto: nasza wypożyczalnia odmawia i podaje powód' ($r.Code -eq 200 -and $refused.Count -eq 1) "kod $($r.Code), $(if ($refused.Count) { $refused[0].message })"

Start-Area 'Dostęp bez sesji'

$r = Call GET "$BrokerUrl/api/v1/auth/me"
$me = Json $r.Body
Check 'auth/me mówi, że nikt nie jest zalogowany' ($r.Code -eq 200 -and $me.isAuthenticated -eq $false) "kod $($r.Code), tryb $($me.authMode)"
$r = Call GET "$BrokerUrl/api/v1/auth/login?returnUrl=/profile"
if ($me.authMode -eq 'Entra') {
    Check 'logowanie przekierowuje do Microsoft' ($r.Code -eq 302 -and "$($r.Head['Location'])" -match '^https://login\.microsoftonline\.com/') "kod $($r.Code)"
    $r = Call GET "$BrokerUrl/api/v1/auth/dev-login?name=test"
    Check 'logowanie bez hasła jest wyłączone (dev-login 404)' ($r.Code -eq 404) "kod $($r.Code)"
}
else {
    Skip 'logowanie przekierowuje do Microsoft' "tryb logowania: $($me.authMode)"
}

# Losowy numer, więc nawet przy zepsutej autoryzacji te żądania niczego nie zmienią
$json = '{}'
$protected = @(
    @('klient', 'GET', '/api/v1/profile', ''),
    @('klient', 'PUT', '/api/v1/profile', $json),
    @('klient', 'GET', '/api/v1/rentals', ''),
    @('klient', 'GET', "/api/v1/rentals/$randomId", ''),
    @('klient', 'POST', '/api/v1/rentals', $json),
    @('klient', 'POST', "/api/v1/rentals/$randomId/return", $json),
    @('pracownik', 'GET', '/api/v1/employee/rentals', ''),
    @('pracownik', 'GET', '/api/v1/employee/offers', ''),
    @('pracownik', 'GET', "/api/v1/employee/rentals/$randomId", ''),
    @('pracownik', 'GET', "/api/v1/employee/rentals/$randomId/attachment", '')
)
foreach ($p in $protected) {
    $r = Call $p[1] "$BrokerUrl$($p[2])" @($csrf) $p[3]
    Check "$($p[0]): $($p[1]) $($p[2] -replace $randomId, '{id}') bez sesji to 401" ($r.Code -eq 401) "kod $($r.Code)"
}
# Potwierdzenie zwrotu to formularz z plikiem, a nie JSON
$r = Call POST "$BrokerUrl/api/v1/employee/rentals/$randomId/confirm-return" @($csrf) '' '' @('-F', 'note=test')
Check 'pracownik: POST confirm-return bez sesji to 401' ($r.Code -eq 401) "kod $($r.Code)"
$r = Call POST "$BrokerUrl/api/v1/auth/logout" @() $json
Check 'wylogowanie bez X-CSRF to 400' ($r.Code -eq 400) "kod $($r.Code)"

$r = Call GET "$BrokerUrl/swagger/v1/swagger.json"
if ($r.Code -eq 200 -and "$($r.Head['Content-Type'])" -match 'json') {
    Check 'Swagger Brokera' ($r.Body -match '/api/v1/offers') "kod $($r.Code)"
}
else {
    Skip 'Swagger Brokera' 'wyłączony (Swagger__Enabled)'
}

# ==================== Car Rental API ====================

Start-Area 'Car Rental API: stan i opis'

$r = Call GET "$ApiUrl/health"
$health = Json $r.Body
Check 'health 200 i Healthy' ($r.Code -eq 200 -and $health.status -eq 'Healthy') "kod $($r.Code)"
Check 'health podaje wersję' ([bool]$health.version) "wersja $($health.version)"

$r = Call GET "$ApiUrl/swagger/index.html"
Check 'strona Swagger' ($r.Code -eq 200 -and $r.Body -match 'swagger') "kod $($r.Code)"
$r = Call GET "$ApiUrl/swagger/v1/swagger.json"
Check 'opis całego API ma panel pracownika' ($r.Code -eq 200 -and $r.Body -match '/api/v1/employee/rentals') "kod $($r.Code)"

$r = Call GET "$ApiUrl/swagger/partner/swagger.json"
$partner = Json $r.Body
$paths = @()
if ($partner.paths) { $paths = @($partner.paths.PSObject.Properties | ForEach-Object { $_.Name }) }
$expected = @('/api/v1/cars', '/api/v1/cars/{id}', '/api/v1/offers', '/api/v1/rentals', '/api/v1/rentals/{rentalId}', '/api/v1/rentals/{rentalId}/return')
$lacking = @($expected | Where-Object { $paths -notcontains $_ })
Check 'opis dla innej grupy ma 6 operacji' ($r.Code -eq 200 -and $lacking.Count -eq 0 -and $paths.Count -eq 6) "kod $($r.Code), ścieżek: $($paths.Count)"
Check 'opis dla innej grupy nie ma panelu pracownika' ($paths.Count -gt 0 -and @($paths | Where-Object { $_ -match 'employee' }).Count -eq 0) ''
Check 'opis dla innej grupy ma adres serwera i klucz x-api-key' ("$($partner.servers[0].url)" -eq $ApiUrl -and $r.Body -match 'x-api-key') "$($partner.servers[0].url)"

Start-Area 'Car Rental API: klucze i nagłówki'

$noKey = Call GET "$ApiUrl/api/v1/cars"
Check 'lista aut bez klucza to 401' ($noKey.Code -eq 401) "kod $($noKey.Code)"
$r = Call GET "$ApiUrl/api/v1/cars" @('x-api-key: to-nie-jest-klucz')
Check 'lista aut ze złym kluczem to 401' ($r.Code -eq 401) "kod $($r.Code)"
$r = Call POST "$ApiUrl/api/v1/offers" @() $json
Check 'oferta bez klucza to 401' ($r.Code -eq 401) "kod $($r.Code)"
$r = Call POST "$ApiUrl/api/v1/rentals" @() $json
Check 'wynajem bez klucza to 401' ($r.Code -eq 401) "kod $($r.Code)"
$r = Call GET "$ApiUrl/api/v1/rentals/$randomId"
Check 'status wynajmu bez klucza to 401' ($r.Code -eq 401) "kod $($r.Code)"
$r = Call GET "$ApiUrl/api/v1/employee/rentals"
Check 'panel pracownika bez tokena to 401' ($r.Code -eq 401) "kod $($r.Code)"
if ($apiIsLocal) {
    Skip 'nagłówki dev pracownika nie działają w chmurze' 'lokalnie mają działać'
}
else {
    $r = Call GET "$ApiUrl/api/v1/employee/rentals" @('X-Dev-Employee: test', 'X-Dev-Roles: Employee')
    Check 'nagłówki dev pracownika nie działają w chmurze' ($r.Code -eq 401) "kod $($r.Code)"
}

CheckHeader 'X-Content-Type-Options' $noKey 'X-Content-Type-Options' '^nosniff$'
CheckHeader 'X-Frame-Options' $noKey 'X-Frame-Options' '^DENY$'
CheckHeader 'Referrer-Policy' $noKey 'Referrer-Policy' '^no-referrer$'
CheckHeader 'Content-Security-Policy' $noKey 'Content-Security-Policy' "default-src 'none'"
if ($apiIsLocal) { Skip 'HSTS' 'lokalnie nie ma https' }
else { CheckHeader 'HSTS' $noKey 'Strict-Transport-Security' 'max-age=\d+' 'Możliwy powód: w App Settings API nie ma ASPNETCORE_FORWARDEDHEADERS_ENABLED=true, więc aplikacja widzi http' }

Start-Area 'Car Rental API: endpointy dla innej grupy'

if (-not $partnerKey) {
    Skip 'endpointy z kluczem' 'ustaw zmienną środowiskową CARRENTAL_PARTNER_KEY'
}
elseif (-not $apiIsLocal -and $ApiUrl -notmatch '^https://') {
    Check 'endpointy z kluczem' $false 'klucza nie wysyłamy bez https'
}
else {
    $r = Call GET "$ApiUrl/api/v1/cars" @() '' $partnerKey
    $fleet = @(JsonList $r.Body)
    Check 'lista aut z kluczem' ($r.Code -eq 200 -and $fleet.Count -gt 0 -and $fleet[0].id -and $fleet[0].make -and $fleet[0].model -and $fleet[0].year) "kod $($r.Code), aut: $($fleet.Count)"
    $r = Call GET "$ApiUrl/api/v1/cars?make=toyota" @() '' $partnerKey
    $found = @(JsonList $r.Body)
    Check 'filtr po marce' ($found.Count -gt 0 -and @($found | Where-Object { $_.make -ne 'Toyota' }).Count -eq 0) "aut: $($found.Count)"
    $r = Call GET "$ApiUrl/api/v1/cars/1" @() '' $partnerKey
    $ourCar = Json $r.Body
    Check 'jedno auto' ($r.Code -eq 200 -and $ourCar.id -eq 1) "kod $($r.Code)"
    $r = Call GET "$ApiUrl/api/v1/cars/999999" @() '' $partnerKey
    Check 'nieznane auto to 404' ($r.Code -eq 404) "kod $($r.Code)"

    $offerBody = ConvertTo-Json -Compress -InputObject @{ carId = 1; age = 30; licenseYears = 8; location = "$($ourCar.location)"; startDate = (Day ($offset + 5)); endDate = (Day ($offset + 7)) }
    $r = Call POST "$ApiUrl/api/v1/offers" @() $offerBody $partnerKey
    $own = Json $r.Body
    # 409 to też dobra odpowiedź: auto jest zajęte w wylosowanym terminie
    Check 'oferta z ceną albo informacja, że auto jest zajęte' (($r.Code -eq 201 -and $own.offerId -and [double]$own.totalPrice -gt 0) -or $r.Code -eq 409) "kod $($r.Code), razem $($own.totalPrice) $($own.currency)"
    $r = Call POST "$ApiUrl/api/v1/offers" @() $json $partnerKey
    Check 'pusta oferta to 400 z listą pól' ($r.Code -eq 400 -and (Json $r.Body).errors) "kod $($r.Code)"
    $r = Call GET "$ApiUrl/api/v1/rentals/$randomId" @() '' $partnerKey
    Check 'nieznany albo cudzy wynajem to 404' ($r.Code -eq 404) "kod $($r.Code)"
    $r = Call GET "$ApiUrl/api/v1/employee/rentals" @() '' $partnerKey
    Check 'klucz brokera nie otwiera panelu pracownika' ($r.Code -eq 401 -or $r.Code -eq 403) "kod $($r.Code)"
    Skip 'wynajem i zwrot kluczem partnera' 'zmieniają dane, sprawdza je kolekcja Postman lokalnie'
}

# ==================== Czasy ====================

Start-Area 'Czasy odpowiedzi'

CheckTime 'Broker /health' "$BrokerUrl/health" 1000
CheckTime 'strona główna' "$BrokerUrl/" 1000
CheckTime 'lista aut' "$BrokerUrl/api/v1/cars?page=1&pageSize=5" 2000
CheckTime 'marki i modele' "$BrokerUrl/api/v1/cars/makes" 2000
CheckTime 'szczegóły auta' "$BrokerUrl/api/v1/cars/our/1" 3000
CheckTime 'Car Rental API /health' "$ApiUrl/health" 1000

Complete-Test
