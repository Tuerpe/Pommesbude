// OBS-Steuerung per obs-websocket v5 (Portierung des bisherigen Launchers stream.ps1).
// Zwei OBS-Instanzen mit --multi: "main" (Profil StreamRelay, Bildschirm/Spiel) und "cam" (Profil StreamRelayCam, Pfad <name>-cam).
// Alle Methoden blockieren und werden vom Hauptfenster auf einem Hintergrund-Thread aufgerufen (nie parallel).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Pommesbude
{
    class ObsConn
    {
        ClientWebSocket ws;
        int reqId;
        public bool Alive => ws != null && ws.State == WebSocketState.Open;

        public static ObsConn Connect(int port, string password)
        {
            var c = new ObsConn { ws = new ClientWebSocket() };
            c.ws.Options.AddSubProtocol("obswebsocket.json");
            if (!c.ws.ConnectAsync(new Uri("ws://127.0.0.1:" + port), CancellationToken.None).Wait(5000)) throw new Exception("obs-websocket nicht erreichbar (Timeout).");
            var hello = c.Recv();
            if (J.Int(hello, "op") != 0) throw new Exception("Unerwartete Hello-Nachricht von OBS.");
            var d = new Dictionary<string, object> { ["rpcVersion"] = 1, ["eventSubscriptions"] = 0 };
            if (J.Get(hello, "d", "authentication") != null)
            {
                using (var sha = SHA256.Create())
                {
                    var secret = Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(password + J.Str(hello, "d", "authentication", "salt"))));
                    d["authentication"] = Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(secret + J.Str(hello, "d", "authentication", "challenge"))));
                }
            }
            c.Send(new Dictionary<string, object> { ["op"] = 1, ["d"] = d });
            var ident = c.Recv();
            if (J.Int(ident, "op") != 2) throw new Exception("obs-websocket: Anmeldung fehlgeschlagen (Passwort falsch? Einrichtung erneut ausführen).");
            return c;
        }

        Dictionary<string, object> Recv()
        {
            var buf = new byte[65536];
            using (var ms = new MemoryStream())
            {
                WebSocketReceiveResult r;
                do
                {
                    var t = ws.ReceiveAsync(new ArraySegment<byte>(buf), CancellationToken.None);
                    if (!t.Wait(8000)) throw new Exception("obs-websocket antwortet nicht (Timeout).");
                    r = t.Result;
                    if (r.MessageType == WebSocketMessageType.Close) throw new Exception("OBS hat die Verbindung geschlossen.");
                    ms.Write(buf, 0, r.Count);
                } while (!r.EndOfMessage);
                return J.Obj(Encoding.UTF8.GetString(ms.ToArray()));
            }
        }
        void Send(object o)
        {
            var bytes = Encoding.UTF8.GetBytes(J.To(o));
            if (!ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None).Wait(5000)) throw new Exception("obs-websocket nimmt keine Daten an (Timeout).");
        }

        // Code 207 = "OBS is not ready": bis 60 s alle 500 ms erneut fragen.
        public object Req(string type, object data = null)
        {
            for (int attempt = 0; attempt < 120; attempt++)
            {
                var id = "r" + (++reqId);
                Send(new Dictionary<string, object> { ["op"] = 6, ["d"] = new Dictionary<string, object> { ["requestType"] = type, ["requestId"] = id, ["requestData"] = data ?? new Dictionary<string, object>() } });
                Dictionary<string, object> m;
                do { m = Recv(); } while (J.Int(m, "op") != 7 || J.Str(m, "d", "requestId") != id);
                if (J.Bool(m, "d", "requestStatus", "result")) return J.Get(m, "d", "responseData");
                int code = J.Int(m, "d", "requestStatus", "code");
                if (code != 207) throw new Exception("OBS-Anfrage " + type + " fehlgeschlagen: " + J.Str(m, "d", "requestStatus", "comment") + " (Code " + code + ")");
                if (attempt == 0) Log.Write("OBS lädt noch, warte ...");
                Thread.Sleep(500);
            }
            throw new Exception("OBS ist nach 60 s immer noch nicht bereit (" + type + ").");
        }
        public bool StreamActive => J.Bool(Req("GetStreamStatus"), "outputActive");
        public void Close()
        {
            try { if (Alive) ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None).Wait(2000); } catch { }
            try { ws?.Dispose(); } catch { }
            ws = null;
        }
    }

    class Source
    {
        public string Kind, Label, Value, Exe, Title;
        public override string ToString() => Label;
    }
    class Choice
    {
        public Source Sel;
        public int AudioMode;        // 0 = wie gewaehltes Fenster, 1 = kein Ton, 2 = AudioExe
        public string AudioExe;
        public bool GameHook, CamOn, VoiceOn;
        public Source Camera;
    }
    enum ObsHealth { Idle, Ok, Interrupted, ConnectionLost, Gone }

    class Obs
    {
        readonly Config cfg;
        ObsConn main, cam;
        bool forcedKill;
        public bool Streaming, CamStreaming;
        public bool StartedMain;            // diese App hat die Haupt-Instanz gestartet (nach Abbruch wieder schliessen)
        public string LiveLabel = "";

        public Obs(Config cfg) { this.cfg = cfg; }
        public bool Connected => main != null && main.Alive;
        string ObsBin => Path.GetDirectoryName(cfg.ObsExe);

        // ---------------------------------------------------------------- Instanzen
        static List<KeyValuePair<int, string>> ObsProcs()
        {
            var list = new List<KeyValuePair<int, string>>();
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='obs64.exe'"))
                    foreach (ManagementObject o in s.Get())
                        list.Add(new KeyValuePair<int, string>(Convert.ToInt32(o["ProcessId"]), Convert.ToString(o["CommandLine"]) ?? ""));
            }
            catch (Exception ex) { Log.Write("Prozessliste nicht lesbar: " + ex.Message); }
            return list;
        }
        static int FindInstance(string profile)
        {
            foreach (var p in ObsProcs())
                if ((p.Value + " ").Contains("--profile " + profile + " ") || p.Value.Contains("--profile \"" + profile + "\"")) return p.Key;
            return 0;
        }
        static bool AnyObs => Process.GetProcessesByName("obs64").Length > 0;
        public static bool MainInstanceRunning => FindInstance("StreamRelay") != 0;

        void StartInstance(bool isCam)
        {
            string profile = isCam ? "StreamRelayCam" : "StreamRelay";
            int port = isCam ? cfg.WsPortCam : cfg.WsPort;
            string args = "--multi --minimize-to-tray --disable-updater --profile " + profile + " --collection " + profile;
            // Die Kamera-Instanz bekommt Port/Passwort per Kommandozeile (ueberschreibt die Plugin-Config).
            if (isCam) args += " --websocket_port " + port + " --websocket_password " + cfg.WsPassword;
            if (FindInstance(profile) == 0)
            {
                if (!File.Exists(cfg.ObsExe)) throw new Exception("OBS nicht gefunden: " + cfg.ObsExe);
                Process.Start(new ProcessStartInfo(cfg.ObsExe, args) { WorkingDirectory = ObsBin, UseShellExecute = false });
                if (!isCam) StartedMain = true;
                Log.Write("OBS (" + profile + ") gestartet");
            }
            ObsConn c = null; Exception last = null;
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalSeconds < 40)
            {
                try { c = ObsConn.Connect(port, cfg.WsPassword); break; } catch (Exception ex) { last = ex.InnerException ?? ex; Thread.Sleep(700); }
            }
            if (c == null) throw new Exception("Keine Verbindung zu OBS (" + profile + ", Port " + port + ").\n" + last?.Message + "\n\nEinrichtung erneut ausführen, falls der WebSocket-Server nicht aktiv ist.");
            if (isCam) cam = c; else main = c;
            Log.Write("verbunden (" + profile + ")");
            // Profil/Szenensammlung sicherstellen (wenn nicht gerade gestreamt wird)
            if (!c.StreamActive)
            {
                var p = c.Req("GetProfileList"); var s = c.Req("GetSceneCollectionList");
                if (!J.Arr(p, "profiles").Any(x => (string)x == profile) || !J.Arr(s, "sceneCollections").Any(x => (string)x == profile))
                    throw new Exception("OBS kennt Profil oder Szenensammlung '" + profile + "' nicht. Einrichtung erneut ausführen.");
                if (J.Str(p, "currentProfileName") != profile) { c.Req("SetCurrentProfile", new { profileName = profile }); Log.Write("Profil korrigiert (" + profile + ")"); }
                if (J.Str(s, "currentSceneCollectionName") != profile) { c.Req("SetCurrentSceneCollection", new { sceneCollectionName = profile }); Log.Write("Szenensammlung korrigiert (" + profile + ")"); Thread.Sleep(1000); }
            }
        }

        static bool Running(int pid) { try { return !Process.GetProcessById(pid).HasExited; } catch { return false; } }
        static void TaskKill(string args)
        {
            try
            {
                var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "taskkill.exe"), args) { UseShellExecute = false, CreateNoWindow = true });
                p.WaitForExit(5000);
            }
            catch (Exception ex) { Log.Write("taskkill fehlgeschlagen: " + ex.Message); }
        }
        void StopInstance(bool isCam)
        {
            string profile = isCam ? "StreamRelayCam" : "StreamRelay";
            var c = isCam ? cam : main;
            // 1) Stream stoppen und warten, bis der Output wirklich aus ist (sonst haengt das Schliessen am auslaufenden Output)
            if (c != null && c.Alive)
            {
                try
                {
                    if (c.StreamActive)
                    {
                        c.Req("StopStream");
                        var sw0 = Stopwatch.StartNew();
                        while (sw0.Elapsed.TotalSeconds < 5 && c.StreamActive) Thread.Sleep(200);
                    }
                }
                catch { }
            }
            c?.Close();
            if (isCam) cam = null; else main = null;
            int pid = FindInstance(profile);
            if (pid == 0) return;
            // 2) Sauber schliessen (WM_CLOSE, ohne /F) und kurz warten. Die Kamera-Instanz ignoriert das Schliessen oft,
            //    deshalb nach 5 s erzwingen; die Absturz-Markierung raeumt ClearSentinel danach weg.
            TaskKill("/PID " + pid);
            var sw = Stopwatch.StartNew();
            while (Running(pid) && sw.Elapsed.TotalSeconds < 5) Thread.Sleep(200);
            if (Running(pid))
            {
                try { Process.GetProcessById(pid).Kill(); } catch { }
                Thread.Sleep(1000);
                forcedKill = true;
                Log.Write("OBS (" + profile + ") reagierte nicht auf Schließen, erzwungen beendet");
            }
            else Log.Write("OBS (" + profile + ") beendet");
        }
        // Nach erzwungenem Beenden fragt OBS sonst beim naechsten Start nach dem abgesicherten Modus.
        void ClearSentinel()
        {
            if (!forcedKill || AnyObs) return;
            try
            {
                var dir = Path.Combine(Paths.ObsConfigDir, ".sentinel");
                if (Directory.Exists(dir)) { foreach (var f in Directory.GetFiles(dir)) File.Delete(f); Log.Write("Absturz-Markierung entfernt"); }
            }
            catch { }
            forcedKill = false;
        }

        // ---------------------------------------------------------------- oeffentliche Ablaeufe
        // Beim App-Start: laeuft schon eine Instanz (z. B. App wurde waehrend des Streams beendet), Zustand uebernehmen.
        public bool AttachIfRunning()
        {
            if (FindInstance("StreamRelay") == 0 && FindInstance("StreamRelayCam") == 0) return false;
            try
            {
                if (FindInstance("StreamRelay") != 0) { StartInstance(false); Streaming = main.StreamActive; }
                if (FindInstance("StreamRelayCam") != 0) { StartInstance(true); CamStreaming = cam.StreamActive; }
                if (Streaming) LiveLabel = LabelFromLast(cfg.S("lastValue"));
                return true;
            }
            catch (Exception ex) { Log.Write("Laufendes OBS nicht übernommen: " + ex.Message); return false; }
        }
        static string LabelFromLast(string v)
        {
            if (v.StartsWith(@"\\?\DISPLAY", StringComparison.OrdinalIgnoreCase)) return "Bildschirm";
            var m = Regex.Match(v, "^(.*):([^:]*):([^:]*)$");
            return m.Success ? m.Groups[1].Value + "  (" + m.Groups[3].Value + ")" : v;
        }

        public void EnsureMain()
        {
            if (!Connected) StartInstance(false);
            Streaming = main.StreamActive;
            if ((cam == null || !cam.Alive) && FindInstance("StreamRelayCam") != 0)
            {
                try { StartInstance(true); CamStreaming = cam.StreamActive; } catch (Exception ex) { Log.Write("Kamera-Instanz nicht erreichbar: " + ex.Message); }
            }
        }

        IEnumerable<object> PropItems(ObsConn c, string input, string prop) =>
            J.Arr(c.Req("GetInputPropertiesListPropertyItems", new { inputName = input, propertyName = prop }), "propertyItems");

        public List<Source> Monitors() =>
            PropItems(main, "Auto Bildschirm", "monitor_id").Where(i => J.Str(i, "itemValue") != "")
                .Select(i => new Source { Kind = "monitor", Label = J.Str(i, "itemName"), Value = J.Str(i, "itemValue") }).ToList();

        public List<Source> Windows()
        {
            var skip = new Regex(@"^(obs64\.exe|powershell\.exe|explorer\.exe|TextInputHost\.exe|ApplicationFrameHost\.exe|SystemSettings\.exe|Pommesbude\.exe|msedgewebview2\.exe)$", RegexOptions.IgnoreCase);
            var list = new List<Source>();
            foreach (var i in PropItems(main, "Auto Fenster", "window"))
            {
                var m = Regex.Match(J.Str(i, "itemValue"), "^(.*):([^:]*):([^:]*)$");   // Titel:Klasse:Programm
                if (!m.Success) continue;
                string title = m.Groups[1].Value, exe = m.Groups[3].Value;
                if (title == "" || skip.IsMatch(exe)) continue;
                list.Add(new Source { Kind = "window", Label = title + "  (" + exe + ")", Value = J.Str(i, "itemValue"), Exe = exe, Title = title });
            }
            return list.OrderBy(s => s.Exe, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.Title, StringComparer.OrdinalIgnoreCase).ToList();
        }
        public List<Source> Cameras()
        {
            try
            {
                return PropItems(main, "Kamera-Liste", "video_device_id").Where(i => J.Str(i, "itemValue") != "")
                    .Select(i => new Source { Kind = "camera", Label = J.Str(i, "itemName"), Value = J.Str(i, "itemValue") }).ToList();
            }
            catch (Exception ex) { Log.Write("Kameraliste nicht verfügbar: " + ex.Message); return new List<Source>(); }
        }

        void SetItemEnabled(string source, bool on)
        {
            int id = J.Int(main.Req("GetSceneItemId", new { sceneName = "Auto", sourceName = source }), "sceneItemId");
            main.Req("SetSceneItemEnabled", new { sceneName = "Auto", sceneItemId = id, sceneItemEnabled = on });
        }
        void ApplyMain(Choice ch, List<Source> windows)
        {
            var sel = ch.Sel;
            if (sel.Kind == "monitor")
            {
                main.Req("SetInputSettings", new { inputName = "Auto Bildschirm", inputSettings = new { monitor_id = sel.Value } });
                SetItemEnabled("Auto Bildschirm", true); SetItemEnabled("Auto Fenster", false); SetItemEnabled("Auto Spiel", false);
            }
            else if (ch.GameHook)
            {
                main.Req("SetInputSettings", new { inputName = "Auto Spiel", inputSettings = new { capture_mode = "window", window = sel.Value, priority = 2 } });
                SetItemEnabled("Auto Spiel", true); SetItemEnabled("Auto Fenster", false); SetItemEnabled("Auto Bildschirm", false);
            }
            else
            {
                main.Req("SetInputSettings", new { inputName = "Auto Fenster", inputSettings = new { window = sel.Value, priority = 1, method = 2 } });
                SetItemEnabled("Auto Fenster", true); SetItemEnabled("Auto Spiel", false); SetItemEnabled("Auto Bildschirm", false);
            }
            string audioWin = null;
            if (ch.AudioMode == 0) { if (sel.Kind != "monitor") audioWin = sel.Value; }
            else if (ch.AudioMode == 2) audioWin = windows.FirstOrDefault(w => w.Exe == ch.AudioExe)?.Value;
            if (audioWin != null)
            {
                main.Req("SetInputSettings", new { inputName = "Auto Ton", inputSettings = new { window = audioWin, priority = 2 } });
                SetItemEnabled("Auto Ton", true);
            }
            else SetItemEnabled("Auto Ton", false);
            main.Req("SetCurrentProgramScene", new { sceneName = "Auto" });
            Log.Write("Quelle: " + sel.Label + " | Ton: " + (ch.AudioMode == 0 ? "wie Fenster" : ch.AudioMode == 1 ? "kein" : ch.AudioExe) + " | Hook: " + ch.GameHook);
        }
        void StartMainStream()
        {
            string hint = "\n\nStream-Key prüfen (Website > Mein Stream-Key) oder OBS-Log ansehen: " + Path.Combine(Paths.ObsConfigDir, "logs");
            if (main.StreamActive) { Streaming = true; return; }
            try { main.Req("StartStream"); } catch (Exception ex) { throw new Exception("Stream konnte nicht gestartet werden:\n" + ex.Message + hint); }
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalSeconds < 15)
            {
                Thread.Sleep(500);
                if (main.StreamActive) { Streaming = true; Log.Write("Stream läuft"); return; }
            }
            throw new Exception("OBS meldet nach 15 s keinen aktiven Stream." + hint);
        }
        void StopMainStream()
        {
            try { if (Connected && main.StreamActive) { main.Req("StopStream"); Log.Write("Bildschirm-Stream gestoppt"); } } catch { }
            Streaming = false;
        }
        public void StartCam(Source camera)
        {
            if (cam == null || !cam.Alive) StartInstance(true);
            cam.Req("SetInputSettings", new { inputName = "Kamera", inputSettings = new { video_device_id = camera.Value, res_type = 1, resolution = "1280x720", active = true } });
            // Die DirectShow-Quelle bleibt nach dem Laden ohne Geraet in einem "aktiv, aber ohne Bild"-Zustand:
            // einmal deaktivieren und wieder aktivieren (Button "Aktivieren" der Quelle), dann liefert die Kamera.
            bool active = J.Bool(cam.Req("GetInputSettings", new { inputName = "Kamera" }), "inputSettings", "active");
            if (active) { cam.Req("PressInputPropertiesButton", new { inputName = "Kamera", propertyName = "activate" }); Thread.Sleep(700); }
            cam.Req("PressInputPropertiesButton", new { inputName = "Kamera", propertyName = "activate" });
            Thread.Sleep(700);
            if (!cam.StreamActive)
            {
                try { cam.Req("StartStream"); } catch (Exception ex) { throw new Exception("Kamera-Stream konnte nicht gestartet werden:\n" + ex.Message); }
                var sw = Stopwatch.StartNew();
                while (sw.Elapsed.TotalSeconds < 15) { Thread.Sleep(500); if (cam.StreamActive) break; }
                if (!cam.StreamActive) throw new Exception("OBS (Kamera) meldet nach 15 s keinen aktiven Stream.");
            }
            // Unverspiegelt senden (aeltere Szenensammlungen hatten scale.x = -1); die eigene Kachel spiegelt die Website lokal.
            try
            {
                string scn = J.Str(cam.Req("GetSceneList"), "currentProgramSceneName");
                var item = J.Arr(cam.Req("GetSceneItemList", new { sceneName = scn }), "sceneItems").FirstOrDefault(x => J.Str(x, "sourceName") == "Kamera");
                if (item != null)
                {
                    int id = J.Int(item, "sceneItemId");
                    var tr = J.Get(cam.Req("GetSceneItemTransform", new { sceneName = scn, sceneItemId = id }), "sceneItemTransform");
                    if (J.Num(tr, "scaleX") < 0)
                    {
                        cam.Req("SetSceneItemTransform", new { sceneName = scn, sceneItemId = id, sceneItemTransform = new { scaleX = Math.Abs(J.Num(tr, "scaleX")), scaleY = J.Num(tr, "scaleY") } });
                        Log.Write("Kamera-Spiegelung entfernt");
                    }
                }
            }
            catch (Exception ex) { Log.Write("Spiegelungs-Check übersprungen: " + ex.Message); }
            CamStreaming = true;
            cfg.Set("lastCamera", camera.Value); cfg.Set("lastCamOn", true); cfg.Save();
            Log.Write("Kamera läuft: " + camera.Label);
        }
        public void StopCam()
        {
            try { if (cam != null && cam.Alive && cam.StreamActive) { cam.Req("StopStream"); Log.Write("Kamera gestoppt"); } } catch { }
            CamStreaming = false;
            cfg.Set("lastCamOn", false); cfg.Save();
        }

        public void ApplyChoice(Choice ch, List<Source> windows)
        {
            if (ch.Sel.Kind == "camonly") StopMainStream();
            else
            {
                ApplyMain(ch, windows);
                StartMainStream();
                LiveLabel = ch.Sel.Label;
                cfg.Set("lastValue", ch.Sel.Value); cfg.Set("lastGameHook", ch.GameHook); cfg.Save();
            }
            if (ch.CamOn && ch.Camera != null) StartCam(ch.Camera); else StopCam();
            if (ch.Sel.Kind == "camonly") { cfg.Set("lastValue", "camonly"); cfg.Save(); }
        }

        // "Stream beenden": beide Streams stoppen, OBS schliessen.
        public void StopAll()
        {
            StopInstance(false); StopInstance(true); ClearSentinel();
            Streaming = false; CamStreaming = false; StartedMain = false; LiveLabel = "";
            Log.Write("Stream beendet, OBS geschlossen");
        }

        // Vor Setup/Update: jedes OBS sauber beenden (das Setup schreibt Profile und verweigert bei laufendem OBS).
        public bool StopEverythingForSetup()
        {
            StopAll();
            if (!AnyObs) return true;
            Log.Write("OBS läuft noch, beende es sauber für die Einrichtung");
            TaskKill("/IM obs64.exe");
            var sw = Stopwatch.StartNew();
            while (AnyObs && sw.Elapsed.TotalSeconds < 30) Thread.Sleep(500);
            if (AnyObs) return false;
            Thread.Sleep(2000);
            return true;
        }

        // Alle 5 s vom Hauptfenster: laufen die Streams noch?
        public ObsHealth Check()
        {
            if (!Streaming && !CamStreaming) return ObsHealth.Idle;
            try
            {
                bool okMain = !Streaming || (Connected && main.StreamActive);
                bool okCam = !CamStreaming || (cam != null && cam.Alive && cam.StreamActive);
                return okMain && okCam ? ObsHealth.Ok : ObsHealth.Interrupted;
            }
            catch
            {
                if (!AnyObs)
                {
                    main?.Close(); cam?.Close(); main = null; cam = null;
                    Streaming = false; CamStreaming = false; StartedMain = false; LiveLabel = "";
                    Log.Write("OBS wurde beendet");
                    return ObsHealth.Gone;
                }
                return ObsHealth.ConnectionLost;
            }
        }
        public void Disconnect() { main?.Close(); cam?.Close(); main = null; cam = null; }
    }
}
