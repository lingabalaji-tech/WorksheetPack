param([switch]$Demo, [switch]$Https)
if ($Demo -and $Https) { throw "Use HTTPS on the development instance only." }
$database = if ($Demo) { "WorksheetPackDemo" } else { "WorksheetPackDev" }
$user = if ($Demo) { "wp_demo" } else { "wp_local" }
# Windows only. Uses the current user's encrypted development credential.
$ErrorActionPreference = 'Stop'
$root = Join-Path $PSScriptRoot '../artifacts'
if (!(Test-Path "$root/wwwroot/index.html")) { throw 'Publish the combined app first.' }
$login = Import-Clixml "$env:LOCALAPPDATA/$database.xml"
if ($login.UserName -ne $user) { throw 'Expected the local app login.' }
if ((docker inspect --format '{{.State.Running}}' worksheetpack-sql) -ne 'true') {
    docker start worksheetpack-sql
    if ($LASTEXITCODE) { throw 'Check Docker Desktop and worksheetpack-sql.' }
}
$url = if ($Https) { 'https://localhost:7081' } elseif ($Demo) { 'http://127.0.0.1:5082' } else { 'http://127.0.0.1:5081' }
$previous = $env:ConnectionStrings__WorksheetPack
$mode = $env:BILLING_MODE
$environment = $env:DOTNET_ENVIRONMENT
try {
    $env:ConnectionStrings__WorksheetPack = "Server=127.0.0.1,14339;Database=$database;User ID=$user;Password=$($login.GetNetworkCredential().Password);Encrypt=True;TrustServerCertificate=True"
    $env:BILLING_MODE = if ($Demo) { 'local_demo' } else { 'disabled' }
    $env:DOTNET_ENVIRONMENT = 'Development'
    $server = Start-Process dotnet -ArgumentList "Api.dll --urls $url" -WorkingDirectory $root -WindowStyle Hidden -PassThru
} finally {
    $env:ConnectionStrings__WorksheetPack = $previous
    $env:BILLING_MODE = $mode
    $env:DOTNET_ENVIRONMENT = $environment
}
foreach ($attempt in 1..30) {
    Start-Sleep -Seconds 1
    if ($server.HasExited) { throw 'API exited. Check whether the port is already in use.' }
    try { $probe = Invoke-WebRequest "$url/health/ready" -UseBasicParsing -TimeoutSec 3 }
    catch { continue }
    if ($probe.StatusCode -eq 200) {
        Write-Output "WorksheetPack ready at $url (PID $($server.Id))"
        return
    }
}
if (!$server.HasExited) { $server.Kill() }
throw 'Local SQL readiness timed out.'
