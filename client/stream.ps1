<#
  Stream-Launcher: startet OBS, prueft Profil/Szenensammlung per obs-websocket, zeigt eine Auswahl
  (Bildschirm oder offenes Fenster/Spiel, optional Kamera), setzt die Quellen und startet den Stream.
  Kamera laeuft als zweite OBS-Instanz (Profil StreamRelayCam, eigener WebSocket-Port) auf den Pfad <name>-cam.
  Wird von setup-obs.ps1 nach %LOCALAPPDATA%\stream-relay\stream.ps1 kopiert; Einstellungen in launcher.json daneben.
  Aufruf: powershell -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File stream.ps1 [-Stop] [-Voice]
  -Voice: nur dem Voice-Chat (Mumble) beitreten, OBS bleibt unberuehrt.
#>
param([switch]$Stop, [switch]$Voice, [switch]$Legacy)

$ErrorActionPreference = 'Stop'
# Seit 1.2.0 gibt es die Pommesbude-App (Fenster mit Website + Stream-Steuerung). Ist sie installiert, reicht dieser
# Launcher an sie weiter (z. B. direkt nach dem Update von einer aelteren Version). -Legacy erzwingt den alten Launcher,
# -Stop und -Voice funktionieren weiter wie bisher.
$appExe = Join-Path $env:LOCALAPPDATA 'stream-relay\app\Pommesbude.exe'
if (-not $Stop -and -not $Voice -and -not $Legacy -and (Test-Path $appExe)) { Start-Process -FilePath $appExe -WorkingDirectory (Split-Path -Parent $appExe) | Out-Null; exit 0 }
# Eigenes Konsolenfenster verstecken (falls ohne -WindowStyle Hidden gestartet).
try {
    $hw = Add-Type -Name ConsoleWin -Namespace StreamRelay -PassThru -MemberDefinition '[DllImport("kernel32.dll")] public static extern IntPtr GetConsoleWindow(); [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int n);'
    [void]$hw::ShowWindow($hw::GetConsoleWindow(), 0)
} catch {}
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()

# Dialoge immer im Vordergrund (der Launcher hat kein eigenes Hauptfenster, sonst landen sie hinter Spielen/Browser)
function Show-Box($text, $title, $buttons, $icon) {
    if ($text -is [array]) { $icon = $text[3]; $buttons = $text[2]; $title = $text[1]; $text = $text[0] }   # Aufruf im Stil Show-Box(a, b, c, d)
    $o = New-Object Windows.Forms.Form; $o.TopMost = $true; $o.ShowInTaskbar = $false; $o.StartPosition = 'CenterScreen'; $o.Size = New-Object Drawing.Size(1, 1); $o.Opacity = 0
    $o.Show(); $o.Activate()
    try { return [System.Windows.Forms.MessageBox]::Show([System.Windows.Forms.IWin32Window]$o, [string]$text, [string]$title, [System.Windows.Forms.MessageBoxButtons]$buttons, [System.Windows.Forms.MessageBoxIcon]$icon) } finally { $o.Close(); $o.Dispose() }
}
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
# Wird das Skript aus dem Paketordner statt ueber die Desktop-Verknuepfung gestartet, die installierte Konfiguration nutzen.
$installDir = Join-Path $env:LOCALAPPDATA 'stream-relay'
if (-not (Test-Path (Join-Path $here 'launcher.json')) -and (Test-Path (Join-Path $installDir 'launcher.json'))) { $here = $installDir }
$cfgPath = Join-Path $here 'launcher.json'
if (-not (Test-Path $cfgPath)) { Show-Box("Der Client ist noch nicht eingerichtet (launcher.json fehlt). Bitte zuerst Setup.cmd ausfuehren, danach die Desktop-Verknuepfung 'Stream starten' benutzen.", 'Stream', 'OK', 'Error') | Out-Null; exit 1 }
$cfg = Get-Content $cfgPath -Raw | ConvertFrom-Json
foreach ($k in 'lastValue', 'lastGameHook', 'lastCamera', 'lastCamOn', 'wsPortCam') {
    if (-not ($cfg.PSObject.Properties.Name -contains $k)) { $cfg | Add-Member -NotePropertyName $k -NotePropertyValue $(if ($k -eq 'wsPortCam') { [int]$cfg.wsPort + 1 } elseif ($k -like 'last*On' -or $k -eq 'lastGameHook') { $false } else { '' }) }
}
# Voice beim Streamen: beim ersten Mal an, danach die letzte Wahl aus dem Auswahlfenster
if (-not ($cfg.PSObject.Properties.Name -contains 'lastVoiceOn')) { $cfg | Add-Member -NotePropertyName lastVoiceOn -NotePropertyValue $true }
$obsExe = $cfg.obsExe
$obsBin = Split-Path -Parent $obsExe
$obsCfg = Join-Path $env:APPDATA 'obs-studio'
$log = Join-Path $here 'launcher.log'
function Log($m) { Add-Content -Path $log -Value ("{0} {1}" -f (Get-Date -Format 'HH:mm:ss.fff'), $m) -Encoding UTF8 }
function Fail($m) { Log "FEHLER: $m"; Show-Box($m, 'Stream', 'OK', 'Error') | Out-Null; exit 1 }
function Save-Cfg { $cfg | ConvertTo-Json | Set-Content $cfgPath -Encoding UTF8 }
if ((Test-Path $log) -and ((Get-Item $log).Length -gt 512KB)) { Remove-Item $log -Force }
Log "=== Start (Stop=$Stop Voice=$Voice)"
trap {
    $msg = "Unerwarteter Fehler: $($_.Exception.Message)`nZeile $($_.InvocationInfo.ScriptLineNumber): $($_.InvocationInfo.Line.Trim())"
    Log $msg; Log $_.ScriptStackTrace
    Show-Box("$msg`n`nDetails: $log", 'Stream', 'OK', 'Error') | Out-Null
    exit 1
}

