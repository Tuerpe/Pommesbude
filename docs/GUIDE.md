# Streaming and watching on your own server (1080p60)

Video, voice and chat all run on the group's own server, no Discord needed. Everything happens on **one** website; voice uses Mumble (installed by the setup).
The address is in the `relay.json` you get from the operator (field `domain`), e.g. `https://stream.example.org/`.

## 1. Register (once, 1 minute)

1. Open the website → **Register** → pick a name (lowercase, e.g. `max`) and a password.
   The name is also your stream name, so keep it short, no special characters.
2. Tell someone from the group who is already in. They click **Users → Approve**.
3. The page continues automatically. Done, you can watch.

## 2. Watching

Open the website, log in. All running streams start immediately, all muted.
- **View** bar at the top: *Standard* = game streams large in the grid, cameras small in the bottom strip. *All large*, *All small*, *Custom* = your own arrangement.
- **Drag**: move tiles between grid and strip (or ⬆/⬇ on the tile). The page remembers it.
- **Ratio**: drag the bar between grid and strip up or down. Double-click the bar = default. The grid always fits its tiles into the free space, no scrolling.
- ⤢ on a tile = only this one large, again = back.
- 🎥 cameras on/off hides all cameras entirely (saves download, about 2.5 Mbit/s per camera).
- 🔇 click = audio from exactly this stream. Click again = mute. Cameras have no audio.
- Double-click = fullscreen.
- Whoever is not streaming appears as a grey chip below.
- Your own stream and camera are not loaded (saves traffic and avoids the mirror effect). Use the chip "You are streaming → Show" to see them anyway.

Note: every running stream is about 8 Mbit/s download, a camera about 2.5 Mbit/s.

## 3. Setting up the app (one-time, 5 minutes)

Streaming is done with the **Pommesbude app** for Windows: one window with the website (streams, chat) and a bar at the bottom for **Stream starten** (start), **Kamera** (camera), **Voice** and **Stream beenden** (stop). Watching still works in any normal browser.

1. **Unpack the client package** (`pommesbude-client.zip`, available on the website at `/client/pommesbude-client.zip` or from the operator), e.g. to `C:\pommesbude`.
   Put the **`relay.json`** from the operator into the same folder (next to `Setup.cmd`). Without it the app asks once for the website address.
2. **Double-click `Setup.cmd`.** The app opens. **Log in** there as you would in the browser (or register and get approved).
3. The app asks whether to set up this PC for streaming: **Ja** (yes). A console window opens and configures everything; then the app restarts and is ready. You never have to type a password or stream key for this.
   - If OBS Studio is missing or older than version 30, the setup offers to install or upgrade it automatically (Windows asks once for admin rights). OBS then opens once by itself: close the wizard with **Cancel** and quit OBS again, the setup continues on its own.
   - If Mumble (the voice client) is missing, the setup installs it automatically and configures it (96 kbit/s Opus, low delay, RNNoise noise suppression, voice activation). It also pins the headset microphone (virtual mics such as Steam/NVIDIA/VoiceMeeter are ignored; with several real ones it asks). Mumble must be closed while the setup runs.

Afterwards **Pommesbude** is on the desktop and in the start menu. The unpacked package folder is no longer needed.

If you have the earlier version with the shortcuts "Stream starten / Stream Stop / Voice", you do not have to do anything: the next update replaces them with the app.

The setup brings what the app needs: if Microsoft's "WebView2 runtime" is missing (only on some Windows 10 PCs), `Setup.cmd` installs it first. If that fails, it sets up the earlier launcher with its three desktop shortcuts instead (name and password are then asked in the console window).

## 4. Streaming

1. In the app, click **Stream starten** at the bottom right. OBS starts in the background, the chooser appears after a few seconds.
2. **Choose** what to stream: a screen or an open window/game. Double-click or "Streamen".
   - *Ton von* (audio from): default is the audio of the chosen window. For screen streams pick the game here, otherwise the stream is silent.
   - *Spielaufnahme (Hook)*: only for games in true fullscreen. Borderless windows work without it.
   - *Kamera*: pick a webcam and tick "Kamera zusätzlich senden", then it runs as a separate 720p stream next to the picture. "Nur Kamera" in the list = webcam only, no screen.
   - *Voice-Chat beitreten (Mumble)*: when ticked, Mumble starts along with the stream and joins the channel. If Mumble is already running it is left alone. The choice is remembered.
3. While you are live, the bottom left shows **● LIVE** with the source. **Wechseln** opens the chooser again (stream keeps running), **Kamera an/aus** toggles the webcam separately, **Stream beenden** stops everything and closes OBS.
4. **Closing the window while live:** the app only hides to the tray (icon next to the clock), the stream keeps running and the website is not loaded meanwhile. Double-click the icon to bring the window back; right-click offers "Stream beenden" and "Beenden" (quit). When you are not live, closing the window quits the app.
5. Do not kill OBS via Task Manager, otherwise it asks about "safe mode" on the next start.

Hotkeys while streaming (fixed OBS scenes): `Ctrl+Alt+1/2` = monitor 1/2 (pick the monitor once in OBS), `Ctrl+Alt+3` = back to the chooser scene.

