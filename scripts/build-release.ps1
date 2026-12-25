<#
.SYNOPSIS
  Builds a release of mouse-detector into .\dist:
    - mouse-detector-<version>-portable.zip
    - SHA256SUMS.txt
  Nothing is uploaded anywhere.
#>
param(
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
Set-Location $root

[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
$version = $props.Project.PropertyGroup.Version
Write-Host "mouse-detector $version" -ForegroundColor Cyan

$dist = Join-Path $root 'dist'
$stage = Join-Path $dist "mouse-detector-$version"
if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
New-Item -ItemType Directory -Path $stage | Out-Null

Write-Host 'Building…'
dotnet build mouse-detector.sln -c Release -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

if (-not $SkipTests) {
    Write-Host 'Testing…'
    dotnet test tests/MouseDetector.Tests -c Release --no-build -nologo -v q
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
}

$appBin = Join-Path $root 'src\MouseDetector.App\bin\Release\net48'
$files = @(
    "$appBin\mouse-detector.exe", "$appBin\mouse-detector.exe.config",
    "$appBin\MouseDetector.Core.dll", "$appBin\MouseDetector.Platform.dll"
)
foreach ($f in $files) {
    if (-not (Test-Path $f)) { throw "Missing build output: $f" }
    Copy-Item $f $stage
}
Copy-Item (Join-Path $root 'LICENSE') (Join-Path $stage 'LICENSE.txt')
Copy-Item (Join-Path $root 'README.md') (Join-Path $stage 'README.md')

# Portable ZIP: includes portable.txt so settings stay next to the exe.
Set-Content -Path (Join-Path $stage 'portable.txt') -Encoding ascii -Value 'This file makes mouse-detector store its settings in the "data" folder next to the exe. Delete it to use %APPDATA%\mouse-detector instead.'
$zip = Join-Path $dist "mouse-detector-$version-portable.zip"
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip
Remove-Item $stage -Recurse -Force
Write-Host "Portable: $zip"

$sums = foreach ($f in @($zip) + $files) {
    "{0}  {1}" -f (Get-FileHash $f -Algorithm SHA256).Hash.ToLowerInvariant(), (Split-Path $f -Leaf)
}
Set-Content -Path (Join-Path $dist 'SHA256SUMS.txt') -Encoding ascii -Value $sums
Write-Host 'Done.' -ForegroundColor Green