# ---------------------------------------------------------------- Voice (Mumble)
# Die mumble://-Adresse (mit Server-Passwort) holt der Launcher frisch vom Server; Nachweis ist der eigene Stream-Key.
# Laeuft Mumble schon, uebergibt ein zweiter Aufruf die Adresse an die laufende Instanz (kein zweites Fenster).
function Get-StreamKey {
    if ($cfg.PSObject.Properties.Name -contains 'streamKey' -and $cfg.streamKey) { return [string]$cfg.streamKey }
    $svc = Join-Path $obsCfg 'basic\profiles\StreamRelay\service.json'
    if (Test-Path $svc) { try { $tok = (Get-Content $svc -Raw | ConvertFrom-Json).settings.bearer_token; if ($tok -match ':([0-9a-f]{48})$') { return $Matches[1] } } catch {} }
    return ''
}
function Get-MumbleExe {
    try { $c = (Get-ItemProperty 'Registry::HKEY_CLASSES_ROOT\mumble\shell\open\command' -ErrorAction Stop).'(default)'; if ($c -match '^"([^"]+)"') { if (Test-Path $Matches[1]) { return $Matches[1] } } } catch {}
    foreach ($p in @("$env:ProgramFiles\Mumble\client\mumble.exe", "${env:ProgramFiles(x86)}\Mumble\client\mumble.exe")) { if ($p -and (Test-Path $p)) { return $p } }
    return $null
}
function Get-VoiceUrl {
    $url = ''
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        $body = @{ name = $cfg.name; streamKey = (Get-StreamKey) } | ConvertTo-Json -Compress
        $r = Invoke-RestMethod -Uri "https://$($cfg.domain)/api/client/voice" -Method Post -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes($body)) -TimeoutSec 8 -UseBasicParsing
        if ($r.voiceUrl) { $url = [string]$r.voiceUrl }
        $cfg | Add-Member -NotePropertyName voiceUrl -NotePropertyValue $url -Force; Save-Cfg
    } catch {
        Log "Voice-Adresse nicht vom Server bekommen: $($_.Exception.Message)"
        if ($cfg.PSObject.Properties.Name -contains 'voiceUrl') { $url = [string]$cfg.voiceUrl }   # zuletzt bekannte Adresse
    }
    return $url
}
function Start-Voice {
    $exe = Get-MumbleExe
    if (-not $exe) {
        Show-Box("Mumble (Voice-Chat) ist nicht installiert.`n`nBitte Setup.cmd aus dem Client-Paket erneut ausfuehren, das installiert Mumble automatisch. Oder von Hand: winget install Mumble.Mumble.Client", 'Voice', 'OK', 'Warning') | Out-Null
        return
    }
    $url = Get-VoiceUrl
    if (-not $url) { Show-Box("Voice ist auf dem Server nicht eingerichtet oder der Server ist nicht erreichbar.`nDetails: $log", 'Voice', 'OK', 'Warning') | Out-Null; return }
    Log "Voice: starte Mumble ($exe)"
    Start-Process -FilePath $exe -ArgumentList "`"$url`"" | Out-Null
}
if ($Voice) { Start-Voice; exit 0 }

# ---------------------------------------------------------------- obs-websocket v5 Client (mehrere Verbindungen: 'main' und 'cam')
$script:conns = @{}
$script:reqId = 0
function Ws-Recv($ws) {
    $buf = New-Object byte[] 65536
    $ms = New-Object IO.MemoryStream
    do {
        $seg = New-Object ArraySegment[byte] -ArgumentList @(,$buf)
        $t = $ws.ReceiveAsync($seg, [Threading.CancellationToken]::None)
        if (-not $t.Wait(8000)) { throw 'obs-websocket antwortet nicht (Timeout).' }
        $r = $t.Result
        $ms.Write($buf, 0, $r.Count)
    } while (-not $r.EndOfMessage)
    return ([Text.Encoding]::UTF8.GetString($ms.ToArray()) | ConvertFrom-Json)
}
function Ws-Send($ws, $obj) {
    $bytes = [Text.Encoding]::UTF8.GetBytes(($obj | ConvertTo-Json -Depth 8 -Compress))
    $seg = New-Object ArraySegment[byte] -ArgumentList @(,$bytes)
    $ws.SendAsync($seg, 'Text', $true, [Threading.CancellationToken]::None).Wait(5000) | Out-Null
}
function Ws-Connect([string]$id, [string]$password, [int]$port) {
    $ws = New-Object Net.WebSockets.ClientWebSocket
    $ws.Options.AddSubProtocol('obswebsocket.json')
    $ws.ConnectAsync([Uri]"ws://127.0.0.1:$port", [Threading.CancellationToken]::None).Wait(5000) | Out-Null
    $hello = Ws-Recv $ws
    if ($hello.op -ne 0) { throw "Unerwartete Hello-Nachricht: $($hello | ConvertTo-Json -Compress)" }
    $identify = @{ op = 1; d = @{ rpcVersion = 1; eventSubscriptions = 0 } }
    if ($hello.d.authentication) {
        $sha = [Security.Cryptography.SHA256]::Create()
        $secret = [Convert]::ToBase64String($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($password + $hello.d.authentication.salt)))
        $identify.d.authentication = [Convert]::ToBase64String($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($secret + $hello.d.authentication.challenge)))
    }
    Ws-Send $ws $identify
    $ident = Ws-Recv $ws
    if ($ident.op -ne 2) { throw 'obs-websocket: Anmeldung fehlgeschlagen (Passwort falsch? setup-obs.ps1 erneut ausfuehren).' }
    $script:conns[$id] = $ws
}
function Ws-Close([string]$id) {
    $ws = $script:conns[$id]
    if ($ws) { try { $ws.CloseAsync('NormalClosure', '', [Threading.CancellationToken]::None).Wait(2000) | Out-Null } catch {}; $script:conns.Remove($id) }
}
# Obs <type> [data] [-On main|cam]. Code 207 = "OBS is not ready": bis 60 s alle 500 ms erneut fragen.
function Obs([string]$type, $data = @{}, [string]$On = 'main') {
    $ws = $script:conns[$On]
    if (-not $ws) { throw "Keine Verbindung zu OBS ($On)." }
    for ($try = 0; $try -lt 120; $try++) {
        $script:reqId++
        $id = "r$($script:reqId)"
        Ws-Send $ws @{ op = 6; d = @{ requestType = $type; requestId = $id; requestData = $data } }
        do { $m = Ws-Recv $ws } while ($m.op -ne 7 -or $m.d.requestId -ne $id)
        if ($m.d.requestStatus.result) { return $m.d.responseData }
        if ($m.d.requestStatus.code -ne 207) { throw "OBS-Anfrage $type fehlgeschlagen: $($m.d.requestStatus.comment) (Code $($m.d.requestStatus.code))" }
        if ($try -eq 0) { Log "OBS ($On) laedt noch, warte ..." }
        Start-Sleep -Milliseconds 500
    }
    throw "OBS ($On) ist nach 60 s immer noch nicht bereit ($type)."
}
function Obs-Connected([string]$On) { [bool]$script:conns[$On] }

# ---------------------------------------------------------------- OBS-Instanzen
# Beide Instanzen laufen mit --multi. Die Kamera-Instanz bekommt Port/Passwort per Kommandozeile (ueberschreibt die Plugin-Config).
function Get-ObsProcs { @(Get-CimInstance Win32_Process -Filter "Name='obs64.exe'") }
function Find-Instance([string]$profile) { Get-ObsProcs | Where-Object { $_.CommandLine -like "*--profile $profile *" -or $_.CommandLine -like "*--profile `"$profile`"*" } | Select-Object -First 1 }
function Start-Instance([string]$id) {
    if ($id -eq 'cam') {
        $args = @('--multi', '--minimize-to-tray', '--disable-updater', '--profile', 'StreamRelayCam', '--collection', 'StreamRelayCam', '--websocket_port', "$($cfg.wsPortCam)", '--websocket_password', "$($cfg.wsPassword)")
        $port = [int]$cfg.wsPortCam; $profile = 'StreamRelayCam'
    } else {
        $args = @('--multi', '--minimize-to-tray', '--disable-updater', '--profile', 'StreamRelay', '--collection', 'StreamRelay')
        $port = [int]$cfg.wsPort; $profile = 'StreamRelay'
    }
    if (-not (Find-Instance $profile)) {
        Start-Process -FilePath $obsExe -WorkingDirectory $obsBin -ArgumentList $args | Out-Null
        Log "OBS ($id) gestartet"
    }
    $sw = [Diagnostics.Stopwatch]::StartNew(); $lastErr = $null
    while ($sw.Elapsed.TotalSeconds -lt 40) {
        try { Ws-Connect $id $cfg.wsPassword $port; break } catch { $lastErr = $_; Start-Sleep -Milliseconds 700 }
    }
    if (-not (Obs-Connected $id)) { throw "Keine Verbindung zu OBS ($id, Port $port).`n$lastErr`n`nsetup-obs.ps1 erneut ausfuehren, falls der WebSocket-Server nicht aktiv ist." }
    Log "verbunden ($id)"
    # Profil/Szenensammlung sicherstellen (wenn nicht gerade gestreamt wird)
    if (-not (Obs 'GetStreamStatus' @{} $id).outputActive) {
        $p = Obs 'GetProfileList' @{} $id
        $c = Obs 'GetSceneCollectionList' @{} $id
        if (($p.profiles -notcontains $profile) -or ($c.sceneCollections -notcontains $profile)) {
            throw "OBS ($id) kennt Profil oder Szenensammlung '$profile' nicht.`nProfile: $($p.profiles -join ', ')`nSammlungen: $($c.sceneCollections -join ', ')`n`nsetup-obs.ps1 erneut ausfuehren."
        }
        if ($p.currentProfileName -ne $profile) { Obs 'SetCurrentProfile' @{ profileName = $profile } $id | Out-Null; Log "Profil korrigiert ($id, war $($p.currentProfileName))" }
        if ($c.currentSceneCollectionName -ne $profile) { Obs 'SetCurrentSceneCollection' @{ sceneCollectionName = $profile } $id | Out-Null; Log "Szenensammlung korrigiert ($id)"; Start-Sleep 1 }
    }
}
function Stop-Instance([string]$id) {
    $profile = if ($id -eq 'cam') { 'StreamRelayCam' } else { 'StreamRelay' }
    # 1) Stream stoppen und warten, bis der Output wirklich aus ist (sonst haengt das Schliessen am auslaufenden Output)
    if (Obs-Connected $id) {
        try {
            if ((Obs 'GetStreamStatus' @{} $id).outputActive) {
                Obs 'StopStream' @{} $id | Out-Null
                $sw = [Diagnostics.Stopwatch]::StartNew()
                while ($sw.Elapsed.TotalSeconds -lt 5 -and (Obs 'GetStreamStatus' @{} $id).outputActive) { Start-Sleep -Milliseconds 200 }
            }
        } catch {}
        Ws-Close $id
    }
    $proc = Find-Instance $profile
    if (-not $proc) { return }
    $procId = $proc.ProcessId
    # 2) Sauber schliessen (WM_CLOSE) und kurz warten. Die Kamera-Instanz ignoriert das Schliessen oft,
    #    deshalb nach 5 s erzwingen; die Absturz-Markierung raeumt Clear-ObsSentinel danach weg.
    & "$env:SystemRoot\System32\taskkill.exe" /PID $procId 2>&1 | Out-Null
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ((Get-Process -Id $procId -ErrorAction SilentlyContinue) -and $sw.Elapsed.TotalSeconds -lt 5) { Start-Sleep -Milliseconds 200 }
    if (Get-Process -Id $procId -ErrorAction SilentlyContinue) {
        # 3) Letzter Ausweg: erzwingen. Damit OBS beim naechsten Start nicht nach dem abgesicherten Modus fragt,
        #    entfernt Clear-ObsSentinel die Absturz-Markierung, sobald keine OBS-Instanz mehr laeuft.
        Stop-Process -Id $procId -Force -ErrorAction SilentlyContinue
        Start-Sleep 1
        $script:forcedKill = $true
        Log "OBS ($id) reagierte nicht auf Schliessen, erzwungen beendet"
    } else { Log "OBS ($id) beendet" }
}
function Clear-ObsSentinel {
    if (-not $script:forcedKill) { return }
    if (Get-Process obs64 -ErrorAction SilentlyContinue) { return }
    $dir = Join-Path $obsCfg '.sentinel'
    if (Test-Path $dir) { Get-ChildItem $dir -File -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue; Log 'Absturz-Markierung entfernt' }
    $script:forcedKill = $false
}

# ---------------------------------------------------------------- Stop
if ($Stop) {
    foreach ($id in 'main', 'cam') {
        $port = if ($id -eq 'cam') { [int]$cfg.wsPortCam } else { [int]$cfg.wsPort }
        try { Ws-Connect $id $cfg.wsPassword $port } catch {}
        Stop-Instance $id
    }
    # Rest ohne Profil-Kennung (z. B. von Hand gestartetes OBS) und andere Launcher-Instanzen (LIVE-Fenster)
    if (Get-Process obs64 -ErrorAction SilentlyContinue) {
        & "$env:SystemRoot\System32\taskkill.exe" /IM obs64.exe 2>&1 | Out-Null
        $sw = [Diagnostics.Stopwatch]::StartNew()
        while ((Get-Process obs64 -ErrorAction SilentlyContinue) -and $sw.Elapsed.TotalSeconds -lt 5) { Start-Sleep -Milliseconds 200 }
        if (Get-Process obs64 -ErrorAction SilentlyContinue) { Get-Process obs64 | Stop-Process -Force -ErrorAction SilentlyContinue; $script:forcedKill = $true; Start-Sleep 1 }
    }
    Clear-ObsSentinel
    Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" |
        Where-Object { $_.ProcessId -ne $PID -and $_.CommandLine -like '*stream.ps1*' -and $_.CommandLine -notlike '*-Stop*' } |
        ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
    Log 'Stop: fertig'
    exit 0
}

# ---------------------------------------------------------------- 0. Update-Pruefung gegen den Server
# GET https://<domain>/api/config -> clientVersion (neueste), minClientVersion (Pflicht), clientUrl (Zip).
# Zu alt fuer den Server: Update ist Pflicht. Sonst: Update anbieten, "Spaeter" = 24 h Ruhe.
function Get-InstalledVersion { try { [version]($cfg.version) } catch { [version]'0.0.0' } }
# OBS sauber beenden (WM_CLOSE wie ueber das Tray-Menue, kein Kill): Stream wird gestoppt, Konfiguration gespeichert,
# Sentinel entfernt -> kein "abgesicherter Modus"-Dialog beim naechsten Start.
function Stop-ObsGracefully {
    if (-not (Get-Process obs64 -ErrorAction SilentlyContinue)) { return $true }
    Log 'OBS laeuft noch, beende es sauber fuer das Update'
    foreach ($id in 'main', 'cam') { if (Obs-Connected $id) { try { Obs 'StopStream' @{} $id | Out-Null } catch {}; Ws-Close $id } }
    & "$env:SystemRoot\System32\taskkill.exe" /IM obs64.exe 2>&1 | Out-Null
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ((Get-Process obs64 -ErrorAction SilentlyContinue) -and $sw.Elapsed.TotalSeconds -lt 30) { Start-Sleep -Milliseconds 500 }
    if (Get-Process obs64 -ErrorAction SilentlyContinue) { return $false }
    Start-Sleep 2
    return $true
}
function Invoke-ClientUpdate([string]$zipUrl, [string]$newVersion) {
    if (-not (Stop-ObsGracefully)) { throw 'OBS liess sich nicht sauber beenden. Bitte OBS ueber das Tray-Symbol schliessen und den Launcher erneut starten.' }
    $tmp = Join-Path $env:TEMP 'pommesbude-update'
    if (Test-Path $tmp) { Remove-Item $tmp -Recurse -Force }
    New-Item -ItemType Directory -Force $tmp | Out-Null
    $zip = Join-Path $tmp 'client.zip'
    Log "Update: lade $zipUrl"
    Invoke-WebRequest -Uri $zipUrl -OutFile $zip -TimeoutSec 60 -UseBasicParsing
    Expand-Archive -Path $zip -DestinationPath (Join-Path $tmp 'pkg') -Force
    $setup = Get-ChildItem (Join-Path $tmp 'pkg') -Recurse -Filter 'setup-obs.ps1' | Select-Object -First 1
    if (-not $setup) { throw 'Im Update-Paket fehlt setup-obs.ps1.' }
    # relay.json des Betreibers mitgeben, falls vorhanden (Domain bleibt ohnehin aus launcher.json)
    Log "Update: fuehre $($setup.FullName) -Update aus"
    $p = Start-Process -FilePath "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$($setup.FullName)`"", '-Update' -Wait -PassThru -WindowStyle Hidden
    if ($p.ExitCode -ne 0) { throw "Setup meldete Fehler (Exit $($p.ExitCode)). Details im Fenster von setup-obs.ps1 oder: setup-obs.ps1 aus dem neuen Paket von Hand ausfuehren." }
    Log "Update auf $newVersion abgeschlossen, starte neuen Launcher"
    Start-Process -FilePath "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-WindowStyle', 'Hidden', '-File', "`"$here\stream.ps1`"" | Out-Null
    exit 0
}
try {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $remote = Invoke-RestMethod -Uri "https://$($cfg.domain)/api/config" -TimeoutSec 8 -UseBasicParsing
    $installed = Get-InstalledVersion
    $latest = [version]$remote.clientVersion
    $minimum = [version]$remote.minClientVersion
    $zipUrl = if ($remote.clientUrl) { if ($remote.clientUrl -like 'http*') { $remote.clientUrl } else { "https://$($cfg.domain)$($remote.clientUrl)" } } else { $null }
    Log "Version installiert $installed, Server $latest (mindestens $minimum)"
    if ($installed -lt $minimum) {
        if (-not $zipUrl) { Fail "Diese Version ($installed) ist zu alt fuer den Server (mindestens $minimum), aber der Server bietet kein Update-Paket an. Bitte neues Paket vom Betreiber holen und setup-obs.ps1 ausfuehren." }
        $r = Show-Box("Update erforderlich: Version $installed ist zu alt fuer den Server (mindestens $minimum).`n`nJetzt auf $latest aktualisieren? Ohne Update kann nicht gestreamt werden.", 'Stream', 'OKCancel', 'Warning')
        if ($r -ne 'OK') { Log 'Pflicht-Update abgelehnt, Ende'; exit 1 }
        try { Invoke-ClientUpdate $zipUrl "$latest" } catch { Fail "Update fehlgeschlagen: $_" }
    } elseif ($installed -lt $latest -and $zipUrl) {
        $snooze = 0; try { $snooze = [long]$cfg.snoozeUntil } catch {}
        if ([DateTimeOffset]::UtcNow.ToUnixTimeSeconds() -ge $snooze) {
            $r = Show-Box("Update verfuegbar: $installed -> $latest.`n`nJetzt installieren? Dauert ein paar Sekunden; ein laufender Stream wird dafuer beendet.", 'Stream', 'YesNo', 'Question')
            if ($r -eq 'Yes') {
                try { Invoke-ClientUpdate $zipUrl "$latest" } catch { Show-Box("Update fehlgeschlagen, es geht mit der alten Version weiter:`n$_", 'Stream', 'OK', 'Warning') | Out-Null }
            } else {
                $cfg | Add-Member -NotePropertyName snoozeUntil -NotePropertyValue ([DateTimeOffset]::UtcNow.ToUnixTimeSeconds() + 86400) -Force; Save-Cfg
                Log 'Update auf spaeter verschoben (24 h)'
            }
        }
    }
} catch { Log "Update-Pruefung uebersprungen: $($_.Exception.Message)" }

# ---------------------------------------------------------------- 1. Haupt-Instanz starten und verbinden
if (-not (Test-Path $obsExe)) { Fail "OBS nicht gefunden: $obsExe" }
$mainWasRunning = [bool](Find-Instance 'StreamRelay')
try { Start-Instance 'main' } catch { Fail "$_" }
$streaming = [bool](Obs 'GetStreamStatus').outputActive
$camStreaming = $false
if (Find-Instance 'StreamRelayCam') { try { Start-Instance 'cam'; $camStreaming = [bool](Obs 'GetStreamStatus' @{} 'cam').outputActive } catch { Log "Kamera-Instanz nicht erreichbar: $_" } }

# ---------------------------------------------------------------- 2. Auswahl-Listen aus OBS holen
function Get-Monitors {
    (Obs 'GetInputPropertiesListPropertyItems' @{ inputName = 'Auto Bildschirm'; propertyName = 'monitor_id' }).propertyItems |
        Where-Object { $_.itemValue } | ForEach-Object { [pscustomobject]@{ Kind = 'monitor'; Label = $_.itemName; Value = $_.itemValue } }
}
function Get-Windows {
    $skip = '^(obs64\.exe|powershell\.exe|explorer\.exe|TextInputHost\.exe|ApplicationFrameHost\.exe|SystemSettings\.exe)$'
    (Obs 'GetInputPropertiesListPropertyItems' @{ inputName = 'Auto Fenster'; propertyName = 'window' }).propertyItems |
        Where-Object { $_.itemValue -and $_.itemValue -match '^(.*):([^:]*):([^:]*)$' } |
        ForEach-Object {
            $null = $_.itemValue -match '^(.*):([^:]*):([^:]*)$'
            $exe = $Matches[3]; $title = $Matches[1]
            if ($exe -match $skip -or -not $title) { return }
            [pscustomobject]@{ Kind = 'window'; Label = "$title  ($exe)"; Value = $_.itemValue; Exe = $exe; Title = $title }
        } | Sort-Object Exe, Title
}
function Get-Cameras {
    try {
        (Obs 'GetInputPropertiesListPropertyItems' @{ inputName = 'Kamera-Liste'; propertyName = 'video_device_id' }).propertyItems |
            Where-Object { $_.itemValue } | ForEach-Object { [pscustomobject]@{ Label = $_.itemName; Value = $_.itemValue } }
    } catch { Log "Kameraliste nicht verfuegbar: $_"; @() }
}

# ---------------------------------------------------------------- 3. Picker
function Show-Picker($monitors, $windows, $cameras, $last) {
    $f = New-Object Windows.Forms.Form
    $f.Text = if ($streaming -or $camStreaming) { 'Stream wechseln' } else { 'Was soll gestreamt werden?' }
    $f.Size = New-Object Drawing.Size(620, 640); $f.StartPosition = 'CenterScreen'; $f.TopMost = $true
    $f.FormBorderStyle = 'FixedDialog'; $f.MaximizeBox = $false; $f.MinimizeBox = $false
    $f.BackColor = [Drawing.Color]::FromArgb(43, 45, 49); $f.ForeColor = [Drawing.Color]::FromArgb(219, 222, 225)
    $f.Font = New-Object Drawing.Font('Segoe UI', 10)
    $dark = [Drawing.Color]::FromArgb(30, 31, 34)

    $lv = New-Object Windows.Forms.ListView
    $lv.View = 'Details'; $lv.FullRowSelect = $true; $lv.MultiSelect = $false; $lv.HideSelection = $false; $lv.ShowGroups = $true
    $lv.Location = New-Object Drawing.Point(12, 12); $lv.Size = New-Object Drawing.Size(580, 380)
    $lv.BackColor = $dark; $lv.ForeColor = $f.ForeColor; $lv.BorderStyle = 'None'
    $lv.Columns.Add('Quelle', 400) | Out-Null; $lv.Columns.Add('Programm', 160) | Out-Null
    $gM = $lv.Groups.Add('m', 'Bildschirme'); $gW = $lv.Groups.Add('w', 'Fenster und Spiele'); $gC = $lv.Groups.Add('c', 'Kamera')
    foreach ($m in $monitors) { $it = New-Object Windows.Forms.ListViewItem($m.Label); $it.SubItems.Add('Monitor') | Out-Null; $it.Group = $gM; $it.Tag = $m; $lv.Items.Add($it) | Out-Null }
    foreach ($w in $windows) { $it = New-Object Windows.Forms.ListViewItem($w.Title); $it.SubItems.Add($w.Exe) | Out-Null; $it.Group = $gW; $it.Tag = $w; $lv.Items.Add($it) | Out-Null }
    if ($cameras.Count) {
        $it = New-Object Windows.Forms.ListViewItem('Nur Kamera (kein Bildschirm, kein Spiel)'); $it.SubItems.Add('Kamera') | Out-Null; $it.Group = $gC
        $it.Tag = [pscustomobject]@{ Kind = 'camonly'; Label = 'Nur Kamera'; Value = 'camonly' }; $lv.Items.Add($it) | Out-Null
    }
    $pre = $lv.Items | Where-Object { $_.Tag.Value -eq $last } | Select-Object -First 1
    if (-not $pre -and $lv.Items.Count) { $pre = $lv.Items[0] }
    if ($pre) { $pre.Selected = $true; $pre.EnsureVisible() }
    $f.Controls.Add($lv)

    $y = 405
    $lblA = New-Object Windows.Forms.Label; $lblA.Text = 'Ton von:'; $lblA.Location = New-Object Drawing.Point(12, ($y + 4)); $lblA.AutoSize = $true; $f.Controls.Add($lblA)
    $cbA = New-Object Windows.Forms.ComboBox; $cbA.DropDownStyle = 'DropDownList'; $cbA.Location = New-Object Drawing.Point(90, $y); $cbA.Size = New-Object Drawing.Size(502, 28)
    $cbA.BackColor = $dark; $cbA.ForeColor = $f.ForeColor
    [void]$cbA.Items.Add('(wie gewaehltes Fenster)'); [void]$cbA.Items.Add('(kein Ton)')
    foreach ($e in ($windows | Select-Object -ExpandProperty Exe -Unique | Sort-Object)) { [void]$cbA.Items.Add($e) }
    $cbA.SelectedIndex = 0
    $f.Controls.Add($cbA)

    $y = 440
    $lblC = New-Object Windows.Forms.Label; $lblC.Text = 'Kamera:'; $lblC.Location = New-Object Drawing.Point(12, ($y + 4)); $lblC.AutoSize = $true; $f.Controls.Add($lblC)
    $cbC = New-Object Windows.Forms.ComboBox; $cbC.DropDownStyle = 'DropDownList'; $cbC.Location = New-Object Drawing.Point(90, $y); $cbC.Size = New-Object Drawing.Size(300, 28)
    $cbC.BackColor = $dark; $cbC.ForeColor = $f.ForeColor
    [void]$cbC.Items.Add('(keine)')
    foreach ($c in $cameras) { [void]$cbC.Items.Add($c.Label) }
    $cbC.SelectedIndex = 0
    $preC = $cameras | Where-Object { $_.Value -eq $cfg.lastCamera } | Select-Object -First 1
    if ($preC) { $cbC.SelectedItem = $preC.Label }
    $f.Controls.Add($cbC)
    $chkC = New-Object Windows.Forms.CheckBox; $chkC.Text = 'Kamera zusaetzlich senden (720p)'; $chkC.Location = New-Object Drawing.Point(400, ($y + 2)); $chkC.AutoSize = $true
    $chkC.Checked = [bool]$cfg.lastCamOn -and [bool]$preC; $chkC.Enabled = [bool]$cameras.Count
    $f.Controls.Add($chkC)
    if (-not $cameras.Count) { $lblC.Text = 'Kamera: keine gefunden' }

    $chk = New-Object Windows.Forms.CheckBox; $chk.Text = 'Spielaufnahme (Hook) statt Fensteraufnahme, fuer Vollbild-Spiele'; $chk.Location = New-Object Drawing.Point(12, 476); $chk.AutoSize = $true
    $chk.Checked = [bool]$cfg.lastGameHook; $f.Controls.Add($chk)
    # Voice-Chat gleich mit starten (Mumble). Vorbelegt mit der letzten Wahl, beim ersten Mal an.
    $mumble = Get-MumbleExe
    $chkV = New-Object Windows.Forms.CheckBox; $chkV.Location = New-Object Drawing.Point(12, 504); $chkV.AutoSize = $true
    if ($mumble) {
        $chkV.Text = 'Voice-Chat beitreten (Mumble)' + $(if (Get-Process mumble -ErrorAction SilentlyContinue) { '  -  laeuft schon' } else { '' })
        $chkV.Checked = [bool]$cfg.lastVoiceOn
    } else { $chkV.Text = 'Voice-Chat: Mumble ist nicht installiert (Setup.cmd erneut ausfuehren)'; $chkV.Enabled = $false }
    $f.Controls.Add($chkV)
    $hint = New-Object Windows.Forms.Label; $hint.Text = 'Voice wird nie mit uebertragen (kein Desktop-Audio). Hotkeys im Stream: Strg+Alt+1/2/3.'
    $hint.Location = New-Object Drawing.Point(12, 532); $hint.AutoSize = $true; $hint.ForeColor = [Drawing.Color]::FromArgb(148, 155, 164); $f.Controls.Add($hint)

    $ok = New-Object Windows.Forms.Button; $ok.Text = if ($streaming -or $camStreaming) { 'Wechseln' } else { 'Streamen' }; $ok.Location = New-Object Drawing.Point(452, 560); $ok.Size = New-Object Drawing.Size(140, 32)
    $ok.BackColor = [Drawing.Color]::FromArgb(88, 101, 242); $ok.ForeColor = [Drawing.Color]::White; $ok.FlatStyle = 'Flat'; $ok.DialogResult = 'OK'
    $cancel = New-Object Windows.Forms.Button; $cancel.Text = 'Abbrechen'; $cancel.Location = New-Object Drawing.Point(330, 560); $cancel.Size = New-Object Drawing.Size(112, 32)
    $cancel.BackColor = [Drawing.Color]::FromArgb(49, 51, 56); $cancel.ForeColor = $f.ForeColor; $cancel.FlatStyle = 'Flat'; $cancel.DialogResult = 'Cancel'
    $f.Controls.Add($ok); $f.Controls.Add($cancel); $f.AcceptButton = $ok; $f.CancelButton = $cancel
    $lv.Add_DoubleClick({ if ($lv.SelectedItems.Count) { $f.DialogResult = 'OK'; $f.Close() } })
    $lv.Add_SelectedIndexChanged({ if ($lv.SelectedItems.Count -and $lv.SelectedItems[0].Tag.Kind -eq 'camonly') { $chkC.Checked = $true; if ($cbC.SelectedIndex -eq 0 -and $cbC.Items.Count -gt 1) { $cbC.SelectedIndex = 1 } } })
    $f.Add_Shown({ $f.Activate() })

    if ($f.ShowDialog() -ne 'OK' -or -not $lv.SelectedItems.Count) { return $null }
    $cam = $null
    if ($cbC.SelectedIndex -gt 0) { $cam = $cameras | Where-Object { $_.Label -eq $cbC.SelectedItem } | Select-Object -First 1 }
    $sel = $lv.SelectedItems[0].Tag
    if ($sel.Kind -eq 'camonly' -and -not $cam) { Show-Box('Fuer "Nur Kamera" bitte eine Kamera auswaehlen.', 'Stream', 'OK', 'Warning') | Out-Null; return (Show-Picker $monitors $windows $cameras $last) }
    return [pscustomobject]@{ Sel = $sel; Audio = $cbA.SelectedItem; GameHook = $chk.Checked; Camera = $cam; CamOn = ($chkC.Checked -and $cam) -or ($sel.Kind -eq 'camonly'); VoiceOn = ($chkV.Enabled -and $chkV.Checked) }
}

# ---------------------------------------------------------------- 4. Quellen setzen, Streams starten/stoppen
function Set-ItemEnabled($sourceName, [bool]$on) {
    $id = (Obs 'GetSceneItemId' @{ sceneName = 'Auto'; sourceName = $sourceName }).sceneItemId
    Obs 'SetSceneItemEnabled' @{ sceneName = 'Auto'; sceneItemId = $id; sceneItemEnabled = $on } | Out-Null
}
function Apply-Main($choice, $windows) {
    $sel = $choice.Sel
    if ($sel.Kind -eq 'monitor') {
        Obs 'SetInputSettings' @{ inputName = 'Auto Bildschirm'; inputSettings = @{ monitor_id = $sel.Value } } | Out-Null
        Set-ItemEnabled 'Auto Bildschirm' $true; Set-ItemEnabled 'Auto Fenster' $false; Set-ItemEnabled 'Auto Spiel' $false
    } elseif ($choice.GameHook) {
        Obs 'SetInputSettings' @{ inputName = 'Auto Spiel'; inputSettings = @{ capture_mode = 'window'; window = $sel.Value; priority = 2 } } | Out-Null
        Set-ItemEnabled 'Auto Spiel' $true; Set-ItemEnabled 'Auto Fenster' $false; Set-ItemEnabled 'Auto Bildschirm' $false
    } else {
        Obs 'SetInputSettings' @{ inputName = 'Auto Fenster'; inputSettings = @{ window = $sel.Value; priority = 1; method = 2 } } | Out-Null
        Set-ItemEnabled 'Auto Fenster' $true; Set-ItemEnabled 'Auto Spiel' $false; Set-ItemEnabled 'Auto Bildschirm' $false
    }
    $audioWin = $null
    switch -Regex ($choice.Audio) {
        '^\(wie' { if ($sel.Kind -ne 'monitor') { $audioWin = $sel.Value } }
        '^\(kein' { $audioWin = $null }
        default { $audioWin = ($windows | Where-Object { $_.Exe -eq $choice.Audio } | Select-Object -First 1).Value }
    }
    if ($audioWin) { Obs 'SetInputSettings' @{ inputName = 'Auto Ton'; inputSettings = @{ window = $audioWin; priority = 2 } } | Out-Null; Set-ItemEnabled 'Auto Ton' $true }
    else { Set-ItemEnabled 'Auto Ton' $false }
    Obs 'SetCurrentProgramScene' @{ sceneName = 'Auto' } | Out-Null
    Log "Quelle: $($sel.Label) | Ton: $($choice.Audio) | Hook: $($choice.GameHook)"
}
function Start-MainStream {
    if ((Obs 'GetStreamStatus').outputActive) { return }
    try { Obs 'StartStream' | Out-Null } catch { throw "Stream konnte nicht gestartet werden:`n$_`n`nStream-Key pruefen (Website > Mein Stream-Key) oder OBS-Log ansehen: $obsCfg\logs" }
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.Elapsed.TotalSeconds -lt 15) { Start-Sleep -Milliseconds 500; if ((Obs 'GetStreamStatus').outputActive) { $script:streaming = $true; Log 'Stream laeuft'; return } }
    throw "OBS meldet nach 15 s keinen aktiven Stream. Stream-Key pruefen (Website > Mein Stream-Key) oder OBS-Log ansehen: $obsCfg\logs"
}
function Stop-MainStream {
    try { if ((Obs 'GetStreamStatus').outputActive) { Obs 'StopStream' | Out-Null; Log 'Bildschirm-Stream gestoppt' } } catch {}
    $script:streaming = $false
}
function Start-Cam($camera) {
    if (-not (Obs-Connected 'cam')) { Start-Instance 'cam' }
    Obs 'SetInputSettings' @{ inputName = 'Kamera'; inputSettings = @{ video_device_id = $camera.Value; res_type = 1; resolution = '1280x720'; active = $true } } 'cam' | Out-Null
    # Die DirectShow-Quelle bleibt nach dem Laden ohne Geraet in einem "aktiv, aber ohne Bild"-Zustand:
    # einmal deaktivieren und wieder aktivieren (Button "Aktivieren" der Quelle), dann liefert die Kamera.
    $isActive = [bool](Obs 'GetInputSettings' @{ inputName = 'Kamera' } 'cam').inputSettings.active
    if ($isActive) { Obs 'PressInputPropertiesButton' @{ inputName = 'Kamera'; propertyName = 'activate' } 'cam' | Out-Null; Start-Sleep -Milliseconds 700 }
    Obs 'PressInputPropertiesButton' @{ inputName = 'Kamera'; propertyName = 'activate' } 'cam' | Out-Null
    Start-Sleep -Milliseconds 700
    if (-not (Obs 'GetStreamStatus' @{} 'cam').outputActive) {
        try { Obs 'StartStream' @{} 'cam' | Out-Null } catch { throw "Kamera-Stream konnte nicht gestartet werden:`n$_" }
        $sw = [Diagnostics.Stopwatch]::StartNew()
        while ($sw.Elapsed.TotalSeconds -lt 15) { Start-Sleep -Milliseconds 500; if ((Obs 'GetStreamStatus' @{} 'cam').outputActive) { break } }
        if (-not (Obs 'GetStreamStatus' @{} 'cam').outputActive) { throw 'OBS (Kamera) meldet nach 15 s keinen aktiven Stream.' }
    }
    # Unverspiegelt senden (aeltere Szenensammlungen hatten scale.x = -1); die eigene Kachel spiegelt die Website lokal.
    try {
        $scn = (Obs 'GetSceneList' @{} 'cam').currentProgramSceneName
        $item = (Obs 'GetSceneItemList' @{ sceneName = $scn } 'cam').sceneItems | Where-Object { $_.sourceName -eq 'Kamera' } | Select-Object -First 1
        if ($item) {
            $tr = (Obs 'GetSceneItemTransform' @{ sceneName = $scn; sceneItemId = $item.sceneItemId } 'cam').sceneItemTransform
            if ($tr.scaleX -lt 0) { Obs 'SetSceneItemTransform' @{ sceneName = $scn; sceneItemId = $item.sceneItemId; sceneItemTransform = @{ scaleX = [math]::Abs($tr.scaleX); scaleY = $tr.scaleY } } 'cam' | Out-Null; Log 'Kamera-Spiegelung entfernt' }
        }
    } catch { Log "Spiegelungs-Check uebersprungen: $_" }
    $script:camStreaming = $true
    $cfg.lastCamera = $camera.Value; $cfg.lastCamOn = $true; Save-Cfg
    Log "Kamera laeuft: $($camera.Label)"
}
function Stop-Cam {
    if (Obs-Connected 'cam') { try { if ((Obs 'GetStreamStatus' @{} 'cam').outputActive) { Obs 'StopStream' @{} 'cam' | Out-Null; Log 'Kamera gestoppt' } } catch {} }
    $script:camStreaming = $false
    $cfg.lastCamOn = $false; Save-Cfg
}

