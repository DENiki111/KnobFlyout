# Packt die YT-Bridge-Erweiterungen zum Hochladen: Firefox (addons.mozilla.org), Chrome (Chrome Web Store) und
# Opera (Ordner zum Packen und Laden, kommt ins GitHub-Release)
# -> dist\knobflyout-yt-bridge-<browser>-<version>.zip. Zip-Einträge selbst mit "/" anlegen: Compress-Archive
# in PowerShell 5.1 schreibt "\" in die Pfade (icons\icon-48.png), das lehnt addons.mozilla.org ab.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$dist = Join-Path (Split-Path -Parent $root) 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null

foreach ($browser in 'firefox', 'chrome', 'Opera') {
    $src = Join-Path $root $browser
    $version = (Get-Content (Join-Path $src 'manifest.json') -Raw | ConvertFrom-Json).version
    $zip = Join-Path $dist "knobflyout-yt-bridge-$($browser.ToLower())-$version.zip"
    if (Test-Path $zip) { Remove-Item $zip }
    $archive = [System.IO.Compression.ZipFile]::Open($zip, 'Create')
    try {
        Get-ChildItem $src -Recurse -File | ForEach-Object {
            $name = $_.FullName.Substring($src.Length + 1).Replace('\', '/')
            [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $_.FullName, $name, 'Optimal')
        }
    }
    finally { $archive.Dispose() }
    Write-Host "$browser $version -> $zip"
}

# Paket fuer den Chrome Web Store (auch Opera installiert daraus): wie chrome, aber ohne hosters.js
# (zusaetzliche Video-Hoster und Anime-Seiten gibt es nur in den Paketen auf GitHub)
$src = Join-Path $root 'chrome'
$manifest = Get-Content (Join-Path $src 'manifest.json') -Raw -Encoding UTF8
$version = ($manifest | ConvertFrom-Json).version
$storeManifest = [regex]::Replace($manifest, '(?m)^[ \t]*"hosters\.js",\r?\n', '')
if ($storeManifest -match 'hosters') { throw 'Store-Paket: hosters.js steht noch im Manifest' }
$banned = '(?i)\bvoe\b|doodstream|streamtape|vidoza|filemoon|megacloud|hianime|9anime'
$zip = Join-Path $dist "knobflyout-yt-bridge-chrome-store-$version.zip"
if (Test-Path $zip) { Remove-Item $zip }
$archive = [System.IO.Compression.ZipFile]::Open($zip, 'Create')
try {
    Get-ChildItem $src -Recurse -File | Where-Object { $_.Name -ne 'hosters.js' } | ForEach-Object {
        $name = $_.FullName.Substring($src.Length + 1).Replace('\', '/')
        if ($name -eq 'manifest.json') {
            $entry = $archive.CreateEntry($name, 'Optimal')
            $writer = New-Object System.IO.StreamWriter($entry.Open(), (New-Object System.Text.UTF8Encoding($false)))
            try { $writer.Write($storeManifest) } finally { $writer.Dispose() }
            return
        }
        if ($_.Extension -in '.js', '.json' -and (Get-Content $_.FullName -Raw -Encoding UTF8) -match $banned) {
            throw "Store-Paket: $name nennt eine Seite, die nur in hosters.js gehoert"
        }
        [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $_.FullName, $name, 'Optimal')
    }
}
catch {
    # abgebrochen: kein halbes Store-Paket liegen lassen
    $archive.Dispose()
    Remove-Item $zip -ErrorAction SilentlyContinue
    throw
}
finally { $archive.Dispose() }
Write-Host "chrome-store $version -> $zip"
