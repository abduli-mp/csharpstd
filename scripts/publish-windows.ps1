# Builds a Windows x64 release and zips it.
# Usage: pwsh scripts/publish-windows.ps1 [-SelfContained]
param([switch]$SelfContained, [string]$Version = "0.1.0")

$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root "artifacts/win-x64"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Path $out | Out-Null

$sc = if ($SelfContained) { "true" } else { "false" }
dotnet publish "$root/src/CSharpStudio/CSharpStudio.csproj" -c Release -r win-x64 `
  --self-contained $sc -p:DebugType=none -o $out
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$zip = Join-Path $root "artifacts/csharp-studio-$Version-win-x64.zip"
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path "$out/*" -DestinationPath $zip
Write-Host "Created $zip"
