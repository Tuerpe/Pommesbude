# Baut die beiden Download-Pakete nach dist\:
#   pommesbude-server.zip  = alles, was ein Betreiber braucht (server/, web/, client/, docs/, VERSION, README, LICENSE, relay.example.json)
#                            -> auf dem Server entpacken und server/install.sh ausfuehren; der Server baut daraus auch das Client-Paket
#   pommesbude-client.zip  = nur der Windows-Client (app/ = gebaute Pommesbude.exe, client/, Anleitungen, VERSION, relay.example.json)
#                            -> identisch zu dem Paket, das der Server unter /client/pommesbude-client.zip ausliefert
# Instanzdaten (relay.json, server/.env, PRIVATE*.md) werden nie eingepackt.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$version = (Get-Content (Join-Path $root 'VERSION') -Raw).Trim()
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null

# Die Windows-App bauen (braucht das .NET SDK: winget install Microsoft.DotNet.SDK.10). Ins Client-Paket kommen nur
# die fuenf Laufzeitdateien, ins Server-Paket der Quelltext (der Server baut die App im Docker-Build selbst).
$appFiles = 'Pommesbude.exe', 'Pommesbude.exe.config', 'Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll'
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'dotnet (SDK) nicht gefunden, die App kann nicht gebaut werden.' }
& dotnet build (Join-Path $root 'app\Pommesbude.csproj') -c Release -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'App-Build fehlgeschlagen.' }
foreach ($f in $appFiles) { if (-not (Test-Path (Join-Path $root "app\bin\$f"))) { throw "App-Build unvollstaendig: $f fehlt." } }

function New-Package([string]$name, [scriptblock]$fill) {
    $stage = Join-Path $env:TEMP "pommesbude-stage-$name"
    if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
    New-Item -ItemType Directory -Force $stage | Out-Null
    & $fill $stage
    # Sicherheitsnetz: nichts Instanzspezifisches im Paket
    $bad = Get-ChildItem $stage -Recurse -File | Where-Object { $_.Name -in 'relay.json', '.env', 'launcher.json' -or $_.Name -like '.env.*' -or $_.Name -like 'PRIVATE*' -or $_.FullName -like '*node_modules*' }
    if ($bad) { throw "Paket $name enthaelt verbotene Dateien: $($bad.FullName -join ', ')" }
    $zip = Join-Path $dist "$name.zip"
    if (Test-Path $zip) { Remove-Item $zip -Force }
    # Nicht Compress-Archive: das schreibt unter PowerShell 5.1 Backslashes in die Pfade, was unter Linux kaputte Dateinamen ergibt.
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in Get-ChildItem $stage -Recurse -File) {
            $entry = $file.FullName.Substring($stage.Length + 1).Replace([char]92, [char]47)
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $entry, [IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    } finally { $archive.Dispose() }
    Remove-Item $stage -Recurse -Force
    Write-Host "$zip  (Version $version)"
}

New-Package 'pommesbude-server' {
    param($stage)
    foreach ($d in 'server', 'web', 'client', 'docs', 'scripts', 'app') {
        Copy-Item (Join-Path $root $d) (Join-Path $stage $d) -Recurse -Force
    }
    foreach ($d in 'app\bin', 'app\obj') { Remove-Item (Join-Path $stage $d) -Recurse -Force -ErrorAction SilentlyContinue }
    Remove-Item (Join-Path $stage 'web\node_modules') -Recurse -Force -ErrorAction SilentlyContinue
    Get-ChildItem (Join-Path $stage 'server') -Filter '.env*' -Force -ErrorAction SilentlyContinue | Remove-Item -Force
    foreach ($f in 'VERSION', 'README.md', 'LICENSE', 'relay.example.json', 'Setup.cmd', '.dockerignore', '.gitignore') { Copy-Item (Join-Path $root $f) $stage -Force }
}

New-Package 'pommesbude-client' {
    param($stage)
    Copy-Item (Join-Path $root 'client') (Join-Path $stage 'client') -Recurse -Force
    New-Item -ItemType Directory -Force (Join-Path $stage 'app') | Out-Null
    foreach ($f in $appFiles) { Copy-Item (Join-Path $root "app\bin\$f") (Join-Path $stage 'app') -Force }
    foreach ($f in 'docs\ANLEITUNG.md', 'docs\GUIDE.md', 'VERSION', 'relay.example.json', 'Setup.cmd') { Copy-Item (Join-Path $root $f) $stage -Force }
}
