// Auswahlfenster "Was soll gestreamt werden?" (Bildschirm, Fenster/Spiel, Kamera, Ton, Voice).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Pommesbude
{
    class PickerForm : Form
    {
        readonly ListView lv = new ListView();
        readonly ComboBox cbAudio = new ComboBox(), cbCam = new ComboBox();
        readonly CheckBox chkCam = new CheckBox(), chkHook = new CheckBox(), chkVoice = new CheckBox();
        readonly List<Source> cameras;
        public Choice Result;

        public PickerForm(List<Source> monitors, List<Source> windows, List<Source> cameras, Config cfg, bool live, bool mumbleInstalled)
        {
            this.cameras = cameras;
            float s = Theme.Scale;
            int P(int v) => (int)Math.Round(v * s);
            Text = live ? "Stream wechseln" : "Was soll gestreamt werden?";
            ClientSize = new Size(P(604), P(600));
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            BackColor = Theme.Bg2; ForeColor = Theme.Fg; Font = new Font("Segoe UI", 10f);

            lv.View = View.Details; lv.FullRowSelect = true; lv.MultiSelect = false; lv.HideSelection = false; lv.ShowGroups = true;
            lv.SetBounds(P(12), P(12), P(580), P(380));
            lv.BackColor = Theme.Bg; lv.ForeColor = Theme.Fg; lv.BorderStyle = BorderStyle.None; lv.HeaderStyle = ColumnHeaderStyle.None;
            lv.Columns.Add("Quelle", P(396)); lv.Columns.Add("Programm", P(160));
            var gM = lv.Groups.Add("m", "Bildschirme"); var gW = lv.Groups.Add("w", "Fenster und Spiele"); var gC = lv.Groups.Add("c", "Kamera");
            foreach (var m in monitors) lv.Items.Add(new ListViewItem(new[] { m.Label, "Monitor" }, gM) { Tag = m });
            foreach (var w in windows) lv.Items.Add(new ListViewItem(new[] { w.Title, w.Exe }, gW) { Tag = w });
            if (cameras.Count > 0)
                lv.Items.Add(new ListViewItem(new[] { "Nur Kamera (kein Bildschirm, kein Spiel)", "Kamera" }, gC) { Tag = new Source { Kind = "camonly", Label = "Nur Kamera", Value = "camonly" } });
            string last = cfg.S("lastValue");
            var pre = lv.Items.Cast<ListViewItem>().FirstOrDefault(i => ((Source)i.Tag).Value == last) ?? (lv.Items.Count > 0 ? lv.Items[0] : null);
            if (pre != null) pre.Selected = true;
            Controls.Add(lv);

            int y = 405;
            Controls.Add(new Label { Text = "Ton von:", Location = new Point(P(12), P(y + 4)), AutoSize = true });
            cbAudio.DropDownStyle = ComboBoxStyle.DropDownList; cbAudio.FlatStyle = FlatStyle.Flat; cbAudio.SetBounds(P(90), P(y), P(502), P(28));
            cbAudio.BackColor = Theme.Bg; cbAudio.ForeColor = Theme.Fg;
            cbAudio.Items.Add("(wie gewähltes Fenster)"); cbAudio.Items.Add("(kein Ton)");
            foreach (var e in windows.Select(w => w.Exe).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(e => e, StringComparer.OrdinalIgnoreCase)) cbAudio.Items.Add(e);
            cbAudio.SelectedIndex = 0;
            Controls.Add(cbAudio);

            y = 440;
            var lblCam = new Label { Text = cameras.Count > 0 ? "Kamera:" : "Kamera: keine gefunden", Location = new Point(P(12), P(y + 4)), AutoSize = true };
            Controls.Add(lblCam);
            cbCam.DropDownStyle = ComboBoxStyle.DropDownList; cbCam.FlatStyle = FlatStyle.Flat; cbCam.SetBounds(P(90), P(y), P(270), P(28));
            cbCam.BackColor = Theme.Bg; cbCam.ForeColor = Theme.Fg;
            cbCam.Items.Add("(keine)");
            foreach (var c in cameras) cbCam.Items.Add(c.Label);
            cbCam.SelectedIndex = 0;
            int preCam = cameras.FindIndex(c => c.Value == cfg.S("lastCamera"));
            if (preCam >= 0) cbCam.SelectedIndex = preCam + 1;
            cbCam.Visible = cameras.Count > 0;
            Controls.Add(cbCam);
            chkCam.Text = "Kamera zusätzlich senden (720p)"; chkCam.Location = new Point(P(372), P(y + 2)); chkCam.AutoSize = true;
            chkCam.Checked = cfg.B("lastCamOn") && preCam >= 0; chkCam.Visible = cameras.Count > 0;
            Controls.Add(chkCam);

            chkHook.Text = "Spielaufnahme (Hook) statt Fensteraufnahme, für Vollbild-Spiele"; chkHook.Location = new Point(P(12), P(476)); chkHook.AutoSize = true;
            chkHook.Checked = cfg.B("lastGameHook");
            Controls.Add(chkHook);

            chkVoice.Location = new Point(P(12), P(504)); chkVoice.AutoSize = true;
            if (mumbleInstalled)
            {
                chkVoice.Text = "Voice-Chat beitreten (Mumble)" + (Process.GetProcessesByName("mumble").Length > 0 ? "  -  läuft schon" : "");
                chkVoice.Checked = cfg.B("lastVoiceOn", true);
            }
            else { chkVoice.Text = "Voice-Chat: Mumble ist nicht installiert"; chkVoice.Enabled = false; }
            Controls.Add(chkVoice);
            Controls.Add(new Label { Text = "Voice wird nie mit übertragen (kein Desktop-Audio). Hotkeys im Stream: Strg+Alt+1/2/3.", Location = new Point(P(12), P(532)), AutoSize = true, ForeColor = Theme.Fg2, Font = new Font("Segoe UI", 9f) });

            var ok = MakeButton(live ? "Wechseln" : "Streamen", Theme.Accent, Color.White); ok.SetBounds(P(452), P(558), P(140), P(32)); ok.DialogResult = DialogResult.OK;
            var cancel = MakeButton("Abbrechen", Theme.Bg3, Theme.Fg); cancel.SetBounds(P(330), P(558), P(112), P(32)); cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(ok); Controls.Add(cancel); AcceptButton = ok; CancelButton = cancel;

            lv.DoubleClick += (a, b) => { if (lv.SelectedItems.Count > 0) { DialogResult = DialogResult.OK; } };
            lv.SelectedIndexChanged += (a, b) =>
            {
                if (lv.SelectedItems.Count > 0 && ((Source)lv.SelectedItems[0].Tag).Kind == "camonly")
                {
                    chkCam.Checked = true;
                    if (cbCam.SelectedIndex == 0 && cbCam.Items.Count > 1) cbCam.SelectedIndex = 1;
                }
            };
            Shown += (a, b) => { Theme.DarkTitleBar(Handle); Theme.DarkControl(lv.Handle); if (pre != null) pre.EnsureVisible(); lv.Focus(); };
            FormClosing += OnClosing;
        }

        static Button MakeButton(string text, Color bg, Color fg)
        {
            var b = new Button { Text = text, BackColor = bg, ForeColor = fg, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false };
            b.FlatAppearance.BorderSize = 0;
            return b;
        }

        void OnClosing(object sender, FormClosingEventArgs e)
        {
            if (DialogResult != DialogResult.OK) return;
            if (lv.SelectedItems.Count == 0) { e.Cancel = true; return; }
            var sel = (Source)lv.SelectedItems[0].Tag;
            var cam = cbCam.SelectedIndex > 0 ? cameras[cbCam.SelectedIndex - 1] : null;
            if (sel.Kind == "camonly" && cam == null)
            {
                MessageBox.Show(this, "Für \"Nur Kamera\" bitte eine Kamera auswählen.", "Stream", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                e.Cancel = true; return;
            }
            Result = new Choice
            {
                Sel = sel,
                AudioMode = Math.Min(cbAudio.SelectedIndex, 2),
                AudioExe = cbAudio.SelectedIndex >= 2 ? (string)cbAudio.SelectedItem : null,
                GameHook = chkHook.Checked,
                Camera = cam,
                CamOn = (chkCam.Checked && cam != null) || sel.Kind == "camonly",
                VoiceOn = chkVoice.Enabled && chkVoice.Checked,
            };
        }
    }

    // Kleine Auswahl, wenn "Kamera an" gedrueckt wird und die zuletzt benutzte Kamera fehlt.
    class CameraForm : Form
    {
        readonly ComboBox cb = new ComboBox();
        readonly List<Source> cams;
        public Source Result => cb.SelectedIndex >= 0 ? cams[cb.SelectedIndex] : null;
        public CameraForm(List<Source> cams)
        {
            this.cams = cams;
            float s = Theme.Scale;
            int P(int v) => (int)Math.Round(v * s);
            Text = "Kamera wählen"; ClientSize = new Size(P(404), P(104)); StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            BackColor = Theme.Bg2; ForeColor = Theme.Fg; Font = new Font("Segoe UI", 10f);
            cb.DropDownStyle = ComboBoxStyle.DropDownList; cb.FlatStyle = FlatStyle.Flat; cb.SetBounds(P(12), P(15), P(380), P(28));
            cb.BackColor = Theme.Bg; cb.ForeColor = Theme.Fg;
            foreach (var c in cams) cb.Items.Add(c.Label);
            if (cams.Count > 0) cb.SelectedIndex = 0;
            var ok = new Button { Text = "Kamera an", BackColor = Theme.Accent, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, DialogResult = DialogResult.OK };
            ok.FlatAppearance.BorderSize = 0; ok.SetBounds(P(272), P(60), P(120), P(32));
            Controls.Add(cb); Controls.Add(ok); AcceptButton = ok;
            Shown += (a, b) => Theme.DarkTitleBar(Handle);
        }
    }

    // Einfache Texteingabe (Adresse der Website beim allerersten Start ohne relay.json).
    class InputForm : Form
    {
        readonly TextBox tb = new TextBox();
        public string Value => tb.Text.Trim();
        public InputForm(string title, string prompt, string initial)
        {
            float s = Theme.Scale;
            int P(int v) => (int)Math.Round(v * s);
            Text = title; ClientSize = new Size(P(440), P(140)); StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            BackColor = Theme.Bg2; ForeColor = Theme.Fg; Font = new Font("Segoe UI", 10f);
            Controls.Add(new Label { Text = prompt, Location = new Point(P(12), P(12)), Size = new Size(P(416), P(44)) });
            tb.SetBounds(P(12), P(60), P(416), P(28)); tb.BackColor = Theme.Bg; tb.ForeColor = Theme.Fg; tb.BorderStyle = BorderStyle.FixedSingle; tb.Text = initial ?? "";
            var ok = new Button { Text = "Weiter", BackColor = Theme.Accent, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, DialogResult = DialogResult.OK };
            ok.FlatAppearance.BorderSize = 0; ok.SetBounds(P(308), P(98), P(120), P(32));
            Controls.Add(tb); Controls.Add(ok); AcceptButton = ok;
            Shown += (a, b) => Theme.DarkTitleBar(Handle);
        }
    }
}