# ---------------------------------------------------------------- 5. Auswahl anwenden
function Apply-Choice($choice, $windows) {
    # Voice zuerst, damit Mumble schon verbindet, waehrend OBS den Stream aufbaut. Laeuft Mumble bereits, nichts anfassen
    # (die Adresse erneut zu uebergeben wuerde die Verbindung kurz trennen).
    if (Get-MumbleExe) { $cfg | Add-Member -NotePropertyName lastVoiceOn -NotePropertyValue ([bool]$choice.VoiceOn) -Force; Save-Cfg }
    if ($choice.VoiceOn -and -not (Get-Process mumble -ErrorAction SilentlyContinue)) { try { Start-Voice } catch { Log "Voice-Start fehlgeschlagen: $_" } }
    if ($choice.Sel.Kind -eq 'camonly') {
        Stop-MainStream
    } else {
        Apply-Main $choice $windows
        Start-MainStream
        $cfg.lastValue = $choice.Sel.Value; $cfg.lastGameHook = $choice.GameHook; Save-Cfg
    }
    if ($choice.CamOn -and $choice.Camera) { Start-Cam $choice.Camera } else { Stop-Cam }
    if ($choice.Sel.Kind -eq 'camonly') { $cfg.lastValue = 'camonly'; Save-Cfg }
}

