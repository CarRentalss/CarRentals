# Prosty test obciazeniowy: 50 rownoleglych polaczen na publiczne endpointy Brokera.
# Uzywa curl.exe (jest w Windows 10/11), nic nie trzeba instalowac.
#   powershell -ExecutionPolicy Bypass -File scripts\load-test.ps1
#   powershell -ExecutionPolicy Bypass -File scripts\load-test.ps1 -BaseUrl http://localhost:5080 -Requests 300
param(
    [string]$BaseUrl = 'https://app-carrentals-broker.azurewebsites.net',
    [int]$Parallel = 50,
    [int]$Requests = 500,
    [string]$Log = (Join-Path $PSScriptRoot 'load-test.log')
)
$ErrorActionPreference = 'Continue'
"start $(Get-Date -Format s) base=$BaseUrl parallel=$Parallel requests=$Requests" | Out-File $Log -Encoding ascii
$paths = @('/api/v1/cars?pageSize=50', '/api/v1/cars/our/1', '/api/v1/cars/makes', '/health')
foreach ($p in $paths) {
    $cfg = Join-Path $env:TEMP ('loadtest-' + [guid]::NewGuid().ToString('N') + '.txt')
    $lines = New-Object System.Collections.Generic.List[string]
    for ($i = 0; $i -lt $Requests; $i++) {
        $lines.Add('url = "' + $BaseUrl + $p + '"')
        $lines.Add('output = NUL')
    }
    [System.IO.File]::WriteAllLines($cfg, $lines)
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $out = & curl.exe -s --parallel --parallel-immediate --parallel-max $Parallel -w '%{http_code} %{time_total}\n' -K $cfg 2>&1
    $sw.Stop()
    Remove-Item $cfg -ErrorAction SilentlyContinue
    $rows = @($out | Where-Object { "$_" -match '^\d{3} ' })
    $times = @($rows | ForEach-Object { [double](("$_" -split ' ')[1] -replace ',', '.') } | Sort-Object)
    $ok = @($rows | Where-Object { "$_" -match '^2\d\d ' }).Count
    if ($times.Count -gt 0) {
        $avg = [math]::Round((($times | Measure-Object -Average).Average) * 1000)
        $p95 = [math]::Round($times[[math]::Min($times.Count - 1, [int][math]::Floor($times.Count * 0.95))] * 1000)
        $max = [math]::Round($times[$times.Count - 1] * 1000)
        $rps = [math]::Round($times.Count / $sw.Elapsed.TotalSeconds, 1)
        $line = "$p : zapytan $($times.Count), ok $ok, bledy $($times.Count - $ok), srednio $avg ms, p95 $p95 ms, max $max ms, razem $([math]::Round($sw.Elapsed.TotalSeconds,1)) s, $rps zapytan/s"
    } else {
        $line = "$p : brak wynikow"
    }
    $line | Out-File $Log -Append -Encoding ascii
    Write-Host $line
}
"koniec $(Get-Date -Format s)" | Out-File $Log -Append -Encoding ascii
