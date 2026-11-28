@echo off
rem Pommesbude Client-Setup: Doppelklick genuegt.
setlocal
set "PKG=%~dp0"
title Pommesbude Setup
rem "Aus dem Internet"-Markierung aller Paketdateien entfernen, sonst fragt Windows bei jedem Skript und bei der App nach.
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-ChildItem -LiteralPath \"%PKG%.\" -Recurse -File | Unblock-File -ErrorAction SilentlyContinue"
rem Normalfall: Voraussetzungen der App pruefen (WebView2-Laufzeit wird bei Bedarf installiert), dann die App starten.
rem Dort auf der Website anmelden; die App richtet den PC danach selbst ein (OBS, Mumble, Profile).
rem Kann die App hier nicht laufen: Setup wie frueher im Konsolenfenster (Launcher mit Desktop-Verknuepfungen).
powershell -NoProfile -ExecutionPolicy Bypass -File "%PKG%client\setup-obs.ps1" -Prepare
if errorlevel 1 goto console
start "" "%PKG%app\Pommesbude.exe"
goto end
:console
powershell -NoProfile -ExecutionPolicy Bypass -File "%PKG%client\setup-obs.ps1"
:end
endlocal
