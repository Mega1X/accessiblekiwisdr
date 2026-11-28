// The main window: menu bar, command box, read-only information fields,
// receiver controls and the history of everything that was said.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace KiwiAccessible
{
    partial class MainForm : Form
    {
        public const string Version = "0.1.0";
        public static string UserAgent => "KiwiSDR-Accessible/" + Version;

        readonly StartOptions options;
        readonly Settings settings;
        readonly AudioOut audio = new AudioOut();
        KiwiConnection conn;

        TextBox cmdBox, freqBox, sigBox, rxBox, statusBox, history;
        TrackBar volume;
        Button playButton;
        ComboBox modeBox, widthBox, stepBox, bandBox;
        CheckBox agcCheck, nbCheck, nrCheck;
        Label speechTarget;
        bool updating;   // true while the program, not the user, changes a control

        readonly List<string> typed = new List<string>();
        int typedPos;
        string lastCommand = "";

        public MainForm(StartOptions options, Settings settings)
        {
            this.options = options;
            this.settings = settings;
            if (options.Quiet) foreach (var k in settings.Announce.Keys.ToList()) settings.Announce[k] = false;
            Text = "KiwiSDR Accessible";
            Font = Ui.Font;
            AutoScaleMode = AutoScaleMode.Font;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(900, 760);
            MinimumSize = new Size(640, 520);

            conn = new KiwiConnection(SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext(), audio);
            conn.Preset(settings.FreqKHz, settings.Mode, settings.Lo, settings.Hi, settings.Agc, settings.ManualGain, settings.NoiseBlanker, settings.NoiseReduction, settings.Compression);
            HookConnection();
            audio.Volume = VolumeCurve(settings.Volume);
            audio.Problem += msg => BeginInvoke(new Action(() => Say(msg)));

            BuildActions();
            BuildLayout();
            BuildMenu();

            Shown += (s, e) => Start();
            FormClosing += (s, e) =>
            {
                SaveTuning();
                if (audio.Recording) audio.StopRecording();
                conn.Disconnect();
                audio.Dispose();
                UnregisterHotkeys();
                settings.Save();
            };
        }

        // The slider is 0-100; loudness follows it more evenly when squared.
        static float VolumeCurve(int v) => (float)Math.Pow(v / 100.0, 2);

        // ---------- layout ----------

        TextBox ReadOnlyField(string label, TableLayoutPanel t, ref int tab)
        {
            var l = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, TabIndex = tab++, Margin = new Padding(3, 8, 3, 3) };
            var b = new TextBox { ReadOnly = true, TabIndex = tab++, Dock = DockStyle.Fill, AccessibleName = Ui.Plain(label).TrimEnd(':'), BackColor = SystemColors.Window };
            t.Controls.Add(l);
            t.Controls.Add(b);
            return b;
        }

        T Field<T>(string label, T control, TableLayoutPanel t, ref int tab) where T : Control
        {
            var l = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, TabIndex = tab++, Margin = new Padding(3, 8, 3, 3) };
            control.TabIndex = tab++;
            control.AccessibleName = Ui.Plain(label).TrimEnd(':');
            if (control.Dock == DockStyle.None) control.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            t.Controls.Add(l);
            t.Controls.Add(control);
            return control;
        }

        void BuildLayout()
        {
            var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(8), AutoScroll = true };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            int tab = 0;

            cmdBox = Field("&Command:", new TextBox { Dock = DockStyle.Fill }, t, ref tab);
            freqBox = ReadOnlyField("Frequency:", t, ref tab);
            sigBox = ReadOnlyField("Signal:", t, ref tab);
            rxBox = ReadOnlyField("Receiver:", t, ref tab);
            statusBox = ReadOnlyField("Connection:", t, ref tab);

            volume = Field("&Volume:", new TrackBar { Minimum = 0, Maximum = 100, SmallChange = 5, LargeChange = 10, TickFrequency = 10, Value = settings.Volume, Dock = DockStyle.Fill }, t, ref tab);

            t.Controls.Add(new Label { Text = "", AutoSize = true });
            playButton = new Button { Text = "&Play", AutoSize = true, TabIndex = tab++, Anchor = AnchorStyles.Left };
            t.Controls.Add(playButton);

            modeBox = Field("M&ode:", new AccessibleComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 360 }, t, ref tab);
            foreach (var m in Modes.All) modeBox.Items.Add(m.Name);
            widthBox = Field("Filter &width:", new AccessibleComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 360 }, t, ref tab);
            stepBox = Field("Tuning &step:", new AccessibleComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 360 }, t, ref tab);
            foreach (var s in Steps) stepBox.Items.Add(Fmt.Step(s));
            bandBox = Field("&Band:", new AccessibleComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 360 }, t, ref tab);
            bandBox.Items.Add("Not in a listed band");
            foreach (var b in Bands.All) bandBox.Items.Add(b.Name);

            var checks = new FlowLayoutPanel { AutoSize = true, TabIndex = tab++, WrapContents = false, Anchor = AnchorStyles.Left };
            agcCheck = new CheckBox { Text = "A&GC", AutoSize = true, TabIndex = 0 };
            nbCheck = new CheckBox { Text = "Noise b&lanker", AutoSize = true, TabIndex = 1 };
            nrCheck = new CheckBox { Text = "Noise &reduction", AutoSize = true, TabIndex = 2 };
            checks.Controls.AddRange(new Control[] { agcCheck, nbCheck, nrCheck });
            t.Controls.Add(new Label { Text = "", AutoSize = true });
            t.Controls.Add(checks);

            history = Field("Histor&y:", new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Height = 200, BackColor = SystemColors.Window }, t, ref tab);

            t.RowCount = (t.Controls.Count + 1) / 2;
            t.RowStyles.Clear();
            for (int i = 0; i < t.RowCount - 1; i++) t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));   // the history fills the rest

            speechTarget = new Label { Text = "", AutoSize = false, Size = new Size(1, 1), Location = new Point(0, 0), TabStop = false, AccessibleName = "Announcements" };
            Controls.Add(t);
            Controls.Add(speechTarget);
            Speech.NotificationTarget = speechTarget;

            cmdBox.KeyDown += CmdKeyDown;
            volume.ValueChanged += (s, e) =>
            {
                if (updating) return;
                settings.Volume = volume.Value;
                audio.Volume = VolumeCurve(volume.Value);
            };
            playButton.Click += (s, e) => RunCommandSafely(() => Act("p"));
            modeBox.SelectionChangeCommitted += (s, e) =>
            {
                if (updating || modeBox.SelectedIndex < 0) return;
                RunCommandSafely(() => SetMode(Modes.All[modeBox.SelectedIndex].Id, quiet: true));
            };
            widthBox.SelectionChangeCommitted += (s, e) =>
            {
                if (updating || widthBox.SelectedIndex < 0 || widthBox.SelectedIndex >= widthChoices.Count) return;
                RunCommandSafely(() => SetWidth(widthChoices[widthBox.SelectedIndex], quiet: true));
            };
            stepBox.SelectionChangeCommitted += (s, e) =>
            {
                if (updating || stepBox.SelectedIndex < 0) return;
                settings.StepKHz = Steps[stepBox.SelectedIndex];
                settings.Save();
            };
            bandBox.SelectionChangeCommitted += (s, e) =>
            {
                if (updating || bandBox.SelectedIndex <= 0) return;
                RunCommandSafely(() => GoToBand(Bands.All[bandBox.SelectedIndex - 1], quiet: true));
            };
            agcCheck.CheckedChanged += (s, e) => { if (!updating && agcCheck.Checked != conn.Agc) RunCommandSafely(() => Act("agc")); };
            nbCheck.CheckedChanged += (s, e) => { if (!updating && nbCheck.Checked != conn.NoiseBlanker) RunCommandSafely(() => Act("nb")); };
            nrCheck.CheckedChanged += (s, e) => { if (!updating && nrCheck.Checked != conn.NoiseReduction) RunCommandSafely(() => Act("nr")); };

            settleTimer = new System.Windows.Forms.Timer { Interval = SignalSettleMs + 50 };
            settleTimer.Tick += (s, e) => { settleTimer.Stop(); RefreshFields(); };

            var refresh = new System.Windows.Forms.Timer { Interval = 1000 };
            refresh.Tick += (s, e) => { Every1s(); RefreshFields(); };
            refresh.Start();
        }

        void CmdKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter && e.Modifiers == Keys.None)
            {
                e.Handled = e.SuppressKeyPress = true;
                var line = cmdBox.Text.Trim();
                cmdBox.Clear();
                if (line == "") line = lastCommand;
                else
                {
                    lastCommand = line;
                    if (typed.Count == 0 || typed[typed.Count - 1] != line) typed.Add(line);
                }
                typedPos = typed.Count;
                if (line != "") RunCommandSafely(() => RunLine(line));
            }
            else if (e.KeyCode == Keys.Up && e.Modifiers == Keys.None && typed.Count > 0)
            {
                e.Handled = e.SuppressKeyPress = true;
                typedPos = Math.Max(0, typedPos - 1);
                cmdBox.Text = typed[typedPos];
                cmdBox.SelectionStart = cmdBox.Text.Length;
            }
            else if (e.KeyCode == Keys.Down && e.Modifiers == Keys.None && typed.Count > 0)
            {
                e.Handled = e.SuppressKeyPress = true;
                typedPos = Math.Min(typed.Count, typedPos + 1);
                cmdBox.Text = typedPos < typed.Count ? typed[typedPos] : "";
                cmdBox.SelectionStart = cmdBox.Text.Length;
            }
        }

        void RunCommandSafely(Action a)
        {
            try { a(); }
            catch (Exception ex) { Say("Error: " + ex.Message); }
            // A command may have changed the control you are on (Ctrl+Shift+M while on Mode):
            // bring it up to date now. The signal settles a moment after tuning, so the
            // Signal field gets one fresh reading a second after the last command.
            RefreshFields(syncFocused: true);
            signalDueAt = DateTime.UtcNow.AddMilliseconds(SignalSettleMs);
            settleTimer.Stop();
            settleTimer.Start();
        }

        const int SignalSettleMs = 1000;
        DateTime? signalDueAt;
        System.Windows.Forms.Timer settleTimer;

        // ---------- output ----------

        int forceSpeech;   // > 0 while a global shortcut runs: always speak its result

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        bool InForeground()
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
            return pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        }

        // A reply to something the user did.
        void Say(string text)
        {
            AddHistory(text);
            if (InForeground() || forceSpeech > 0 || settings.SpeakInBackground) Speech.Speak(text);
        }

        // An automatic announcement.
        void SayAuto(string text)
        {
            AddHistory(text);
            if (InForeground() || settings.SpeakInBackground) Speech.Speak(text);
        }

        void AddHistory(string text)
        {
            TestLog?.Invoke(text);
            var line = text.Replace("\r", "").Replace("\n", " ") + "\r\n";
            if (history.Focused)
            {
                // Don't move the reading position of someone reviewing the history.
                int ss = history.SelectionStart, sl = history.SelectionLength;
                history.Text += line;
                history.Select(ss, sl);
            }
            else
            {
                if (history.TextLength > 200000) history.Text = history.Text.Substring(history.TextLength - 150000);
                history.AppendText(line);
            }
        }

        // ---------- fields ----------

        static void SetText(TextBox b, string s)
        {
            if (b.Text != s) b.Text = s;
        }

        string connState = "Not connected";

        // syncFocused: also update the control that has focus. Only after a command; the
        // regular once-a-second refresh leaves it alone so it doesn't fight the arrow keys.
        void RefreshFields(bool syncFocused = false)
        {
            updating = true;
            try
            {
                bool Free(Control c) => syncFocused || !c.Focused;
                SetText(freqBox, FrequencyText());
                // The signal changes all the time. While someone is reading the field it is
                // left alone, so the screen reader isn't interrupted, except for one fresh
                // reading a second after tuning. Ctrl+W speaks it regularly.
                bool sigDue = signalDueAt.HasValue && DateTime.UtcNow >= signalDueAt.Value;
                if (sigDue) signalDueAt = null;
                if (!sigBox.Focused || sigBox.Text == "" || sigDue)
                    SetText(sigBox, conn.Ready && conn.HasSignal ? Fmt.Signal(conn.SignalDbm) + (conn.Overload ? ", overload" : "") : "");
                SetText(rxBox, ReceiverText());
                SetText(statusBox, connState + (audio.Recording ? $", recording {(int)audio.RecordingLength.TotalMinutes}:{audio.RecordingLength.Seconds:00}" : ""));

                bool on = conn.Ready || connecting;
                playButton.Text = on ? "Sto&p" : "&Play";
                if (volume.Value != settings.Volume) volume.Value = settings.Volume;

                int mi = Array.FindIndex(Modes.All, m => m.Id == conn.Mode);
                if (Free(modeBox) && mi >= 0) modeBox.SelectedIndex = mi;
                FillWidths(syncFocused);
                int si = Array.FindIndex(Steps, x => Math.Abs(x - settings.StepKHz) < 1e-9);
                if (Free(stepBox)) stepBox.SelectedIndex = si >= 0 ? si : -1;
                var band = Bands.At(conn.FreqKHz);
                if (Free(bandBox)) bandBox.SelectedIndex = band == null ? 0 : Array.IndexOf(Bands.All, band) + 1;
                if (Free(agcCheck)) agcCheck.Checked = conn.Agc;
                if (Free(nbCheck)) nbCheck.Checked = conn.NoiseBlanker;
                if (Free(nrCheck)) nrCheck.Checked = conn.NoiseReduction;
                Text = conn.Url == null ? "KiwiSDR Accessible" : $"KiwiSDR Accessible - {ReceiverName()}";
            }
            finally { updating = false; }
        }

        // ---------- start ----------

        void Start()
        {
            cmdBox.Focus();
            if (settings.GlobalHotkeys) RegisterHotkeys();
            AddHistory("KiwiSDR Accessible " + Version + ". Type h and press Enter for the commands, or use the menus. Speech: " + Speech.Engine() + ".");
            if (settings.LoadProblem != null) Say(settings.LoadProblem);
            if (options.Help) ShowCommandHelp();
            if (options.FreqKHz.HasValue) conn.SetFrequency(options.FreqKHz.Value);
            if (options.Mode != null && Modes.Find(options.Mode) != null) conn.SetMode(options.Mode);
            string start = null;
            if (!string.IsNullOrEmpty(options.Url))
            {
                start = Net.Canonical(options.Url);
                if (start == null) Say("The address given with --url is not valid.");
            }
            else if (!options.NoResume && Net.Canonical(settings.LastUrl) != null) start = settings.LastUrl;
            if (start != null) ConnectTo(start);
            else BeginInvoke(new Action(() => OpenReceivers(new string[0])));
        }
    }

    class StartOptions
    {
        public string Url, Mode;
        public double? FreqKHz;
        public bool NoResume, Quiet, Help, Debug;

        public static StartOptions Parse(string[] args)
        {
            var o = new StartOptions();
            for (int i = 0; i < args.Length; i++)
            {
                var a = args[i];
                var eq = a.IndexOf('=');
                var name = (eq > 0 ? a.Substring(0, eq) : a).TrimStart('-', '/').ToLowerInvariant();
                string Next() => eq > 0 ? a.Substring(eq + 1) : (i + 1 < args.Length ? args[++i] : null);
                switch (name)
                {
                    case "url": o.Url = Next(); break;
                    case "freq": case "f": o.FreqKHz = Fmt.ParseFreq(Next()); break;
                    case "mode": case "m": o.Mode = Next(); break;
                    case "no-resume": o.NoResume = true; break;
                    case "quiet": o.Quiet = true; break;
                    case "debug": o.Debug = true; break;
                    case "help": case "h": case "?": o.Help = true; break;
                }
            }
            return o;
        }
    }
}
