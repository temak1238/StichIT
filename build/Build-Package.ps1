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

dotnet restore (Join-Path $root 'StichIT.slnx')
if ($LASTEXITCODE -ne 0) { throw 'Pakete laden fehlgeschlagen' }

# Tests (Debug) und APK (Release) teilen keine Ausgabeordner und laufen gleichzeitig
$apkJob = Start-ThreadJob {
    dotnet publish (Join-Path $using:root 'src\StichIT.Android') -c Release --no-restore -o $using:apkOut 2>&1
    if ($LASTEXITCODE -ne 0) { throw 'APK fehlgeschlagen' }
}
dotnet test (Join-Path $root 'tests\StichIT.Tests') --no-restore
$testsOk = $LASTEXITCODE -eq 0
$apkJob | Receive-Job -Wait -AutoRemoveJob
if (-not $testsOk) { throw 'Tests fehlgeschlagen' }

dotnet publish (Join-Path $root 'src\StichIT.Desktop') -c Release -r win-x64 --self-contained -o $folder
if ($LASTEXITCODE -ne 0) { throw 'Windows-Paket fehlgeschlagen' }
Copy-Item (Join-Path $root 'LICENSE') $folder
Compress-Archive -Path $folder -DestinationPath "$folder.zip" -Force

Copy-Item (Join-Path $apkOut '*-Signed.apk') (Join-Path $publish "StichIT-$version.apk") -Force
Remove-Item $apkOut -Recurse -Force

Get-ChildItem $publish -File | ForEach-Object { '{0}  {1:0.0} MB' -f $_.FullName, ($_.Length / 1MB) }
