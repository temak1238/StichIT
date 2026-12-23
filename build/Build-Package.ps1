<#
.SYNOPSIS
    Führt die Tests aus und baut das Windows-Paket und die Tablet-APK nach publish\.
.NOTES
    Voraussetzungen: .NET 10 SDK mit Workload "android", Android SDK, pwsh 7.
    Signierschlüssel der APK: siehe src\StichIT.Android\StichIT.Android.csproj.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
$version = $props.Project.PropertyGroup.Version
$publish = Join-Path $root 'publish'
$folder = Join-Path $publish "StichIT-$version-win-x64"
$apkOut = Join-Path $publish 'apk'
foreach ($d in $folder, $apkOut) { if (Test-Path $d) { Remove-Item $d -Recurse -Force } }

dotnet test (Join-Path $root 'tests\StichIT.Tests')
if ($LASTEXITCODE -ne 0) { throw 'Tests fehlgeschlagen' }

dotnet publish (Join-Path $root 'src\StichIT.Desktop') -c Release -r win-x64 --self-contained -o $folder
if ($LASTEXITCODE -ne 0) { throw 'Windows-Paket fehlgeschlagen' }
Copy-Item (Join-Path $root 'LICENSE') $folder
Compress-Archive -Path $folder -DestinationPath "$folder.zip" -Force

dotnet publish (Join-Path $root 'src\StichIT.Android') -c Release -o $apkOut
if ($LASTEXITCODE -ne 0) { throw 'APK fehlgeschlagen' }
Copy-Item (Join-Path $apkOut '*-Signed.apk') (Join-Path $publish "StichIT-$version.apk") -Force
Remove-Item $apkOut -Recurse -Force

Get-ChildItem $publish -File | ForEach-Object { '{0}  {1:0.0} MB' -f $_.FullName, ($_.Length / 1MB) }
