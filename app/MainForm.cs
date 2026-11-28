// Hauptfenster: eingebettete Website (WebView2) + Steuerleiste (Stream, Kamera, Voice) + Tray-Symbol.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Pommesbude
{
    class MainForm : Form
    {
        readonly Config cfg = Config.Load();
        readonly AppSettings app = AppSettings.Load();
        readonly Obs obs;
        readonly SemaphoreSlim obsGate = new SemaphoreSlim(1, 1);
        string domain = "";

        readonly WebView2 web = new WebView2();
        CoreWebView2 core;
        readonly Panel bar = new Panel();
        readonly Label status = new Label();
        readonly FlowLayoutPanel buttons = new FlowLayoutPanel();
        readonly Button bStart, bCam, bVoice, bStop;
        readonly NotifyIcon tray = new NotifyIcon();
        readonly ToolStripMenuItem trayStop = new ToolStripMenuItem("Stream beenden");
        readonly System.Windows.Forms.Timer healthTimer = new System.Windows.Forms.Timer { Interval = 5000 };
        readonly System.Windows.Forms.Timer meTimer = new System.Windows.Forms.Timer { Interval = 4000 };

        Dictionary<string, object> me;
        bool busy, reallyExit, setupOffered, askingSetup, pollingMe, checkingHealth, updateRequired;
        string busyText = "", warnText = "";
        // Vollbild (Kachel im Vollbild): gemerkter Fensterzustand
        bool fullscreen; FormBorderStyle fsBorder; FormWindowState fsState; Rectangle fsBounds;

        float Scale96 => Theme.Scale;
        int P(int v) => (int)Math.Round(v * Scale96);
        bool Live => obs.Streaming || obs.CamStreaming;
        bool Configured => cfg.Exists && cfg.Name != "" && cfg.ObsExe != "";
        string BaseUrl => Paths.BaseUrl(domain);

        public MainForm()
        {
            obs = new Obs(cfg);
            Text = "Pommesbude";
            BackColor = Theme.Bg; ForeColor = Theme.Fg; Font = new Font("Segoe UI", 9.75f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            MinimumSize = new Size(P(720), P(480));
            LoadBounds();

            bar.Dock = DockStyle.Bottom; bar.Height = P(48); bar.BackColor = Theme.Bg2;
            bar.Paint += (s, e) => { using (var pen = new Pen(Theme.Border)) e.Graphics.DrawLine(pen, 0, 0, bar.Width, 0); };
            buttons.Dock = DockStyle.Right; buttons.AutoSize = true; buttons.WrapContents = false; buttons.FlowDirection = FlowDirection.LeftToRight;
            buttons.Padding = new Padding(0, P(8), P(8), 0); buttons.BackColor = Theme.Bg2;
            bStart = MakeButton("Stream starten", Theme.Accent, Color.White);
            bCam = MakeButton("Kamera an", Theme.Bg3, Theme.Fg);
            bVoice = MakeButton("Voice", Theme.Live, Color.White);
            bStop = MakeButton("Stream beenden", Theme.Danger, Color.White);
            buttons.Controls.AddRange(new Control[] { bStart, bCam, bVoice, bStop });
            status.Dock = DockStyle.Fill; status.TextAlign = ContentAlignment.MiddleLeft; status.AutoEllipsis = true;
            status.Padding = new Padding(P(14), 0, 0, 0); status.Font = new Font("Segoe UI Semibold", 10f);
            bar.Controls.Add(status); bar.Controls.Add(buttons);

            web.Dock = DockStyle.Fill; web.DefaultBackgroundColor = Theme.Bg;
            Controls.Add(web); Controls.Add(bar);

            bStart.Click += async (s, e) => await OnStart();
            bCam.Click += async (s, e) => await OnCam();
            bVoice.Click += async (s, e) => await StartVoice(null);
            bStop.Click += async (s, e) => await RunObs("Stream wird beendet ...", obs.StopAll);

            var menu = new ContextMenuStrip();
            menu.Items.Add("Öffnen", null, (s, e) => ShowFromTray());
            trayStop.Click += async (s, e) => await RunObs("Stream wird beendet ...", obs.StopAll);
            menu.Items.Add(trayStop);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Beenden", null, async (s, e) => await ExitFromTray());
            tray.Icon = Icon; tray.Text = "Pommesbude"; tray.ContextMenuStrip = menu; tray.Visible = true;
            tray.DoubleClick += (s, e) => ShowFromTray();

            healthTimer.Tick += async (s, e) => await CheckHealth();
            meTimer.Tick += async (s, e) => await PollMe();
            Load += async (s, e) => await Init();
            FormClosing += OnFormClosing;
            Resize += (s, e) => { if (WindowState != FormWindowState.Minimized && !fullscreen) SaveBounds(); };
            UpdateUi();
        }

        Button MakeButton(string text, Color bg, Color fg)
        {
            var b = new Button { Text = text, BackColor = bg, ForeColor = fg, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            b.FlatAppearance.BorderSize = 0;
            b.Padding = new Padding(P(10), P(3), P(10), P(3)); b.Margin = new Padding(P(4), 0, P(4), 0);
            b.MinimumSize = new Size(0, P(32));
            return b;
        }
        static string Msg(Exception ex)
        {
            while (ex is AggregateException && ex.InnerException != null) ex = ex.InnerException;
            return ex.Message;
        }
        DialogResult Box(string text, MessageBoxButtons buttons = MessageBoxButtons.OK, MessageBoxIcon icon = MessageBoxIcon.Information)
        {
            if (!Visible) ShowFromTray();
            return MessageBox.Show(this, text, "Pommesbude", buttons, icon);
        }

        // ---------------------------------------------------------------- Start
        async Task Init()
        {
            Theme.DarkTitleBar(Handle);
            Log.Write("=== Start " + Application.ProductVersion + " (" + Paths.ExeDir + ")");
            var err = Setup.TakeUpdateError();
            if (err != null) Box("Die letzte Aktualisierung ist fehlgeschlagen, es geht mit der bisherigen Version weiter:\n\n" + err, MessageBoxButtons.OK, MessageBoxIcon.Warning);

            if (!FindDomain()) { reallyExit = true; Close(); return; }

            // Aus einem neuen Paket gestartet und es gibt schon eine Installation: Paket installieren (Zugang bleibt).
            var pkg = Paths.PackageDir;
            if (pkg != null && cfg.Exists && Regex.IsMatch(cfg.StreamKey, "^[0-9a-f]{48}$"))
            {
                string ver = ""; try { ver = File.ReadAllText(Path.Combine(pkg, "VERSION")).Trim(); } catch { }
                if (Box("Pommesbude " + ver + " jetzt installieren?\n\nName, Zugang und Einstellungen der bisherigen Installation bleiben erhalten. Ein laufender Stream wird dafür beendet.", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK)
                {
                    await RunSetup(cfg.Name, cfg.StreamKey, true);
                    if (reallyExit) return;
                }
            }

            await InitWeb();
            if (Configured) await RunObsQuiet(() => obs.AttachIfRunning());
            UpdateUi();
            healthTimer.Start(); meTimer.Start();
            await CheckUpdate();
        }

        // Adresse der Website: bestehende Installation, sonst app.json, sonst relay.json aus dem Paket, sonst nachfragen.
        bool FindDomain()
        {
            domain = cfg.Domain != "" ? cfg.Domain : app.Domain;
            if (domain == "")
            {
                var dirs = new[] { Paths.PackageDir, Paths.ExeDir }.Where(d => d != null);
                foreach (var d in dirs)
                {
                    try { var f = Path.Combine(d, "relay.json"); if (File.Exists(f)) { domain = J.Str(J.Obj(File.ReadAllText(f)), "domain"); if (domain != "") break; } } catch { }
                }
            }
            while (domain == "" || !ValidDomain(domain))
            {
                using (var dlg = new InputForm("Pommesbude", "Adresse der Website (bekommst du vom Betreiber, z. B. stream.example.org):", domain))
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return false;
                    domain = Regex.Replace(Regex.Replace(dlg.Value.ToLowerInvariant(), "^https?://", ""), "/.*$", "");
                }
            }
            if (app.Domain != domain) { app.Domain = domain; app.Save(); }
            return true;
        }
        static bool ValidDomain(string d) => Regex.IsMatch(d, @"^[a-z0-9.-]+(:\d+)?$") || Regex.IsMatch(d, @"^http://(localhost|127\.0\.0\.1)(:\d+)?$");

        async Task InitWeb()
        {
            try
            {
                var opts = new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required");
                var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Paths.Dir, "webview"), opts);
                await web.EnsureCoreWebView2Async(env);
            }
            catch (Exception ex)
            {
                Log.Write("WebView2 nicht verfügbar: " + ex);
                if (Box("Die Website kann nicht angezeigt werden, weil die Microsoft-Edge-WebView2-Laufzeit fehlt oder defekt ist.\n\n" + Msg(ex) + "\n\nDownload-Seite von Microsoft öffnen?", MessageBoxButtons.YesNo, MessageBoxIcon.Error) == DialogResult.Yes)
                    OpenExternal("https://developer.microsoft.com/microsoft-edge/webview2/");
                return;
            }
            core = web.CoreWebView2;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.DocumentTitleChanged += (s, e) => { if (!string.IsNullOrEmpty(core.DocumentTitle) && !core.DocumentTitle.StartsWith("about:")) Text = core.DocumentTitle; };
            // Links aus dem Chat usw. im normalen Browser oeffnen statt in einem zweiten App-Fenster.
            core.NewWindowRequested += (s, e) => { e.Handled = true; OpenExternal(e.Uri); };
            // "Voice beitreten" auf der Website (mumble://...) ohne Rueckfrage an Mumble uebergeben.
            // (Aeltere WebView2-Laufzeiten kennen das Ereignis nicht; dann fragt die Laufzeit wie ein Browser nach.)
            try
            {
                core.LaunchingExternalUriScheme += async (s, e) =>
                {
                    if (!e.Uri.StartsWith("mumble:", StringComparison.OrdinalIgnoreCase)) return;
                    e.Cancel = true;
                    await StartVoice(e.Uri);
                };
            }
            catch (Exception ex) { Log.Write("Voice-Links laufen über die Rückfrage der WebView2-Laufzeit: " + ex.Message); }
            core.ContainsFullScreenElementChanged += (s, e) => SetFullscreen(core.ContainsFullScreenElement);
            core.NavigationCompleted += async (s, e) => await PollMe();
            core.Navigate(BaseUrl + "/");
        }
        static void OpenExternal(string uri)
        {
            if (!Regex.IsMatch(uri ?? "", "^https?://", RegexOptions.IgnoreCase)) return;
            try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch (Exception ex) { Log.Write("Link nicht geöffnet: " + ex.Message); }
        }
        void SetFullscreen(bool on)
        {
            if (on == fullscreen) return;
            fullscreen = on;
            if (on)
            {
                fsBorder = FormBorderStyle; fsState = WindowState; fsBounds = fsState == FormWindowState.Normal ? Bounds : RestoreBounds;
                bar.Visible = false;
                WindowState = FormWindowState.Normal; FormBorderStyle = FormBorderStyle.None;
                Bounds = Screen.FromControl(this).Bounds;
            }
            else
            {
                FormBorderStyle = fsBorder; Bounds = fsBounds; WindowState = fsState;
                bar.Visible = true;
                Theme.DarkTitleBar(Handle);
            }
        }

        // ---------------------------------------------------------------- Anmeldung (Sitzung der Website)
        // Die App liest die Sitzung der eingebetteten Website (Cookie) und fragt damit /api/me ab: Name, Freigabe, Stream-Key.
        async Task PollMe()
        {
            if (core == null || pollingMe) return;
            pollingMe = true;
            try
            {
                var cookies = await core.CookieManager.GetCookiesAsync(BaseUrl + "/");
                var sid = cookies.FirstOrDefault(c => c.Name == "sid")?.Value;
                me = string.IsNullOrEmpty(sid) ? null : await Net.GetJson(BaseUrl + "/api/me", sid);
            }
            catch (Exception ex) { Log.Write("Anmeldestatus nicht lesbar: " + Msg(ex)); }
            finally { pollingMe = false; }
            meTimer.Interval = me == null ? 4000 : 30000;
            UpdateUi();
            if (!setupOffered && !Live && NeedsSetup()) { setupOffered = true; await OfferSetup(false); }
        }
        bool Approved => me != null && J.Str(me, "status") == "approved" && J.Str(me, "streamKey") != "";
        bool NeedsSetup() => Approved && (!Configured || cfg.Name != J.Str(me, "name") || cfg.StreamKey != J.Str(me, "streamKey"));

        async Task OfferSetup(bool clicked)
        {
            if (askingSetup || busy) return;
            if (!Approved)
            {
                if (clicked) Box(me == null
                    ? "Bitte zuerst oben auf der Website anmelden (oder registrieren). Danach richtet die App diesen PC zum Streamen ein."
                    : "Dein Konto ist noch nicht freigegeben. Bitte jemanden aus der Gruppe bitten, dich auf der Website unter \"Nutzer\" freizuschalten.");
                return;
            }
            string n = J.Str(me, "name"), k = J.Str(me, "streamKey"), q;
            if (!Configured) q = "Du bist als \"" + n + "\" angemeldet.\n\nSoll dieser PC jetzt zum Streamen eingerichtet werden (OBS-Profile, Voice)? Das dauert etwa eine Minute, die App startet danach neu.";
            else if (cfg.Name != n) q = "Dieser PC ist zum Streamen als \"" + cfg.Name + "\" eingerichtet, angemeldet bist du als \"" + n + "\".\n\nAuf \"" + n + "\" umstellen? Die App startet danach neu.";
            else if (cfg.StreamKey != k) q = "Dein Stream-Key auf der Website hat sich geändert.\n\nJetzt auf diesem PC übernehmen? Die App startet danach neu.";
            else return;
            askingSetup = true;
            try { if (Box(q, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) await RunSetup(n, k, Configured); }
            finally { askingSetup = false; }
        }

        async Task RunSetup(string name, string key, bool update)
        {
            if (!Regex.IsMatch(domain, "^[a-z0-9.-]+$") || !Regex.IsMatch(name, "^[a-z0-9_-]{2,20}$") || !Regex.IsMatch(key, "^[0-9a-f]{48}$"))
            {
                Box("Einrichtung nicht möglich: Adresse, Name oder Stream-Key haben ein unerwartetes Format.", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            busy = true; busyText = update ? "Aktualisierung wird vorbereitet ..." : "Einrichtung wird vorbereitet ..."; UpdateUi();
            try
            {
                var setup = await Setup.FindOrDownload(domain);
                bool stopped = await Task.Run(() => { obsGate.Wait(); try { return obs.StopEverythingForSetup(); } finally { obsGate.Release(); } });
                if (!stopped) throw new Exception("OBS ließ sich nicht sauber beenden. Bitte OBS über das Tray-Symbol schließen und es erneut versuchen.");
                Setup.Launch(setup, domain, name, key, update);
                reallyExit = true; tray.Visible = false; Close();
            }
            catch (Exception ex)
            {
                Log.Write("Setup fehlgeschlagen: " + ex);
                busy = false; UpdateUi();
                Box((update ? "Aktualisierung" : "Einrichtung") + " fehlgeschlagen:\n\n" + Msg(ex), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // GET /api/config -> clientVersion (neueste), minClientVersion (Pflicht). Zu alt fuer den Server: Update ist Pflicht.
        async Task CheckUpdate()
        {
            if (!Configured || Paths.PackageDir != null) return;
            try
            {
                var c = await Net.GetJson(BaseUrl + "/api/config");
                if (c == null) return;
                Version inst = Setup.ParseVersion(cfg.Version), latest = Setup.ParseVersion(J.Str(c, "clientVersion")), min = Setup.ParseVersion(J.Str(c, "minClientVersion"));
                bool hasZip = J.Str(c, "clientUrl") != "";
                Log.Write("Version installiert " + inst + ", Server " + latest + " (mindestens " + min + ")");
                if (inst < min)
                {
                    updateRequired = true;
                    if (!hasZip) { Box("Diese Version (" + inst + ") ist zu alt für den Server (mindestens " + min + "), aber der Server bietet kein Update-Paket an. Bitte ein neues Paket vom Betreiber holen.", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                    if (Box("Update erforderlich: Version " + inst + " ist zu alt für den Server (mindestens " + min + ").\n\nJetzt auf " + latest + " aktualisieren? Ohne Update kann nicht gestreamt werden.", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) == DialogResult.OK)
                        await RunSetup(cfg.Name, cfg.StreamKey, true);
                }
                else if (inst < latest && hasZip && DateTimeOffset.UtcNow.ToUnixTimeSeconds() >= app.SnoozeUntil)
                {
                    if (Box("Update verfügbar: " + inst + " -> " + latest + ".\n\nJetzt installieren? Dauert ein paar Sekunden, die App startet danach neu. Ein laufender Stream wird dafür beendet.", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                        await RunSetup(cfg.Name, cfg.StreamKey, true);
                    else { app.SnoozeUntil = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 86400; app.Save(); Log.Write("Update auf später verschoben (24 h)"); }
                }
            }
            catch (Exception ex) { Log.Write("Update-Prüfung übersprungen: " + Msg(ex)); }
        }

        // ---------------------------------------------------------------- OBS-Aktionen
        async Task<bool> RunObs(string text, Action work)
        {
            if (busy) return false;
            busy = true; busyText = text; warnText = ""; UpdateUi();
            try
            {
                await Task.Run(() => { obsGate.Wait(); try { work(); } finally { obsGate.Release(); } });
                return true;
            }
            catch (Exception ex)
            {
                Log.Write("FEHLER: " + ex);
                busy = false; UpdateUi();
                Box(Msg(ex) + "\n\nDetails: " + Log.FilePath, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            finally { busy = false; UpdateUi(); }
        }
        async Task RunObsQuiet(Action work)
        {
            try { await Task.Run(() => { obsGate.Wait(); try { work(); } finally { obsGate.Release(); } }); }
            catch (Exception ex) { Log.Write("FEHLER: " + ex); }
        }

        async Task OnStart()
        {
            if (busy) return;
            if (!Configured) { await OfferSetup(true); return; }
            if (updateRequired) { await CheckUpdate(); return; }
            List<Source> mons = null, wins = null, cams = null;
            bool ok = await RunObs(Live ? "Quellen werden gelesen ..." : "OBS wird gestartet ...", () =>
            {
                obs.EnsureMain(); mons = obs.Monitors(); wins = obs.Windows(); cams = obs.Cameras();
            });
            if (!ok) return;
            Choice ch;
            bool mumble = Voice.MumbleExe() != null;
            using (var dlg = new PickerForm(mons, wins, cams, cfg, Live, mumble))
            {
                ch = dlg.ShowDialog(this) == DialogResult.OK ? dlg.Result : null;
            }
            if (ch == null)
            {
                Log.Write("Auswahl abgebrochen");
                if (!Live && obs.StartedMain) await RunObs("OBS wird geschlossen ...", obs.StopAll);
                return;
            }
            // Voice zuerst, damit Mumble schon verbindet, waehrend OBS den Stream aufbaut. Laeuft Mumble bereits, nichts anfassen
            // (die Adresse erneut zu uebergeben wuerde die Verbindung kurz trennen).
            if (mumble) { cfg.Set("lastVoiceOn", ch.VoiceOn); cfg.Save(); }
            if (ch.VoiceOn && !Voice.Running) { var _ = StartVoice(null); }
            await RunObs(Live ? "Stream wird gewechselt ..." : "Stream wird gestartet ...", () => obs.ApplyChoice(ch, wins));
        }

        async Task OnCam()
        {
            if (busy) return;
            if (obs.CamStreaming) { await RunObs("Kamera wird gestoppt ...", obs.StopCam); return; }
            List<Source> cams = null;
            if (!await RunObs("Kameras werden gesucht ...", () => { obs.EnsureMain(); cams = obs.Cameras(); })) return;
            if (cams.Count == 0) { Box("Es wurde keine Kamera gefunden.", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            var cam = cams.FirstOrDefault(c => c.Value == cfg.S("lastCamera"));
            if (cam == null)
            {
                using (var dlg = new CameraForm(cams)) { if (dlg.ShowDialog(this) != DialogResult.OK) return; cam = dlg.Result; }
                if (cam == null) return;
            }
            await RunObs("Kamera wird gestartet ...", () => obs.StartCam(cam));
        }

        async Task StartVoice(string urlFromSite)
        {
            try
            {
                var exe = Voice.MumbleExe();
                if (exe == null)
                {
                    // Mumble fehlt: das Setup installiert es (winget) und stellt es passend ein. Dafuer muss OBS aus sein.
                    if (!Configured || Live || !Regex.IsMatch(cfg.StreamKey, "^[0-9a-f]{48}$"))
                        Box("Mumble (Voice-Chat) ist nicht installiert.\n\n" + (Live ? "Nach dem Stream noch einmal auf \"Voice\" klicken, dann installiert die App es." : "Installieren: in einer Eingabeaufforderung\nwinget install Mumble.Mumble.Client"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    else if (Box("Mumble (Voice-Chat) ist nicht installiert.\n\nJetzt installieren und einrichten? Windows fragt dabei einmal nach Admin-Rechten, die App startet danach neu.", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                        await RunSetup(cfg.Name, cfg.StreamKey, true);
                    return;
                }
                string url = urlFromSite ?? "";
                if (url == "" && Configured) url = await Voice.GetUrl(cfg);
                if (url == "") url = J.Str(me, "voiceUrl");
                if (url == "") { Box("Voice ist auf dem Server nicht eingerichtet oder der Server ist nicht erreichbar.", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                Voice.Open(exe, url);
            }
            catch (Exception ex) { Log.Write("Voice-Start fehlgeschlagen: " + ex); Box("Voice konnte nicht gestartet werden:\n" + Msg(ex), MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        async Task CheckHealth()
        {
            if (busy || checkingHealth || !Live) return;
            checkingHealth = true;
            try
            {
                var h = await Task.Run(() =>
                {
                    if (!obsGate.Wait(0)) return ObsHealth.Ok;
                    try { return obs.Check(); } finally { obsGate.Release(); }
                });
                string w = h == ObsHealth.Interrupted ? "Stream unterbrochen, OBS verbindet neu ..." : h == ObsHealth.ConnectionLost ? "Verbindung zu OBS verloren" : "";
                if (w != warnText || h == ObsHealth.Gone) { warnText = w; UpdateUi(); }
            }
            catch (Exception ex) { Log.Write("Statusprüfung: " + Msg(ex)); }
            finally { checkingHealth = false; }
        }

        // ---------------------------------------------------------------- Oberflaeche
        void UpdateUi()
        {
            if (IsDisposed) return;
            bool live = Live;
            bStart.Text = !Configured ? "Streamen einrichten" : live ? "Wechseln" : "Stream starten";
            bStart.BackColor = live ? Theme.Bg3 : Theme.Accent; bStart.ForeColor = live ? Theme.Fg : Color.White;
            bCam.Visible = live; bCam.Text = obs.CamStreaming ? "Kamera aus" : "Kamera an";
            bStop.Visible = live;
            bVoice.Visible = Configured || J.Str(me, "voiceUrl") != "";
            foreach (Control c in buttons.Controls) c.Enabled = !busy;
            trayStop.Enabled = live && !busy;

            string t; Color col;
            if (busy) { t = busyText; col = Theme.Fg; }
            else if (warnText != "") { t = "⚠  " + warnText; col = Theme.Warn; }
            else if (live)
            {
                t = "●  " + (obs.Streaming ? "LIVE: " + obs.LiveLabel + (obs.CamStreaming ? "   |   Kamera an" : "") : "LIVE: nur Kamera");
                col = Theme.Live;
            }
            else
            {
                col = Theme.Fg2;
                t = Configured ? "Nicht live" : me == null ? "Auf der Website anmelden, dann kann dieser PC zum Streamen eingerichtet werden" : Approved ? "Dieser PC ist noch nicht zum Streamen eingerichtet" : "Dein Konto wartet noch auf Freigabe";
            }
            status.Text = t; status.ForeColor = col;
            var tip = live ? "Pommesbude - " + (obs.Streaming ? "LIVE: " + obs.LiveLabel : "LIVE: nur Kamera") : "Pommesbude";
            tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
        }

        // ---------------------------------------------------------------- Fenster, Tray, Beenden
        void LoadBounds()
        {
            var b = app.Bounds;
            if (b.Width >= 400 && b.Height >= 300 && Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(b)))
            {
                StartPosition = FormStartPosition.Manual; Bounds = b;
            }
            else { StartPosition = FormStartPosition.CenterScreen; Size = new Size(P(1280), P(800)); }
            if (app.Maximized) WindowState = FormWindowState.Maximized;
        }
        void SaveBounds()
        {
            if (WindowState == FormWindowState.Normal) app.Bounds = Bounds;
            app.Maximized = WindowState == FormWindowState.Maximized;
        }

        // Fenster zu, waehrend der Stream laeuft: in den Tray, Stream bleibt an. Die Website wird solange entladen,
        // damit nicht unsichtbar alle Streams weiter empfangen und abgespielt werden.
        void HideToTray()
        {
            Hide();
            try { core?.Navigate("about:blank"); } catch { }
            if (!app.TrayHintShown)
            {
                app.TrayHintShown = true; app.Save();
                tray.ShowBalloonTip(6000, "Pommesbude läuft weiter", "Dein Stream bleibt an. Über das Symbol unten rechts öffnest du das Fenster wieder oder beendest den Stream.", ToolTipIcon.Info);
            }
        }
        public void ShowFromTray()
        {
            if (IsDisposed) return;
            if (!Visible)
            {
                Show();
                try { if (core != null && core.Source.StartsWith("about:")) core.Navigate(BaseUrl + "/"); } catch { }
            }
            if (WindowState == FormWindowState.Minimized) WindowState = app.Maximized ? FormWindowState.Maximized : FormWindowState.Normal;
            Activate();
        }
        async Task ExitFromTray()
        {
            if (busy) return;
            if (Live && Box("Der Stream läuft noch.\n\nStream beenden und Pommesbude schließen?", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            await ExitApp();
        }
        async Task ExitApp()
        {
            healthTimer.Stop(); meTimer.Stop();
            Hide(); tray.Visible = false;
            // OBS, das noch von dieser Sitzung offen ist, mit schliessen (gestoppter oder nie gestarteter Stream).
            if (obs.Connected || obs.StartedMain || Live) await RunObsQuiet(obs.StopAll);
            reallyExit = true; Close();
        }
        async void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (!fullscreen) SaveBounds();
            app.Save();
            if (reallyExit || e.CloseReason == CloseReason.WindowsShutDown) { tray.Visible = false; return; }
            e.Cancel = true;
            if (busy) return;
            if (Live) { HideToTray(); return; }
            await ExitApp();
        }
    }
}