$monitors = @(Get-Monitors)
$windows = @(Get-Windows)
$cameras = @(Get-Cameras)
$choice = Show-Picker $monitors $windows $cameras $cfg.lastValue
if (-not $choice) {
    Log 'abgebrochen'
    if (-not $streaming -and -not $camStreaming -and -not $mainWasRunning) { Stop-Instance 'main'; Stop-Instance 'cam' } else { Ws-Close 'main'; Ws-Close 'cam' }
    exit 0
}
try { Apply-Choice $choice $windows } catch { Fail "$_" }

# ---------------------------------------------------------------- 6. LIVE-Fenster
function Live-Text {
    $parts = @()
    if ($script:streaming) { $parts += "LIVE: $($cfg.lastValue -replace '^.*:([^:]*)$', '$1')" }
    if ($script:camStreaming) { $parts += 'Kamera an' }
    if (-not $parts) { $parts = @('kein Stream aktiv') }
    return ($parts -join '  |  ')
}
$live = New-Object Windows.Forms.Form
$live.Text = 'LIVE'; $live.Size = New-Object Drawing.Size(490, 96); $live.StartPosition = 'Manual'; $live.TopMost = $true
$live.FormBorderStyle = 'FixedToolWindow'; $live.ShowInTaskbar = $true
$area = [Windows.Forms.Screen]::PrimaryScreen.WorkingArea
$live.Location = New-Object Drawing.Point(($area.Right - 500), ($area.Bottom - 106))
$live.BackColor = [Drawing.Color]::FromArgb(43, 45, 49); $live.ForeColor = [Drawing.Color]::FromArgb(219, 222, 225); $live.Font = New-Object Drawing.Font('Segoe UI', 9)
$lbl = New-Object Windows.Forms.Label; $lbl.Location = New-Object Drawing.Point(10, 8); $lbl.Size = New-Object Drawing.Size(460, 20)
$lbl.ForeColor = [Drawing.Color]::FromArgb(35, 165, 89); $live.Controls.Add($lbl)
$lbl.Text = "$(if ($choice.Sel.Kind -eq 'camonly') { 'Nur Kamera' } else { 'LIVE: ' + $choice.Sel.Label })$(if ($camStreaming -and $choice.Sel.Kind -ne 'camonly') { '  |  Kamera an' })"
function New-LiveButton($text, $x, $w, $bg) {
    $b = New-Object Windows.Forms.Button; $b.Text = $text; $b.Location = New-Object Drawing.Point($x, 34); $b.Size = New-Object Drawing.Size($w, 28)
    $b.BackColor = $bg; $b.ForeColor = if ($bg.R -gt 150) { [Drawing.Color]::White } else { $live.ForeColor }; $b.FlatStyle = 'Flat'
    $live.Controls.Add($b); $b
}
$bSwitch = New-LiveButton 'Wechseln' 10 100 ([Drawing.Color]::FromArgb(49, 51, 56))
$bCam = New-LiveButton $(if ($camStreaming) { 'Kamera aus' } else { 'Kamera an' }) 118 100 ([Drawing.Color]::FromArgb(49, 51, 56))
$bVoice = New-LiveButton 'Voice' 226 80 ([Drawing.Color]::FromArgb(35, 165, 89))
$bStop = New-LiveButton 'Stream beenden' 314 150 ([Drawing.Color]::FromArgb(218, 55, 60))
$bCam.Enabled = [bool]$cameras.Count
$bVoice.Add_Click({ try { Start-Voice } catch { Show-Box("$_", 'Voice', 'OK', 'Error') | Out-Null } })
$bSwitch.Add_Click({
    $w = @(Get-Windows); $m = @(Get-Monitors); $c = @(Get-Cameras)
    $ch = Show-Picker $m $w $c $cfg.lastValue
    if ($ch) {
        try { Apply-Choice $ch $w } catch { Show-Box("$_", 'Stream', 'OK', 'Error') | Out-Null }
        $lbl.Text = "$(if ($ch.Sel.Kind -eq 'camonly') { 'Nur Kamera' } else { 'LIVE: ' + $ch.Sel.Label })$(if ($script:camStreaming -and $ch.Sel.Kind -ne 'camonly') { '  |  Kamera an' })"
        $bCam.Text = if ($script:camStreaming) { 'Kamera aus' } else { 'Kamera an' }
    }
})
$bCam.Add_Click({
    try {
        if ($script:camStreaming) { Stop-Cam; $bCam.Text = 'Kamera an' }
        else {
            $cams = @(Get-Cameras)
            $cam = $cams | Where-Object { $_.Value -eq $cfg.lastCamera } | Select-Object -First 1
            if (-not $cam) {
                # Kamera waehlen
                $pick = New-Object Windows.Forms.Form; $pick.Text = 'Kamera waehlen'; $pick.Size = New-Object Drawing.Size(420, 150); $pick.StartPosition = 'CenterScreen'; $pick.TopMost = $true; $pick.FormBorderStyle = 'FixedDialog'
                $pick.BackColor = $live.BackColor; $pick.ForeColor = $live.ForeColor
                $cb = New-Object Windows.Forms.ComboBox; $cb.DropDownStyle = 'DropDownList'; $cb.Location = New-Object Drawing.Point(12, 15); $cb.Size = New-Object Drawing.Size(380, 28)
                foreach ($x in $cams) { [void]$cb.Items.Add($x.Label) }; if ($cams.Count) { $cb.SelectedIndex = 0 }
                $okb = New-Object Windows.Forms.Button; $okb.Text = 'Kamera an'; $okb.Location = New-Object Drawing.Point(272, 60); $okb.Size = New-Object Drawing.Size(120, 30); $okb.DialogResult = 'OK'
                $pick.Controls.Add($cb); $pick.Controls.Add($okb); $pick.AcceptButton = $okb
                if ($pick.ShowDialog() -ne 'OK' -or $cb.SelectedIndex -lt 0) { return }
                $cam = $cams[$cb.SelectedIndex]
            }
            Start-Cam $cam; $bCam.Text = 'Kamera aus'
        }
        $lbl.Text = Live-Text
    } catch { Show-Box("$_", 'Stream', 'OK', 'Error') | Out-Null }
})
$bStop.Add_Click({
    # LIVE-Fenster sofort weg, OBS wird danach im Hintergrund beendet
    $timer.Stop(); $live.Hide()
    Stop-Instance 'main'; Stop-Instance 'cam'; Clear-ObsSentinel
    Log 'Stream beendet, OBS geschlossen'
    $live.Close()
})
$timer = New-Object Windows.Forms.Timer; $timer.Interval = 5000
$timer.Add_Tick({
    try {
        $okMain = -not $script:streaming -or (Obs 'GetStreamStatus').outputActive
        $okCam = -not $script:camStreaming -or (Obs 'GetStreamStatus' @{} 'cam').outputActive
        if (-not ($okMain -and $okCam)) { $lbl.Text = '! Stream unterbrochen, OBS verbindet neu ...'; $lbl.ForeColor = [Drawing.Color]::FromArgb(240, 178, 50) }
        elseif ($lbl.Text -like '!*') { $lbl.Text = Live-Text; $lbl.ForeColor = [Drawing.Color]::FromArgb(35, 165, 89) }
    } catch {
        if (-not (Get-Process obs64 -ErrorAction SilentlyContinue)) { $timer.Stop(); Log 'OBS beendet, LIVE-Fenster geschlossen'; $live.Close() }
        else { $lbl.Text = '! Verbindung zu OBS verloren' }
    }
})
$live.Add_Shown({ $timer.Start() })
$live.Add_FormClosed({ $timer.Stop(); Ws-Close 'main'; Ws-Close 'cam' })
[void]$live.ShowDialog()
Log '=== Ende'
