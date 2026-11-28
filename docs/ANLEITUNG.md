# Streamen und Zuschauen über unseren eigenen Server (1080p60)

Bild, Voice und Chat laufen über den eigenen Server, Discord wird nicht mehr gebraucht. Alles läuft über **eine** Website; Voice über Mumble (installiert das Setup).
Die Adresse steht in der `relay.json`, die ihr vom Betreiber bekommt (Feld `domain`), z. B. `https://stream.example.org/`.

## 1. Registrieren (einmalig, 1 Minute)

1. Website öffnen → **Registrieren** → Name (klein, z. B. `max`) und Passwort wählen.
   Der Name wird auch dein Stream-Name, also kurz und ohne Sonderzeichen.
2. Jemandem aus der Gruppe Bescheid sagen, der schon drin ist. Der klickt auf **Nutzer → Freigeben**.
3. Seite lädt danach automatisch weiter. Fertig, du kannst zuschauen.

## 2. Zuschauen

Website öffnen, einloggen. Alle laufenden Streams laufen sofort, alle stumm.
- **Ansicht** oben: *Standard* = Spiel-Streams groß im Raster, Kameras klein in der Leiste unten. *Alle groß*, *Alle klein*, *Eigene* = deine Zusammenstellung.
- **Ziehen**: Kacheln zwischen Raster und Leiste ziehen (oder ⬆/⬇ auf der Kachel). Die Seite merkt sich das.
- **Größenverhältnis**: Den Balken zwischen Raster und Leiste nach oben oder unten ziehen. Doppelklick auf den Balken = Standard. Das große Raster passt seine Kacheln immer in den freien Platz, ohne Scrollen.
- ⤢ auf einer Kachel = nur diese groß, nochmal = zurück.
- 🎥 Kameras an/aus blendet alle Kameras komplett aus (spart Download, ca. 2,5 Mbit/s je Kamera).
- 🔇 anklicken = Ton von genau diesem Stream. Nochmal klicken = wieder stumm. Kameras haben keinen Ton.
- Doppelklick = Vollbild.
- Wer gerade nicht streamt, steht als grauer Chip unter dem Raster.
- Dein eigener Stream wird nicht geladen (spart Traffic und verhindert den Spiegel-Effekt). Über den Chip "Du streamst gerade → Anzeigen" kannst du ihn trotzdem einblenden.

Hinweis: Jeder laufende Stream sind ca. 8 Mbit/s Download. Bei 3 Streams also ca. 24 Mbit/s.

## 3. Die App einrichten (einmalig, 5 Minuten)

Zum Streamen gibt es die **Pommesbude-App** für Windows: ein Fenster mit der Website (Streams, Chat) und einer Leiste unten für **Stream starten**, **Kamera**, **Voice** und **Stream beenden**. Zuschauen geht weiterhin auch im normalen Browser.

1. **Client-Paket entpacken** (`pommesbude-client.zip`, gibt es auf der Website unter `/client/pommesbude-client.zip` oder vom Betreiber), z. B. nach `C:\pommesbude`.
   Die **`relay.json`** vom Betreiber in denselben Ordner legen (neben `Setup.cmd`). Ohne die Datei fragt die App einmal nach der Adresse der Website.
2. **Doppelklick auf `Setup.cmd`.** Die App öffnet sich. Dort wie im Browser **anmelden** (oder registrieren und freigeben lassen).
3. Die App fragt, ob sie diesen PC zum Streamen einrichten soll: **Ja**. Es öffnet sich ein Konsolenfenster, das alles einstellt; danach startet die App neu und ist fertig. Passwort oder Stream-Key muss man dafür nirgends eintippen.
   - Fehlt OBS Studio oder ist es älter als Version 30, bietet das Setup an, es automatisch zu installieren bzw. zu aktualisieren (Windows fragt dabei einmal nach Admin-Rechten). OBS öffnet sich danach einmal von selbst: den Assistenten mit **Abbrechen** schließen und OBS wieder beenden, das Setup läuft dann von selbst weiter.
   - Fehlt Mumble (Voice-Programm), installiert das Setup es automatisch mit und stellt es passend ein (96 kbit/s Opus, geringe Verzögerung, RNNoise-Rauschfilter, Sprachaktivierung). Das Headset-Mikro wird dabei fest eingetragen (virtuelle Mikros wie Steam/NVIDIA/VoiceMeeter ignoriert das Setup; gibt es mehrere echte, fragt es). Mumble muss dabei geschlossen sein.

Danach liegt auf dem Desktop und im Startmenü **Pommesbude**. Den entpackten Paketordner braucht man nicht mehr.

Wer die frühere Version mit den Verknüpfungen "Stream starten / Stream Stop / Voice" hat, muss nichts tun: Das nächste Update ersetzt sie durch die App.