## Audio

- Only the audio of **one** application is sent (the one under "Ton von"). The voice chat never ends up in the stream.
- The microphone is not sent, you talk in the voice chat anyway.

## 5. Voice (Mumble)

- **Join**: the **Voice** button at the bottom of the app, the checkbox "Voice-Chat beitreten" in the chooser of "Stream starten" (on by default), or **🎙 Voice beitreten** at the top of the website. Mumble opens and is in the channel right away, no password, no prompts. If Mumble is already running, a second click just hands the address to it.
- Once you are in, the website shows **● Im Voice** at the top with two switches: **🎤 Mikro** (mic on/off) and **🎧 Ton** (deafen = hear nothing and mic off). Whoever is talking gets a green dot; 🔇 = mic off, 🔇🎧 = deafened. The same marks appear on the name chips and on the stream tiles.
- The website switches set a *server* mute; Mumble shows it as a red icon and only the website can lift it again. If you muted yourself inside Mumble, the website shows that but you have to unmute in Mumble.
- A user named **website** appears in Mumble: that is the website's talking indicator, it only listens and never sends.
- **Voice activation** is preset (headsets). Prefer push-to-talk: in Mumble **Settings → Audio Input → Transmission: Push To Talk**, then set the key under **Shortcuts**.
- Mute / deafen: the buttons at the top of Mumble (or set shortcuts there). Mumble minimises to the tray; closing the window quits it.
- Quality: Opus 96 kbit/s, usually under 50 ms delay. If your mic level is off, run Mumble → **Settings → Audio Wizard** once.
- Mumble missing or uninstalled: run `Setup.cmd` again (installs it) or `winget install Mumble.Mumble.Client`.

## 6. Chat

**💬 Chat** at the top right opens the group chat next to the streams (full screen on phones). Enter sends, Shift+Enter inserts a line break, links are clickable. Unread messages show as a number on the button and in the tab title. History stays on the server (last 2000 messages).

## Updates

On start, the app asks the server whether a new version exists and offers it. If the installed version is too old for the server, the update is mandatory. The update runs automatically and the app restarts afterwards; if OBS is running it is closed cleanly first. Name, stream key and settings are kept.
Manually: unpack the new package, run `Setup.cmd` and confirm the question whether to install it.

## Troubleshooting

| Problem | Fix |
|---|---|
| Picture stutters or freezes for viewers | Your upload is too weak. OBS → Settings → Output → lower bitrate from 8000 to 6000 (or 4500). |
| Game picture stays black | Set the game to "borderless window" and pick it in the chooser without the hook. For true fullscreen tick "Spielaufnahme (Hook)". |
| "Connection failed" on start | Stream key outdated or server down. Be logged in inside the app and restart it: it notices a changed key and offers to apply it. |
| I see "Waiting for approval" | Someone has to approve you under **Users**. |
| Forgot my password | Someone from the group clicks **Passwort** next to your name under **Users** on the website and sends you the temporary password. Then set your own under "Passwort". |
| Stream key leaked | Website → My stream key → **Generate new key**. The app notices this (at the latest on its next start) and offers to apply the new key. |
| "Stream starten" reports an error | Click **Stream beenden** (if shown) or quit the app via the tray icon, wait 10 s, start the app again. Details are in `%LOCALAPPDATA%\stream-relay\app.log`. |
| The app says the WebView2 runtime is missing | Run `winget install Microsoft.EdgeWebView2Runtime` in a command prompt, then start the app again. |
| Chooser window is empty or "No connection to OBS" | Quit the app (tray icon → Beenden), make sure no OBS is running, wait 10 s, try again. If it persists: run `Setup.cmd` from the package again. |
| Camera stays black | The camera is in use by another program, turn video off there. Or toggle the camera off and on in the app. |
| "Voice beitreten" on the website does nothing | Inside the app it works without a prompt. In a normal browser, it asks "Open Mumble?" at the top, confirm it (Chrome/Edge: tick "Always allow"). |
| "Voice" does nothing or says Mumble is not installed | Run `Setup.cmd` again, it installs Mumble. Then click "Voice" again. |
| Mumble asks for a certificate or shows the audio wizard | Click through once with "Next"; this only happens if Mumble was used before the setup ran. |
| Others cannot hear me / I hear nothing | Check the mute/deafen icons at the top of Mumble (red = off). Then Settings → Audio Input → Device: the headset (not "Steam Streaming Microphone" or similar). Or close Mumble and run `Setup.cmd` again, it pins the headset mic. |
| "Failed to start output" mentioning NVENC/AMD | The encoder does not match your GPU. Run `Setup.cmd` again, it picks the encoder automatically (NVIDIA, AMD, Intel or CPU). Force one: `client\setup-obs.ps1 -Encoder x264`. |
| Hotkeys do not work | Some games swallow Ctrl+Alt+number. Set other keys in OBS under Settings → Hotkeys. |

Requirement for streaming: at least **10 Mbit/s upload free** (speedtest.net), about 13 with camera. Otherwise lower the bitrate, see table.
