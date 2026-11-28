// Voice (Mumble starten), Server-Abfragen (Konfiguration, Versionen) und Setup/Update ueber setup-obs.ps1.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Pommesbude
{
    static class Net
    {
        public static readonly HttpClient Http = Create();
        static HttpClient Create()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            // Cookies setzen wir selbst (Sitzung der eingebetteten Website), deshalb kein eigener Cookie-Speicher.
            var c = new HttpClient(new HttpClientHandler { UseCookies = false }) { Timeout = TimeSpan.FromSeconds(15) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Pommesbude-App");
            return c;
        }
        public static async Task<Dictionary<string, object>> GetJson(string url, string sid = null)
        {
            using (var req = new HttpRequestMessage(HttpMethod.Get, url))
            {
                if (sid != null) req.Headers.TryAddWithoutValidation("Cookie", "sid=" + sid);
                using (var res = await Http.SendAsync(req).ConfigureAwait(false))
                {
                    if (!res.IsSuccessStatusCode) return null;
                    return J.Obj(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
                }
            }
        }
        public static async Task<Dictionary<string, object>> PostJson(string url, object body)
        {
            using (var content = new StringContent(J.To(body), Encoding.UTF8, "application/json"))
            using (var res = await Http.PostAsync(url, content).ConfigureAwait(false))
            {
                if (!res.IsSuccessStatusCode) return null;
                return J.Obj(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
            }
        }
    }

    static class Voice
    {
        public static string MumbleExe()
        {
            try
            {
                using (var k = Registry.ClassesRoot.OpenSubKey(@"mumble\shell\open\command"))
                {
                    var m = Regex.Match(Convert.ToString(k?.GetValue(null)) ?? "", "^\"([^\"]+)\"");
                    if (m.Success && File.Exists(m.Groups[1].Value)) return m.Groups[1].Value;
                }
            }
            catch { }
            foreach (var root in new[] { Environment.GetEnvironmentVariable("ProgramW6432"), Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramFiles(x86)") })
            {
                if (string.IsNullOrEmpty(root)) continue;
                var p = Path.Combine(root, @"Mumble\client\mumble.exe");
                if (File.Exists(p)) return p;
            }
            return null;
        }
        public static bool Running => Process.GetProcessesByName("mumble").Length > 0;

        // Die mumble://-Adresse (mit Server-Passwort) kommt frisch vom Server; Nachweis ist der eigene Stream-Key.
        public static async Task<string> GetUrl(Config cfg)
        {
            try
            {
                var r = await Net.PostJson(Paths.BaseUrl(cfg.Domain) + "/api/client/voice", new { name = cfg.Name, streamKey = cfg.StreamKey });
                var url = J.Str(r, "voiceUrl");
                if (url != "") { cfg.Set("voiceUrl", url); cfg.Save(); return url; }
            }
            catch (Exception ex) { Log.Write("Voice-Adresse nicht vom Server bekommen: " + ex.Message); }
            return cfg.S("voiceUrl");   // zuletzt bekannte Adresse
        }
        // Laeuft Mumble schon, uebergibt der Aufruf die Adresse an die laufende Instanz (kein zweites Fenster).
        public static void Open(string exe, string url)
        {
            Log.Write("Voice: starte Mumble (" + exe + ")");
            Process.Start(new ProcessStartInfo(exe, "\"" + url + "\"") { UseShellExecute = false });
        }
    }

    static class Setup
    {
        // Liefert den Pfad zu setup-obs.ps1: aus dem Paket, aus dem die App laeuft, sonst frisch vom Server geladen.
        public static async Task<string> FindOrDownload(string domain)
        {
            var pkg = Paths.PackageDir;
            if (pkg != null) return Path.Combine(pkg, "client", "setup-obs.ps1");
            var cfg = await Net.GetJson(Paths.BaseUrl(domain) + "/api/config");
            var zipUrl = J.Str(cfg, "clientUrl");
            if (zipUrl == "") throw new Exception("Der Server bietet kein Client-Paket an.");
            if (!zipUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)) zipUrl = Paths.BaseUrl(domain) + zipUrl;
            var tmp = Path.Combine(Path.GetTempPath(), "pommesbude-update");
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            Directory.CreateDirectory(tmp);
            var zip = Path.Combine(tmp, "client.zip");
            Log.Write("Lade Client-Paket: " + zipUrl);
            using (var res = await Net.Http.GetAsync(zipUrl).ConfigureAwait(false))
            {
                res.EnsureSuccessStatusCode();
                using (var fs = File.Create(zip)) await res.Content.CopyToAsync(fs).ConfigureAwait(false);
            }
            var dir = Path.Combine(tmp, "pkg");
            ZipFile.ExtractToDirectory(zip, dir);
            var setup = Directory.GetFiles(dir, "setup-obs.ps1", SearchOption.AllDirectories).FirstOrDefault();
            if (setup == null) throw new Exception("Im Client-Paket fehlt setup-obs.ps1.");
            return setup;
        }

        // Startet das Setup und gibt zurueck; die App muss sich danach sofort beenden (das Setup wartet auf -AppPid,
        // ersetzt die App-Dateien und startet die installierte App neu).
        public static void Launch(string setupPath, string domain, string name, string streamKey, bool update)
        {
            var ps = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            var args = "-NoProfile -ExecutionPolicy Bypass -File \"" + setupPath + "\" -Domain " + domain + " -Name " + name + " -StreamKey " + streamKey +
                       " -AppPid " + Process.GetCurrentProcess().Id + (update ? " -Update" : "");
            Log.Write("Starte Setup (" + (update ? "Update" : "Ersteinrichtung") + "): " + setupPath);
            // Ersteinrichtung sichtbar (fragt ggf. nach OBS/Mumble-Installation), Update unsichtbar.
            Process.Start(new ProcessStartInfo(ps, args) { UseShellExecute = true, WindowStyle = update ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal, WorkingDirectory = Path.GetDirectoryName(setupPath) });
        }

        public static Version ParseVersion(string s) { try { return Version.Parse(s.Trim()); } catch { return new Version(0, 0, 0); } }

        // Das Setup legt bei einem fehlgeschlagenen Update eine Notiz ab, die die App beim naechsten Start zeigt.
        public static string TakeUpdateError()
        {
            var f = Path.Combine(Paths.Dir, "update-error.txt");
            try { if (File.Exists(f)) { var t = File.ReadAllText(f).Trim(); File.Delete(f); return t; } } catch { }
            return null;
        }
    }
}