Was die App braucht, bringt das Setup mit: Fehlt die "WebView2-Laufzeit" von Microsoft (nur auf manchen Windows-10-PCs), installiert `Setup.cmd` sie zuerst. Klappt das nicht, richtet es wie früher den Launcher mit den drei Desktop-Verknüpfungen ein (Name und Passwort werden dann im Konsolenfenster abgefragt).

## 4. Streamen

1. In der App unten rechts **Stream starten**. OBS startet im Hintergrund, nach ein paar Sekunden erscheint das Auswahlfenster.
2. **Auswählen**, was gestreamt wird: einen Bildschirm oder ein offenes Fenster/Spiel. Doppelklick oder "Streamen".
   - *Ton von*: Standard ist der Ton des gewählten Fensters. Bei Bildschirm-Streams hier das Spiel wählen, sonst ist der Stream stumm.
   - *Spielaufnahme (Hook)*: nur für Spiele im echten Vollbild anhaken. Randlose Fenster gehen ohne.
   - *Kamera*: Webcam auswählen und "Kamera zusätzlich senden" anhaken, dann läuft sie als eigener 720p-Stream neben dem Bild. "Nur Kamera" in der Liste = nur die Webcam ohne Bildschirm.
   - *Voice-Chat beitreten (Mumble)*: angehakt startet Mumble gleich mit und ist im Sprachkanal, bevor der Stream steht. Läuft Mumble schon, bleibt es unberührt. Die Wahl wird gemerkt.
3. Solange du live bist, steht unten links **● LIVE** mit der Quelle. **Wechseln** öffnet die Auswahl erneut (Stream läuft dabei weiter), **Kamera an/aus** schaltet die Webcam einzeln, **Stream beenden** stoppt alles und schließt OBS.
4. **Fenster schließen, während du live bist:** Die App verschwindet nur ins Tray (Symbol unten rechts neben der Uhr), der Stream läuft weiter und die Website wird solange nicht geladen. Doppelklick auf das Symbol holt das Fenster zurück, Rechtsklick bietet "Stream beenden" und "Beenden". Bist du nicht live, beendet Schließen die App.
5. OBS nicht über den Task-Manager abschießen, sonst fragt es beim nächsten Start nach dem "abgesicherten Modus".

Hotkeys im laufenden Stream (feste Szenen aus OBS): `Strg+Alt+1/2` = Monitor 1/2 (einmalig in OBS den Monitor wählen), `Strg+Alt+3` = zurück zur Auswahl-Szene.

## Ton

- Es wird nur der Ton **einer** Anwendung übertragen (die im Auswahlfenster unter "Ton von" steht). Der Voice-Chat landet nie im Stream.
- Mikrofon wird nicht übertragen, ihr redet ja im Voice.

## 5. Voice (Mumble)

- **Beitreten**: Knopf **Voice** unten in der App, Häkchen "Voice-Chat beitreten" im Auswahlfenster von "Stream starten" (Standard: an), oder auf der Website oben **🎙 Voice beitreten**. Mumble öffnet sich und ist sofort im Sprachkanal, kein Passwort, keine Rückfrage. Läuft Mumble schon, passiert beim zweiten Klick nichts Schlimmes.
- Bist du drin, zeigt die Website oben **● Im Voice** mit zwei Schaltern: **🎤 Mikro an/aus** und **🎧 Ton an/Taub** (Taub = nichts hören und Mikro aus). Wer gerade spricht, bekommt einen grünen Punkt; 🔇 = Mikro aus, 🔇🎧 = taub. Das steht auch an den Namens-Chips und an den Stream-Kacheln.
- Die Schalter auf der Website setzen ein *Server*-Stumm; in Mumble siehst du es als rotes Symbol und hebst es auch nur über die Website wieder auf. Hast du dich in Mumble selbst stummgeschaltet, zeigt die Website das an, aufheben musst du es dann in Mumble.
- In Mumble taucht ein Nutzer **website** auf: das ist die Sprech-Anzeige der Website, er hört nur zu und sendet nie.
- **Sprachaktivierung** ist voreingestellt (Headset). Lieber Push-to-talk: in Mumble **Einstellungen → Audioeingabe → Übertragung: Push-to-Talk**, dann unter **Tastenkürzel** die Taste setzen.
- Mikro stumm / Ton aus: die Knöpfe oben in Mumble (oder eigene Tastenkürzel dort setzen). Mumble minimiert sich ins Tray; Fenster schließen beendet es.
- Qualität: Opus 96 kbit/s, Verzögerung meist unter 50 ms. Bei Problemen mit der Mikro-Lautstärke einmal Mumble → **Einstellungen → Audio-Assistent** durchklicken.
- Mumble fehlt oder wurde deinstalliert: `Setup.cmd` erneut ausführen (installiert es) oder `winget install Mumble.Mumble.Client`.

## 6. Chat

