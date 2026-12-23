<#
.SYNOPSIS
    Baut die aktuelle Version und veröffentlicht sie als GitHub-Release v<Version> (Windows-Zip und APK).
    Obtainium holt sich die APK aus dem neuesten Release.
.PARAMETER NotesFile
    Textdatei mit den Release-Notizen.
.NOTES
    Voraussetzungen: gh angemeldet, sauberer Arbeitsstand, Version in Directory.Build.props hochgezählt und committet.
#>
param([Parameter(Mandatory)][string]$NotesFile)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
$version = $props.Project.PropertyGroup.Version
$tag = "v$version"
# SHA-256 des Signaturzertifikats: mit einem anderen Schlüssel ließe sich kein Update mehr installieren
$expected = (Get-Content (Join-Path $PSScriptRoot 'signing-cert.sha256')).Trim()

if (git -C $root status --porcelain) { throw 'Arbeitsstand nicht sauber – erst committen.' }
if (git -C $root ls-remote --tags origin $tag) { throw "Tag $tag existiert schon – Version hochzählen." }

& (Join-Path $PSScriptRoot 'Build-Package.ps1')
$zip = Join-Path $root "publish\StichIT-$version-win-x64.zip"
$apk = Join-Path $root "publish\StichIT-$version.apk"
foreach ($f in $zip, $apk) { if (-not (Test-Path $f)) { throw "Fehlt: $f" } }

$sdk = if ($env:ANDROID_HOME) { $env:ANDROID_HOME } else { 'C:\Android\Sdk' }
$signer = Get-ChildItem (Join-Path $sdk 'build-tools\*\apksigner.bat') | Select-Object -Last 1
$certs = & $signer.FullName verify --print-certs $apk 2>&1 | Out-String
if ($LASTEXITCODE -ne 0 -or $certs -notmatch $expected) { throw "APK ist nicht mit dem Release-Schlüssel signiert.`n$certs" }

git -C $root tag -a $tag -m "StichIT $version"
git -C $root push origin main $tag
if ($LASTEXITCODE -ne 0) { throw 'git push fehlgeschlagen' }
gh release create $tag $zip $apk --repo temak1238/StichIT --verify-tag --title "StichIT $version" --notes-file $NotesFile
if ($LASTEXITCODE -ne 0) { throw 'gh release create fehlgeschlagen' }
