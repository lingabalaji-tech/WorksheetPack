param([switch]$Restart)
$ErrorActionPreference = 'Stop'
dotnet dev-certs https --check --trust *> $null
if ($LASTEXITCODE -ne 0) {
    Write-Host 'Windows needs to trust the ASP.NET Core localhost development certificate for HTTPS.'
    if ((Read-Host 'Trust the development certificate for this Windows user? [y/N]') -ne 'y') { return }
    dotnet dev-certs https --trust
    if ($LASTEXITCODE -ne 0) { throw 'Certificate trust was not completed.' }
}
$listener = Get-NetTCPConnection -LocalPort 7081 -State Listen -ErrorAction SilentlyContinue | Select-Object -First 1
if ($listener) {
    $current = Get-CimInstance Win32_Process -Filter "ProcessId=$($listener.OwningProcess)"
    if (!$Restart -or $current.Name -ne 'dotnet.exe' -or $current.CommandLine -notmatch '\sApi\.dll --urls https://localhost:7081\s*$') {
        throw 'Port 7081 is already in use. Use -Restart only for the local WorksheetPack HTTPS server.'
    }
    $server = Get-Process -Id $listener.OwningProcess
    $started = $server.StartTime
}
Write-Host 'Google Web application redirect URI: https://localhost:7081/signin-google'
$clientId = (Read-Host 'Google OAuth client ID').Trim()
if ($clientId -notmatch '^[a-zA-Z0-9_-]+\.apps\.googleusercontent\.com$') { throw 'Check the Google Web client ID.' }
$secret = Read-Host 'Google OAuth client secret (hidden)' -AsSecureString
$previousId = $env:Authentication__Google__ClientId
$previousSecret = $env:Authentication__Google__ClientSecret
$previousNetwork = $env:DOTNET_SYSTEM_NET_DISABLEIPV6
try {
    if (!$secret.Length) { throw 'Client secret required.' }
    $env:Authentication__Google__ClientId = $clientId
    $env:Authentication__Google__ClientSecret = [pscredential]::new($clientId, $secret).GetNetworkCredential().Password.Trim()
    # This development network advertises IPv6 but cannot reach Google's endpoints over it.
    $env:DOTNET_SYSTEM_NET_DISABLEIPV6 = '1'
    if ($listener) {
        if ((Get-Process -Id $server.Id).StartTime -ne $started) { throw 'HTTPS process changed. Retry setup.' }
        Stop-Process -InputObject $server
        $server.WaitForExit(5000) | Out-Null
    }
    & (Join-Path $PSScriptRoot 'Start-LocalSqlApp.ps1') -Https
} finally {
    $env:DOTNET_SYSTEM_NET_DISABLEIPV6 = $previousNetwork
    $env:Authentication__Google__ClientId = $previousId
    $env:Authentication__Google__ClientSecret = $previousSecret
    $secret.Dispose()
}
$profile = Invoke-RestMethod 'https://localhost:7081/api/v1/session'
if ($profile.providers -notcontains 'Google') { throw 'Google sign-in was not enabled by the server.' }
Write-Host 'Google sign-in enabled. Visit https://localhost:7081/#signin to test your account.'