Oben rechts **💬 Chat** öffnet den Gruppen-Chat neben den Streams (am Handy als Vollbild). Enter sendet, Shift+Enter macht eine neue Zeile, Links sind anklickbar. Ungelesene Nachrichten stehen als Zahl am Knopf und im Tab-Titel. Der Verlauf bleibt auf dem Server (die letzten 2000 Nachrichten).

## Updates

Beim Start prüft die App beim Server, ob es eine neue Version gibt, und bietet sie an. Ist die installierte Version zu alt für den Server, ist das Update Pflicht. Das Update läuft automatisch und die App startet danach neu; läuft OBS gerade, wird es dafür sauber beendet. Name, Stream-Key und Einstellungen bleiben erhalten.
Manuell: neues Paket entpacken, `Setup.cmd` ausführen und die Frage "jetzt installieren?" bestätigen.

## Wenn etwas nicht geht

| Problem | Lösung |
|---|---|
| Bild ruckelt oder friert bei Zuschauern | Dein Upload ist zu schwach. OBS öffnen → Einstellungen → Ausgabe → Bitrate von 8000 auf 6000 (oder 4500) senken. |
| Spiel bleibt schwarz | Spiel auf "Randloses Fenster" stellen und im Auswahlfenster ohne Hook wählen. Bei echtem Vollbild das Häkchen "Spielaufnahme (Hook)" setzen. |
| "Verbindung fehlgeschlagen" beim Start | Stream-Key veraltet oder Server down. In der App angemeldet sein und sie neu starten: Sie bemerkt einen geänderten Key und bietet an, ihn zu übernehmen. |
| Ich sehe "Warte auf Freigabe" | Jemand muss dich unter **Nutzer** freigeben. |
| Passwort vergessen | Jemand aus der Gruppe klickt auf der Website unter **Nutzer** bei deinem Namen auf **Passwort** und schickt dir das Startpasswort (z. B. im Chat). Danach unter "Passwort" ein eigenes setzen. |
| Stream-Key ist jemandem bekannt geworden | Website → Mein Stream-Key → **Neuen Key erzeugen**. Die App bemerkt das (spätestens beim nächsten Start) und bietet an, den neuen Key zu übernehmen. |
| "Stream starten" meldet einen Fehler | **Stream beenden** (falls sichtbar) oder die App über das Tray-Symbol beenden, 10 s warten, App neu starten. Details stehen in `%LOCALAPPDATA%\stream-relay\app.log`. |
| Die App meldet, dass die WebView2-Laufzeit fehlt | `winget install Microsoft.EdgeWebView2Runtime` in einer Eingabeaufforderung, dann die App neu starten. |
| Auswahlfenster ist leer oder Fehler "Keine Verbindung zu OBS" | App beenden (Tray-Symbol → Beenden), prüfen, dass kein OBS mehr läuft, 10 s warten, nochmal. Bleibt es: `Setup.cmd` aus dem Paket erneut ausführen. |
| Kamera bleibt schwarz | Kamera wird gerade von einem anderen Programm benutzt, dort Video aus. Oder in der App Kamera aus und wieder an. |
| "Voice beitreten" auf der Website tut nichts | In der App geht es ohne Rückfrage. Im normalen Browser fragt dieser oben "Mumble öffnen?", das bestätigen (Chrome/Edge: "Immer erlauben" anhaken). |
| "Voice" tut nichts oder meldet "Mumble ist nicht installiert" | `Setup.cmd` erneut ausführen, das installiert Mumble. Danach nochmal "Voice". |
| Mumble fragt nach einem Zertifikat oder zeigt den Audio-Assistenten | Einmal mit "Weiter" durchklicken, das kommt nur, wenn Mumble schon vor dem Setup benutzt wurde. |
| Andere hören mich nicht / ich höre nichts | In Mumble oben prüfen, ob Mikro oder Lautsprecher stummgeschaltet sind (rote Symbole). Dann Einstellungen → Audioeingabe → Gerät: das Headset (nicht „Steam Streaming Microphone“ o. ä.). Oder Mumble schließen und `Setup.cmd` erneut ausführen, das trägt das Headset-Mikro ein. |
| "Starten der Ausgabe fehlgeschlagen" mit Hinweis auf NVENC/AMD | Der Encoder passt nicht zur Grafikkarte. `Setup.cmd` erneut ausführen, es wählt den Encoder automatisch (NVIDIA, AMD, Intel oder CPU). Erzwingen: `client\setup-obs.ps1 -Encoder x264`. |
| Hotkeys wirken nicht | Manche Spiele schlucken Strg+Alt+Zahl. In OBS unter Einstellungen → Hotkeys andere Tasten setzen. |

Voraussetzung zum Streamen: mindestens **10 Mbit/s Upload frei** (speedtest.net), mit Kamera ca. 13. Sonst Bitrate senken, siehe Tabelle.
