# Builds a self-contained single-file ElegantNoti.exe into ./publish
param(
    [string]$Runtime = 'win-x64',
    # Pass -FrameworkDependent for a ~2 MB exe that needs the .NET 8 Desktop Runtime installed
    [switch]$FrameworkDependent
)

$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'src\ElegantNoti\ElegantNoti.csproj'
$out = Join-Path $root $(if ($FrameworkDependent) { 'publish-lite' } else { 'publish' })
$selfContained = if ($FrameworkDependent) { 'false' } else { 'true' }

dotnet publish $project -c Release -r $Runtime --self-contained $selfContained `
    -p:PublishSingleFile=true -o $out
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Output "Done: $(Join-Path $out 'ElegantNoti.exe')"
