# Republishes publish-lite/ when src/ changed since the last publish.
# Used by the Claude Code Stop hook (.claude/settings.local.json); safe to run by hand.
# Steps: stop the running ElegantNoti, then scripts/publish.ps1 -FrameworkDependent.
# Prints one JSON line ({"systemMessage": ...}) for Claude Code; nothing when there is nothing to do.
param([switch]$Force)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'publish-lite'
$stampFile = Join-Path $out '.publish-stamp'

function Write-HookMessage([string]$text) {
    @{ systemMessage = $text } | ConvertTo-Json -Compress
}

# Fingerprint of the source: last commit + uncommitted changes under src/.
Push-Location $root
try {
    $head = git rev-parse HEAD 2>$null
    $dirty = (git status --porcelain -- src) -join "`n"
    $diff = (git diff HEAD -- src) -join "`n"
} finally {
    Pop-Location
}
$sha = [System.Security.Cryptography.SHA256]::Create()
$bytes = [System.Text.Encoding]::UTF8.GetBytes("$head`n$dirty`n$diff")
$stamp = [System.BitConverter]::ToString($sha.ComputeHash($bytes)) -replace '-', ''

if (-not $Force -and (Test-Path $stampFile) -and ((Get-Content $stampFile -Raw).Trim() -eq $stamp)) {
    exit 0  # nothing changed since the last publish
}

# The machine-wide dotnet has no SDK; prefer the user-level install when it has one.
$userDotnet = Join-Path $env:USERPROFILE '.dotnet'
if (Test-Path (Join-Path $userDotnet 'sdk')) {
    $env:PATH = "$userDotnet;$env:PATH"
    $env:DOTNET_ROOT = $userDotnet
}

# The exe is locked while it runs (and the app is single-instance).
$running = Get-Process ElegantNoti -ErrorAction SilentlyContinue
if ($running) {
    $running | Stop-Process -Force
    $running | Wait-Process -Timeout 10 -ErrorAction SilentlyContinue
}

$log = & (Join-Path $PSScriptRoot 'publish.ps1') -FrameworkDependent 2>&1 | Out-String
if ($LASTEXITCODE -ne 0) {
    $errors = ($log -split "`r?`n" | Where-Object { $_ -match 'error' } | Select-Object -First 5) -join ' | '
    Write-HookMessage "Auto-publish FAILED (exit $LASTEXITCODE): $errors"
    exit 0
}

Set-Content -Path $stampFile -Value $stamp -Encoding ascii
$killed = if ($running) { ' (stopped the running app first)' } else { '' }
Write-HookMessage "Auto-publish: publish-lite\ElegantNoti.exe rebuilt$killed."
