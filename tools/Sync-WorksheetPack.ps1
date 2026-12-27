[CmdletBinding()]
param([string]$Root = 'D:\02 Areas\worksheet-pack')
$ErrorActionPreference = 'Stop'
$remote = 'https://github.com/lingabalaji-tech/WorksheetPack.git'
$target = Join-Path (Resolve-Path -LiteralPath $Root).Path 'production'
function Invoke-CheckedGit {
    & git @args
    if ($LASTEXITCODE -ne 0) { throw "Git failed with exit code $LASTEXITCODE" }
}
if (Test-Path -LiteralPath $target) {
    if ((Get-Item -LiteralPath $target -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw 'Refusing to follow a linked directory.'
    }
    if (!(Test-Path -LiteralPath (Join-Path $target '.git') -PathType Container)) {
        throw 'The production directory already exists without a Git checkout.'
    }
    if ((Invoke-CheckedGit -C $target remote get-url origin) -ne $remote) { throw 'Unexpected remote.' }
    if ((Invoke-CheckedGit -C $target branch --show-current) -ne 'main') { throw 'Expected main.' }
    if (Invoke-CheckedGit -C $target status --porcelain) { throw 'Local changes found. Sync paused.' }
    Invoke-CheckedGit -C $target fetch origin main
    Invoke-CheckedGit -C $target merge --ff-only FETCH_HEAD
} else {
    Invoke-CheckedGit clone --branch main --single-branch $remote $target
}
if ((Invoke-CheckedGit -C $target rev-parse HEAD) -ne (Invoke-CheckedGit -C $target rev-parse origin/main)) {
    throw 'Local history differs from origin/main. No local commits were discarded.'
}
Invoke-CheckedGit -C $target log -1 --oneline
Write-Output "Verified checkout at $target"
