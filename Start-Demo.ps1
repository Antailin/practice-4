param([int]$Port = 5074)

$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
$apiProcess = $null
try {
    if (-not $env:Market__AdminPassword) { $env:Market__AdminPassword = 'Practice4Admin!' }
    if (-not $env:Market__Database) { $env:Market__Database = Join-Path $PSScriptRoot 'data/market.db' }
    $env:MARKET_API_URL = "http://127.0.0.1:$Port"

    dotnet build Api
    if ($LASTEXITCODE -ne 0) { throw 'API build failed.' }
    dotnet build Desktop
    if ($LASTEXITCODE -ne 0) { throw 'WPF build failed.' }

    $serverDll = Join-Path $PSScriptRoot 'Api/bin/Debug/net9.0/MarketplaceApi.dll'
    $apiProcess = Start-Process -FilePath 'dotnet' -ArgumentList "`"$serverDll`" --urls $env:MARKET_API_URL" -WindowStyle Hidden -PassThru
    $ready = $false
    for ($attempt = 0; $attempt -lt 40 -and -not $apiProcess.HasExited; $attempt++) {
        try {
            $answer = Invoke-RestMethod -Uri $env:MARKET_API_URL -TimeoutSec 2
            if ($answer.service -eq 'Marketplace API') { $ready = $true; break }
        } catch {
            Start-Sleep -Milliseconds 300
        }
    }
    if (-not $ready -or $apiProcess.HasExited) { throw 'API startup failed. Check the port or start the API manually.' }

    $desktopDll = Join-Path $PSScriptRoot 'Desktop/bin/Debug/net9.0-windows/MarketplaceDesktop.dll'
    dotnet $desktopDll
    if ($LASTEXITCODE -ne 0) { throw 'The WPF process exited with an error.' }
} finally {
    if ($apiProcess -and -not $apiProcess.HasExited) { Stop-Process -Id $apiProcess.Id }
    Pop-Location
}
