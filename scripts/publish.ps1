# Builds ElegantNoti for distribution
#   (default)            self-contained single-file ElegantNoti.exe -> publish/
#   -FrameworkDependent  single-file exe that needs the .NET Desktop Runtime 8+ -> publish-lite/
#   -Dll                 no exe at all: ElegantNoti.dll run by dotnet.exe via ElegantNoti.cmd -> publish-dll/
#                        (for machines whose app control blocks unsigned exes)
param(
    [string]$Runtime = 'win-x64',
    [switch]$FrameworkDependent,
    [switch]$Dll
)

$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'src\ElegantNoti\ElegantNoti.csproj'

if ($Dll) {
    # Layout: publish-dll/ElegantNoti.cmd + publish-dll/app/<everything else>
    $out = Join-Path $root 'publish-dll'
    if (Test-Path $out) { Remove-Item $out -Recurse -Force -ErrorAction Stop }  # fails if the app is still running from here
    dotnet publish $project -c Release -r $Runtime --self-contained false -p:UseAppHost=false -o (Join-Path $out 'app')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    # The console window dotnet.exe opens is detached by the app on startup (App.OnStartup).
    Set-Content -Path (Join-Path $out 'ElegantNoti.cmd') -Encoding ascii -Value '@start "" /min dotnet "%~dp0app\ElegantNoti.dll" %*'
    Write-Output "Done: $(Join-Path $out 'ElegantNoti.cmd')"
    exit 0
}

$out = Join-Path $root $(if ($FrameworkDependent) { 'publish-lite' } else { 'publish' })
$selfContained = if ($FrameworkDependent) { 'false' } else { 'true' }

dotnet publish $project -c Release -r $Runtime --self-contained $selfContained `
    -p:PublishSingleFile=true -o $out
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Output "Done: $(Join-Path $out 'ElegantNoti.exe')"
