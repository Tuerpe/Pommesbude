using System;
using System.Threading;
using System.Windows.Forms;

namespace Pommesbude
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // Nur eine Instanz: ein zweiter Start holt das laufende Fenster nach vorn.
            bool first;
            using (var mutex = new Mutex(true, @"Local\Pommesbude.App", out first))
            {
                if (!first)
                {
                    if (Paths.PackageDir != null)
                        MessageBox.Show("Pommesbude läuft bereits. Bitte erst beenden (Symbol unten rechts > Beenden) und dann erneut starten.", "Pommesbude", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    else
                        try { EventWaitHandle.OpenExisting(@"Local\Pommesbude.App.Show").Set(); } catch { }
                    return;
                }
                using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Pommesbude.App.Show"))
                {
                    Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                    Application.ThreadException += (s, e) =>
                    {
                        Log.Write("Unerwarteter Fehler: " + e.Exception);
                        MessageBox.Show("Unerwarteter Fehler: " + e.Exception.Message + "\n\nDetails: " + Log.FilePath, "Pommesbude", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    };
                    AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write("Unerwarteter Fehler (fatal): " + e.ExceptionObject);

                    var form = new MainForm();
                    ThreadPool.RegisterWaitForSingleObject(show, (state, timedOut) =>
                    {
                        try { form.BeginInvoke((Action)form.ShowFromTray); } catch { }
                    }, null, Timeout.Infinite, false);
                    Application.Run(form);
                }
            }
        }
    }
}
