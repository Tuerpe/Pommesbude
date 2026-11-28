// Gemeinsame Helfer: JSON, Log, Konfiguration (launcher.json der bestehenden Installation + app.json der App).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Pommesbude
{
    static class J
    {
        static readonly JavaScriptSerializer Ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 64 };
        public static string To(object o) => Ser.Serialize(o);
        public static object Parse(string s) => Ser.DeserializeObject(s);
        public static Dictionary<string, object> Obj(string s) => Parse(s) as Dictionary<string, object> ?? new Dictionary<string, object>();

        public static object Get(object o, params string[] path)
        {
            foreach (var k in path)
            {
                if (!(o is Dictionary<string, object> d) || !d.TryGetValue(k, out o)) return null;
            }
            return o;
        }
        public static string Str(object o, params string[] path)
        {
            var v = Get(o, path);
            return v == null ? "" : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
        }
        public static bool Bool(object o, params string[] path) => Get(o, path) is bool b && b;
        public static int Int(object o, params string[] path)
        {
            try { return Convert.ToInt32(Get(o, path), System.Globalization.CultureInfo.InvariantCulture); } catch { return 0; }
        }
        public static double Num(object o, params string[] path)
        {
            try { return Convert.ToDouble(Get(o, path), System.Globalization.CultureInfo.InvariantCulture); } catch { return 0; }
        }
        public static IEnumerable<object> Arr(object o, params string[] path)
        {
            var v = Get(o, path);
            if (v is object[] a) return a;
            if (v is System.Collections.IEnumerable e && !(v is string) && !(v is Dictionary<string, object>)) return e.Cast<object>();
            return Enumerable.Empty<object>();
        }
    }

    static class Log
    {
        static readonly object Gate = new object();
        public static string FilePath => Path.Combine(Paths.Dir, "app.log");
        public static void Write(string m)
        {
            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(Paths.Dir);
                    var f = new FileInfo(FilePath);
                    if (f.Exists && f.Length > 512 * 1024) f.Delete();
                    File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + m + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch { }
        }
    }

    static class Paths
    {
        // Gleicher Ordner wie der bisherige Launcher, damit bestehende Installationen sofort funktionieren.
        public static string Dir
        {
            get
            {
                // POMMESBUDE_DATA: anderer Datenordner fuer Tests, ohne die echte Installation anzufassen.
                var o = Environment.GetEnvironmentVariable("POMMESBUDE_DATA");
                return !string.IsNullOrEmpty(o) ? o : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "stream-relay");
            }
        }
        public static string InstalledAppDir => Path.Combine(Dir, "app");
        public static string ExeDir => Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
        public static string ObsConfigDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obs-studio");

        // Laeuft die App aus einem entpackten Client-Paket (app\ neben client\), liefert das den Paketordner.
        public static string PackageDir
        {
            get
            {
                try
                {
                    var parent = Path.GetDirectoryName(ExeDir.TrimEnd('\\'));
                    if (parent != null && File.Exists(Path.Combine(parent, "client", "setup-obs.ps1")) &&
                        !string.Equals(Path.GetFullPath(ExeDir).TrimEnd('\\'), Path.GetFullPath(InstalledAppDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                        return parent;
                }
                catch { }
                return null;
            }
        }
        public static string BaseUrl(string domain) => domain.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? domain.TrimEnd('/') : "https://" + domain;
    }

    // launcher.json: wird vom Setup geschrieben (Zugang, OBS-Pfad, WebSocket) und von App und altem Launcher gepflegt (letzte Auswahl).
    class Config
    {
        Dictionary<string, object> d = new Dictionary<string, object>();
        public bool Exists { get; private set; }
        public static string FilePath => Path.Combine(Paths.Dir, "launcher.json");

        public static Config Load()
        {
            var c = new Config();
            try
            {
                if (File.Exists(FilePath)) { c.d = J.Obj(File.ReadAllText(FilePath)); c.Exists = c.d.Count > 0; }
            }
            catch (Exception ex) { Log.Write("launcher.json nicht lesbar: " + ex.Message); }
            return c;
        }
        public void Save()
        {
            if (!Exists) return;
            try { File.WriteAllText(FilePath, J.To(d), new UTF8Encoding(true)); }   // mit BOM, damit PowerShell 5.1 (Setup, alter Launcher) Umlaute richtig liest
            catch (Exception ex) { Log.Write("launcher.json nicht schreibbar: " + ex.Message); }
        }
        public string S(string k) => J.Str(d, k);
        public bool B(string k, bool def = false) => d.ContainsKey(k) ? J.Bool(d, k) : def;
        public void Set(string k, object v) { d[k] = v; }

        public string Domain => S("domain");
        public string Name => S("name");
        public string ObsExe => S("obsExe");
        public string WsPassword => S("wsPassword");
        public string Version => S("version");
        public int WsPort => J.Int(d, "wsPort") > 0 ? J.Int(d, "wsPort") : 4455;
        public int WsPortCam => J.Int(d, "wsPortCam") > 0 ? J.Int(d, "wsPortCam") : WsPort + 1;
        public string StreamKey
        {
            get
            {
                var k = S("streamKey");
                if (k != "") return k;
                // aeltere Installationen: Key nur im OBS-Profil (bearer_token = name:key)
                try
                {
                    var svc = Path.Combine(Paths.ObsConfigDir, @"basic\profiles\StreamRelay\service.json");
                    var m = Regex.Match(J.Str(J.Obj(File.ReadAllText(svc)), "settings", "bearer_token"), ":([0-9a-f]{48})$");
                    if (m.Success) return m.Groups[1].Value;
                }
                catch { }
                return "";
            }
        }
    }

    // app.json: nur Einstellungen der App (Adresse vor dem ersten Setup, Fensterposition, Update-Erinnerung).
    class AppSettings
    {
        Dictionary<string, object> d = new Dictionary<string, object>();
        static string FilePath => Path.Combine(Paths.Dir, "app.json");
        public static AppSettings Load()
        {
            var s = new AppSettings();
            try { if (File.Exists(FilePath)) s.d = J.Obj(File.ReadAllText(FilePath)); } catch { }
            return s;
        }
        public void Save()
        {
            try { Directory.CreateDirectory(Paths.Dir); File.WriteAllText(FilePath, J.To(d), new UTF8Encoding(false)); } catch { }
        }
        public string Domain { get => J.Str(d, "domain"); set => d["domain"] = value; }
        public long SnoozeUntil { get { try { return Convert.ToInt64(J.Get(d, "snoozeUntil") ?? 0L); } catch { return 0; } } set => d["snoozeUntil"] = value; }
        public bool TrayHintShown { get => J.Bool(d, "trayHintShown"); set => d["trayHintShown"] = value; }
        public Rectangle Bounds
        {
            get => new Rectangle(J.Int(d, "x"), J.Int(d, "y"), J.Int(d, "w"), J.Int(d, "h"));
            set { d["x"] = value.X; d["y"] = value.Y; d["w"] = value.Width; d["h"] = value.Height; }
        }
        public bool Maximized { get => J.Bool(d, "maximized"); set => d["maximized"] = value; }
    }

    static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(30, 31, 34);
        public static readonly Color Bg2 = Color.FromArgb(43, 45, 49);
        public static readonly Color Bg3 = Color.FromArgb(49, 51, 56);
        public static readonly Color Border = Color.FromArgb(63, 65, 71);
        public static readonly Color Fg = Color.FromArgb(219, 222, 225);
        public static readonly Color Fg2 = Color.FromArgb(148, 155, 164);
        public static readonly Color Accent = Color.FromArgb(88, 101, 242);
        public static readonly Color Live = Color.FromArgb(35, 165, 89);
        public static readonly Color Danger = Color.FromArgb(218, 55, 60);
        public static readonly Color Warn = Color.FromArgb(240, 178, 50);

        // Skalierung des Hauptbildschirms (100 % = 1.0). Control.DeviceDpi liefert vor dem Erzeugen des Fensters noch 96.
        public static readonly float Scale = GetScale();
        static float GetScale()
        {
            try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return Math.Max(1f, g.DpiX / 96f); } catch { return 1f; }
        }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);
        // Dunkle Bildlaufleisten und Auswahlfarben fuer Listen (Windows 10 1809+).
        public static void DarkControl(IntPtr hwnd)
        {
            try { SetWindowTheme(hwnd, "DarkMode_Explorer", null); } catch { }
        }
        // Dunkle Titelleiste (Windows 10 2004+ / 11); auf aelteren Systemen ohne Wirkung.
        public static void DarkTitleBar(IntPtr hwnd)
        {
            try { int on = 1; DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int)); } catch { }
        }
    }
}
