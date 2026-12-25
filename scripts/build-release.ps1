<#
.SYNOPSIS
  Builds a release of keyboard-mapper into .\dist:
    - keyboard-mapper-<version>-portable.zip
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
Write-Host "keyboard-mapper $version" -ForegroundColor Cyan

$dist = Join-Path $root 'dist'
$stage = Join-Path $dist "keyboard-mapper-$version"
# Only this version's own output is replaced: an extracted copy in dist may be running.
$zip = Join-Path $dist "keyboard-mapper-$version-portable.zip"
foreach ($old in $stage, $zip) { if (Test-Path $old) { Remove-Item $old -Recurse -Force } }
New-Item -ItemType Directory -Path $stage -Force | Out-Null

Write-Host 'Building…'
dotnet build keyboard-mapper.sln -c Release -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

if (-not $SkipTests) {
    Write-Host 'Testing…'
    dotnet test tests/Tests -c Release --no-build -nologo -v q
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
}

$appBin = Join-Path $root 'src\App\bin\Release\net48'
$files = @(
    "$appBin\keyboard-mapper.exe", "$appBin\keyboard-mapper.exe.config",
    "$appBin\KeyboardMapper.Core.dll", "$appBin\KeyboardMapper.Platform.dll"
)
foreach ($f in $files) {
    if (-not (Test-Path $f)) { throw "Missing build output: $f" }
    Copy-Item $f $stage
}
Copy-Item (Join-Path $root 'LICENSE') (Join-Path $stage 'LICENSE.txt')
Copy-Item (Join-Path $root 'README.md') (Join-Path $stage 'README.md')

# Portable ZIP: includes portable.txt so settings stay next to the exe.
Set-Content -Path (Join-Path $stage 'portable.txt') -Encoding ascii -Value 'This file makes keyboard-mapper store its settings in the "data" folder next to the exe. Delete it to use %APPDATA%\keyboard-mapper instead.'
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip
Remove-Item $stage -Recurse -Force
Write-Host "Portable: $zip"

$sums = foreach ($f in @($zip) + $files) {
    "{0}  {1}" -f (Get-FileHash $f -Algorithm SHA256).Hash.ToLowerInvariant(), (Split-Path $f -Leaf)
}
Set-Content -Path (Join-Path $dist 'SHA256SUMS.txt') -Encoding ascii -Value $sums
Write-Host 'Done.' -ForegroundColor Green
