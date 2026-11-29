// What the actions do: connecting, tuning, modes and filters, audio,
// information, time limits, recording, bookmarks and global shortcuts.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KiwiAccessible
{
    partial class MainForm
    {
        static readonly double[] Steps = { 0.01, 0.05, 0.1, 0.5, 1, 2.5, 5, 9, 10, 100, 1000 };

        bool connecting;
        string password;
        int reconnectAttempt;
        System.Windows.Forms.Timer reconnectTimer;
        Receiver info;                 // what the directories or the receiver's /status say about it
        string lastBandAnnounced;

        static string OnOff(bool b) => b ? "on" : "off";

        bool Ann(string key) => settings.Announce.TryGetValue(key, out var v) && v;

        // ---------- the connection ----------

        void HookConnection()
        {
            conn.Progress += msg => { connState = msg; if (Ann("conn")) SayAuto(msg); else AddHistory(msg); RefreshFields(); };
            conn.Started += () =>
            {
                connecting = false;
                reconnectAttempt = 0;
                connState = "Listening";
                audio.Start();
                var text = $"Connected to {ReceiverName()}. {FrequencyText()}.";
                if (Ann("conn")) SayAuto(text); else AddHistory(text);
                if (conn.FreqOffsetKHz != 0) AddHistory($"This receiver's frequencies are offset by {Fmt.KHz(conn.FreqOffsetKHz)}; it covers {Fmt.KHz(conn.FreqOffsetKHz)} to {Fmt.KHz(conn.FreqOffsetKHz + conn.MaxKHz)}.");
                lastBandAnnounced = Bands.At(conn.FreqKHz)?.Name;
                RefreshFields();
            };
            conn.Stopped += OnStopped;
            conn.UsersChanged += CheckTimeLimit;
            KiwiConnection.Debug = options.Debug;
            conn.Log += msg => { if (options.Debug) AddHistory(msg); };
        }

        void ConnectTo(string url, string pwd = null)
        {
            var u = Net.Canonical(url);
            if (u == null) { Say("That is not a receiver address."); return; }
            reconnectTimer?.Stop();
            if (audio.Recording) Say("Recording stopped: " + Path.GetFileName(audio.StopRecording()) + ".");
            bool newReceiver = conn.Url == null || Net.HostKey(conn.Url) != Net.HostKey(u);
            if (newReceiver) { password = pwd; info = null; warned.Clear(); }
            else if (pwd != null) password = pwd;
            settings.LastUrl = u;
            settings.Save();
            connecting = true;
            conn.Connect(u, password);
            if (newReceiver) LoadInfo(u);
            RefreshFields();
        }

        async void LoadInfo(string url)
        {
            var key = Net.HostKey(url);
            var listed = ReceiverDialog.CacheOrNull?.Receivers.FirstOrDefault(r => r.Key == key);
            if (listed != null) info = listed;
            try
            {
                var st = await ReceiverDirectory.GetStatus(url);
                if (conn.Url != null && Net.HostKey(conn.Url) == key)
                {
                    if (listed != null) st.Sources.AddRange(listed.Sources);
                    if (st.Lat == null && listed != null) { st.Lat = listed.Lat; st.Lon = listed.Lon; }
                    info = st;
                    RefreshFields();
                }
            }
            catch { /* the status page is optional */ }
        }

        void OnStopped(KiwiStop stop)
        {
            connecting = false;
            audio.Stop();
            if (audio.Recording) AddHistory("Recording stopped: " + Path.GetFileName(audio.StopRecording()) + ".");
            switch (stop.Reason)
            {
                case StopReason.AppsLimited when stop.Slots == 0:
                    var key = Net.HostKey(conn.Url);
                    if (!settings.WebPageOnly.Contains(key)) { settings.WebPageOnly.Add(key); settings.Save(); }
                    connState = "Not connected: " + stop.Message;
                    Say(stop.Message + " It won't be shown in the receiver list again. Press Ctrl+O to choose another receiver.");
                    RefreshFields();
                    return;
                case StopReason.Redirect:
                    Say(stop.Message);
                    if (Net.Canonical(stop.RedirectUrl) != null) { ConnectTo(stop.RedirectUrl); return; }
                    break;
                case StopReason.NeedPassword:
                    connState = "Password needed";
                    Say(stop.Message);
                    var p = AskDialog.Ask(this, "Password", stop.Message + " Type the password, or Cancel to choose another receiver:", "", secret: true);
                    if (p != null) { ConnectTo(conn.Url, p); return; }
                    connState = "Not connected: " + stop.Message;
                    RefreshFields();
                    return;
                case StopReason.Lost:
                    if (stop.WasReady || reconnectAttempt > 0)
                    {
                        if (reconnectAttempt < 5)
                        {
                            int delay = 3 << reconnectAttempt;   // 3, 6, 12, 24, 48 s
                            reconnectAttempt++;
                            connState = $"Connection lost, trying again in {delay} seconds";
                            if (Ann("conn")) SayAuto($"{stop.Message} Trying again in {delay} seconds."); else AddHistory(stop.Message);
                            reconnectTimer?.Stop();
                            reconnectTimer = new System.Windows.Forms.Timer { Interval = delay * 1000 };
                            reconnectTimer.Tick += (s, e) => { reconnectTimer.Stop(); if (!conn.Ready && !connecting && conn.Url != null) { connecting = true; conn.Connect(conn.Url, password); } };
                            reconnectTimer.Start();
                            RefreshFields();
                            return;
                        }
                        reconnectAttempt = 0;
                        stop.Message += " Gave up after 5 tries.";
                    }
                    break;
            }
            connState = "Not connected: " + stop.Message;
            string hint = stop.Reason == StopReason.Busy || stop.Reason == StopReason.AppsLimited || stop.Reason == StopReason.DailyLimit || stop.Reason == StopReason.Down || stop.Reason == StopReason.Kicked
                ? " Press Ctrl+O to choose another receiver."
                : " Press Ctrl+P to try again, or Ctrl+O for another receiver.";
            Say(stop.Message + hint);
            RefreshFields();
        }

        void Disconnect(string why)
        {
            reconnectTimer?.Stop();
            reconnectAttempt = 0;
            connecting = false;
            if (audio.Recording) Say("Recording stopped: " + Path.GetFileName(audio.StopRecording()) + ".");
            conn.Disconnect();
            audio.Stop();
            connState = why;
        }

        bool NeedConn()
        {
            if (conn.Ready) return true;
            Say(connecting ? "Still connecting." : "Not connected. Press Ctrl+O to choose a receiver.");
            return false;
        }

        void PlayStop()
        {
            if (conn.Ready || connecting)
            {
                Disconnect("Stopped. Press Ctrl+P to listen again.");
                Say("Stopped. The channel is free for someone else.");
                return;
            }
            if (Net.Canonical(settings.LastUrl) == null) { OpenReceivers(new string[0]); return; }
            ConnectTo(settings.LastUrl);
        }

        void OpenReceivers(string[] args, bool favourites = false)
        {
            var q = string.Join(" ", args ?? new string[0]);
            using (var d = new ReceiverDialog(settings, q, conn.Url ?? settings.LastUrl, conn.FreqKHz, favourites))
            {
                if (d.ShowDialog(this) == DialogResult.OK && d.ChosenUrl != null) ConnectTo(d.ChosenUrl);
            }
        }

        void ConnectCommand(string[] a)
        {
            if (a.Length == 0) { var v = AskDialog.Ask(this, "Connect to an address", "Receiver address, for example myradio.example.com:8073:", ""); if (v == null) return; a = new[] { v }; }
            ConnectTo(string.Join("", a));
        }

        string ReceiverName()
        {
            if (info != null && info.Name != "") return info.Name;
            var cfgName = Net.Clean(conn.Config.Str("rx_name"));
            if (cfgName != "") return cfgName;
            return conn.Url == null ? "no receiver" : Net.HostKey(conn.Url);
        }

        int ActiveUsers() => conn.Users.Count(u => u.Active);

        string ReceiverText()
        {
            if (conn.Url == null) return "";
            var bits = new List<string> { ReceiverName() };
            if (info != null && info.Location != "" && bits[0].IndexOf(info.Location, StringComparison.OrdinalIgnoreCase) < 0) bits.Add(info.Location);
            if (conn.Ready && conn.Users.Count > 0) bits.Add($"{ActiveUsers()} of {conn.Users.Count} channels in use");
            var me = conn.Me;
            if (conn.Ready && me != null && me.RemainingSec > 0)
                bits.Add((me.RemainingType == 2 ? "daily limit " : "inactivity timeout in ") + Fmt.Minutes(me.RemainingSec) + (me.RemainingType == 2 ? " left" : ""));
            return string.Join(", ", bits);
        }

        string FrequencyText()
        {
            var band = Bands.At(conn.FreqKHz);
            return $"{Fmt.KHz(conn.FreqKHz)}, {Modes.Name(conn.Mode)}, filter {Fmt.Hz(conn.Hi - conn.Lo)}{(band != null ? ", " + band.Name : "")}";
        }

        void SaveTuning()
        {
            settings.FreqKHz = conn.FreqKHz;
            settings.Mode = conn.Mode;
            var m = Modes.Find(conn.Mode);
            if (m != null && (conn.Lo != m.Lo || conn.Hi != m.Hi)) { settings.Lo = conn.Lo; settings.Hi = conn.Hi; }
            else { settings.Lo = settings.Hi = null; }
            settings.Agc = conn.Agc; settings.ManualGain = conn.ManualGain;
            settings.NoiseBlanker = conn.NoiseBlanker; settings.NoiseReduction = conn.NoiseReduction; settings.Compression = conn.Compression;
        }

        DateTime lastSave = DateTime.Now;

        void Every1s()
        {
            if (watching && conn.Ready && (DateTime.Now - lastWatch).TotalSeconds >= 2)
            {
                lastWatch = DateTime.Now;
                if (conn.HasSignal) Say(Fmt.SUnits(conn.SignalDbm) + ", " + Math.Round(conn.SignalDbm));
            }
            if (Ann("overload") && conn.Ready && conn.Overload != lastOverload)
            {
                lastOverload = conn.Overload;
                if (lastOverload) SayAuto("Receiver overload.");
            }
            if ((DateTime.Now - lastSave).TotalSeconds > 30) { lastSave = DateTime.Now; SaveTuning(); settings.Save(); }
        }

        bool lastOverload;

        // ---------- time limits ----------

        readonly HashSet<string> warned = new HashSet<string>();

        void CheckTimeLimit()
        {
            var me = conn.Me;
            if (me == null || me.RemainingSec <= 0) return;
            int rn = me.RemainingSec;
            string kind = me.RemainingType == 2 ? "daily" : "inactivity";
            if (rn > 330) { warned.RemoveWhere(w => w.StartsWith(kind)); return; }   // tuning reset the timer
            string text = null;
            if (rn <= 70 && warned.Add(kind + "1"))
                text = kind == "daily" ? "One minute left of this receiver's daily time limit." : "Inactivity timeout in one minute. Tune, or press Ctrl+K, to stay connected.";
            else if (rn > 70 && rn <= 330 && warned.Add(kind + "5"))
                text = kind == "daily" ? $"{Fmt.Minutes(rn)} left of this receiver's daily time limit." : $"Inactivity timeout in {Fmt.Minutes(rn)}. Tune, or press Ctrl+K, to stay connected.";
            if (text == null) return;
            if (Ann("limit")) SayAuto(text); else AddHistory(text);
        }

        void StillHere()
        {
            if (!NeedConn()) return;
            conn.StillHere();
            warned.RemoveWhere(w => w.StartsWith("inactivity"));
            Say("Told the receiver you are still listening.");
        }

        string TimeText()
        {
            var me = conn.Me;
            if (me == null) return "No time limit information yet.";
            var t = $"Connected for {me.Connected}.";
            if (me.RemainingSec <= 0) return t + " No time limit applies.";
            return t + (me.RemainingType == 2 ? $" {Fmt.Minutes(me.RemainingSec)} left of the daily limit." : $" Inactivity timeout in {Fmt.Minutes(me.RemainingSec)} unless you tune.");
        }

        // ---------- tuning ----------

        void TuneTo(string arg)
        {
            if (string.IsNullOrWhiteSpace(arg)) { Say($"{FrequencyText()}. Type a frequency after f, for example f 9580 or f 9.58."); return; }
            var k = Fmt.ParseFreq(arg);
            if (k == null) { Say($"\"{arg}\" is not a frequency. Examples: 9580, 9.58, 198k."); return; }
            TuneKHz(k.Value);
        }

        void TuneKHz(double kHz)
        {
            double lo = conn.FreqOffsetKHz, hi = conn.FreqOffsetKHz + conn.MaxKHz;
            if (kHz < lo || kHz > hi) { Say($"{Fmt.KHz(kHz)} is outside this receiver's range, {Fmt.KHz(lo)} to {Fmt.KHz(hi)}."); return; }
            conn.SetFrequency(kHz);
            warned.RemoveWhere(w => w.StartsWith("inactivity"));
            AnnounceTuning();
        }

        void AnnounceTuning()
        {
            var band = Bands.At(conn.FreqKHz);
            string bandText = "";
            if (band?.Name != lastBandAnnounced)
            {
                lastBandAnnounced = band?.Name;
                if (Ann("band")) bandText = band != null ? ", " + band.Name : ", out of band";
            }
            // The frequency is kept while there's no connection and sent when one starts; say so, as nothing can be heard.
            var state = conn.Ready ? "" : connecting ? ", still connecting" : ", not connected";
            var t = Fmt.KHz(conn.FreqKHz) + bandText + state;
            if (Ann("freq") || bandText != "" || state != "") Say(t); else AddHistory(t);
        }

        void TuneStep(int dir, string arg, double? fixedStep = null)
        {
            double step = fixedStep ?? settings.StepKHz;
            if (!string.IsNullOrWhiteSpace(arg))
            {
                var v = Fmt.ParseNumber(arg.TrimEnd('k', 'K'));
                if (v == null || v <= 0) { Say($"\"{arg}\" is not a step in kHz."); return; }
                step = v.Value;
            }
            double f = conn.FreqKHz + dir * step;
            // stay on the step's grid: 9583 up 5 goes to 9585, not 9588
            if (step >= 1 && fixedStep == null && string.IsNullOrWhiteSpace(arg))
            {
                double snapped = dir > 0 ? Math.Floor(conn.FreqKHz / step + 1e-9) * step + step : Math.Ceiling(conn.FreqKHz / step - 1e-9) * step - step;
                f = snapped;
            }
            TuneKHz(Math.Round(f, 3));
        }

        void StepCommand(string arg)
        {
            if (string.IsNullOrWhiteSpace(arg)) { Say($"Tuning step {Fmt.Step(settings.StepKHz)}. Choices: {string.Join(", ", Steps.Select(Fmt.Step))}. Type step and a number of kHz, for example step 5."); return; }
            var v = Fmt.ParseNumber(arg.TrimEnd('k', 'K'));
            if (v == null || v <= 0 || v > 10000) { Say("Type the step in kHz, for example step 5 or step 0.1."); return; }
            settings.StepKHz = v.Value;
            settings.Save();
            Say($"Tuning step {Fmt.Step(v.Value)}.");
        }

        void GoToBand(Band b, bool quiet = false)
        {
            conn.SetMode(b.Mode);
            if (!Steps.Contains(settings.StepKHz) || settings.StepKHz != b.Step) settings.StepKHz = b.Step;
            lastBandAnnounced = b.Name;
            TuneKHz(b.Start);
            if (!quiet) Say($"{b.Name}, {Fmt.KHz(conn.FreqKHz)}, {Modes.Name(conn.Mode)}, step {Fmt.Step(settings.StepKHz)}.");
            else AddHistory($"{b.Name}, {Modes.Name(conn.Mode)}");
        }

        void BandCommand(string arg)
        {
            var a = (arg ?? "").Trim();
            if (a == "" ) { Say("Bands: " + string.Join(", ", Bands.All.Select(b => b.Short))); return; }
            if (a == "+" || a == "next") { NextBand(+1); return; }
            if (a == "-" || a == "prev" || a == "previous") { NextBand(-1); return; }
            var band = Bands.Find(a);
            if (band == null) { Say($"No band called \"{a}\". Type band on its own for the list."); return; }
            GoToBand(band);
        }

        void NextBand(int dir)
        {
            var b = Bands.Next(conn.FreqKHz, dir);
            if (b == null) { Say(dir > 0 ? "No more bands above." : "No more bands below."); return; }
            GoToBand(b);
        }

        // ---------- modes and filters ----------

        void SetMode(string id, bool quiet = false)
        {
            var m = Modes.Find(id);
            if (m == null) { Say($"Unknown mode \"{id}\". Modes: {string.Join(", ", Modes.All.Select(x => x.Id))}."); return; }
            conn.SetMode(m.Id);
            if (m.Sideband && settings.StepKHz > 1) settings.StepKHz = m.Id.StartsWith("cw") ? 0.1 : 1;
            var t = $"{m.Name}, filter {Fmt.Hz(conn.Hi - conn.Lo)}.";
            if (quiet) AddHistory(t); else Say(t);
        }

        void ModeCommand(string arg)
        {
            if (string.IsNullOrWhiteSpace(arg)) { Say($"Mode {Modes.Name(conn.Mode)}. Modes: {string.Join(", ", Modes.All.Select(x => x.Id))}."); return; }
            SetMode(arg);
        }

        void NextMode()
        {
            int i = Array.IndexOf(Modes.Common, conn.Mode);
            SetMode(Modes.Common[(i + 1) % Modes.Common.Length]);
        }

        static int[] WidthList(string mode)
        {
            switch (mode)
            {
                case "lsb": case "lsn": case "usb": case "usn": return new[] { 1800, 2100, 2400, 2700, 3000, 3500 };
                case "cw": case "cwn": return new[] { 60, 100, 200, 300, 400, 500, 800, 1000 };
                case "sau": case "sal": return new[] { 2500, 3500, 4900, 6000 };
                case "nbfm": case "nnfm": return new[] { 6000, 9000, 12000, 16000 };
                default: return new[] { 3000, 4000, 5000, 6000, 8000, 9800, 12000 };
            }
        }

        // Low and high edges for a filter width in a mode, keeping its usual shape.
        static (int lo, int hi) Passband(string mode, int w)
        {
            switch (mode)
            {
                case "usb": case "usn": return (300, 300 + w);
                case "lsb": case "lsn": return (-300 - w, -300);
                case "cw": case "cwn": return (500 - w / 2, 500 + w / 2);
                case "sau": return (0, w);
                case "sal": return (-w, 0);
                default: return (-w / 2, w / 2);
            }
        }

        List<int> widthChoices = new List<int>();

        void FillWidths(bool syncFocused = false)
        {
            int cur = conn.Hi - conn.Lo;
            var list = WidthList(conn.Mode).ToList();
            if (!list.Contains(cur)) { list.Add(cur); list.Sort(); }
            if (!list.SequenceEqual(widthChoices))
            {
                widthChoices = list;
                widthBox.Items.Clear();
                foreach (var w in list) widthBox.Items.Add(Fmt.Hz(w));
            }
            if (syncFocused || !widthBox.Focused) widthBox.SelectedIndex = widthChoices.IndexOf(cur);
        }

        void SetWidth(int w, bool quiet = false)
        {
            if (w < 20 || w > 24000) { Say("The filter width must be between 20 Hz and 24 kHz."); return; }
            var (lo, hi) = Passband(conn.Mode, w);
            conn.SetPassband(lo, hi);
            var t = $"Filter {Fmt.Hz(w)}.";
            if (quiet) AddHistory(t); else Say(t);
        }

        void WidthCommand(string arg)
        {
            var a = (arg ?? "").Trim().ToLowerInvariant();
            if (a == "") { Say($"Filter {Fmt.Hz(conn.Hi - conn.Lo)}, from {conn.Lo} to {conn.Hi} Hz. Type w and a width, for example w 2400 or w 2.4k; w+ and w- step it."); return; }
            if (a == "+" || a == "-") { WiderNarrower(a == "+" ? 1 : -1); return; }
            if (a == "default" || a == "reset") { conn.SetMode(conn.Mode); Say($"Filter {Fmt.Hz(conn.Hi - conn.Lo)}, the usual for {Modes.Name(conn.Mode)}."); return; }
            bool k = a.EndsWith("k") || a.EndsWith("khz");
            var v = Fmt.ParseNumber(a.Replace("khz", "").Replace("hz", "").TrimEnd('k'));
            if (v == null) { Say("Type the width in Hz, or in kHz with k: w 2400, w 2.4k."); return; }
            int hz = (int)Math.Round(k || v < 20 ? v.Value * 1000 : v.Value);
            SetWidth(hz);
        }

        void WiderNarrower(int dir)
        {
            int cur = conn.Hi - conn.Lo;
            var list = WidthList(conn.Mode);
            int? next = dir > 0 ? list.Where(x => x > cur).Cast<int?>().FirstOrDefault() : list.Where(x => x < cur).Cast<int?>().LastOrDefault();
            if (next == null) { Say(dir > 0 ? $"Already the widest, {Fmt.Hz(cur)}." : $"Already the narrowest, {Fmt.Hz(cur)}."); return; }
            SetWidth(next.Value);
        }

        // ---------- audio ----------

        int volumeBeforeMute = -1;

        void SetVolume(int v)
        {
            v = Math.Max(0, Math.Min(100, v));
            settings.Volume = v;
            audio.Volume = VolumeCurve(v);
            settings.Save();
        }

        void VolumeCommand(string arg)
        {
            var a = (arg ?? "").Trim();
            if (a == "") { Say($"Volume {settings.Volume}."); return; }
            int v;
            if (a == "+") v = settings.Volume + 5;
            else if (a == "-") v = settings.Volume - 5;
            else if (!int.TryParse(a, out v)) { Say("Volume is 0 to 100, for example vol 70."); return; }
            SetVolume(v);
            Say($"Volume {settings.Volume}.");
        }

        void Mute()
        {
            if (settings.Volume > 0) { volumeBeforeMute = settings.Volume; SetVolume(0); Say("Muted."); }
            else { SetVolume(volumeBeforeMute > 0 ? volumeBeforeMute : 50); Say($"Volume {settings.Volume}."); }
        }

        void LevelCommand()
        {
            if (!NeedConn()) return;
            var p = audio.TakePeak();
            Say(p < 0.001 ? "Audio level: silent." : $"Audio peak {Math.Round(20 * Math.Log10(p))} dB, buffer {audio.BufferedSeconds:0.0} seconds.");
        }

        void RecordCommand()
        {
            if (audio.Recording)
            {
                var len = audio.RecordingLength;
                var path = audio.StopRecording();
                Say($"Recording stopped after {(int)len.TotalMinutes} minutes {len.Seconds} seconds. Saved as {Path.GetFileName(path)} in {Path.GetDirectoryName(path)}.");
                return;
            }
            if (!NeedConn()) return;
            var name = $"{DateTime.Now:yyyy-MM-dd HHmm} {Fmt.Num(conn.FreqKHz)} kHz {conn.Mode.ToUpperInvariant()} {SafeName(ReceiverName())}";
            if (name.Length > 120) name = name.Substring(0, 120);
            var file = Path.Combine(settings.RecordingsFolder, name.Trim() + ".wav");
            try { audio.StartRecording(file, conn.Stereo); Say($"Recording to {Path.GetFileName(file)}. Ctrl+R stops."); }
            catch (Exception e) { Say("Could not start recording: " + e.Message); }
        }

        static string SafeName(string s)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, ' ');
            return System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ").Trim();
        }

        // ---------- information ----------

        string StatusText()
        {
            if (conn.Url == null) return "Not connected. Press Ctrl+O to choose a receiver.";
            var bits = new List<string> { FrequencyText() };
            if (conn.Ready && conn.HasSignal) bits.Add(Fmt.Signal(conn.SignalDbm));
            bits.Add(ReceiverText());
            if (!conn.Ready) bits.Add(connState);
            if (audio.Recording) bits.Add("recording");
            return string.Join(". ", bits.Where(b => b != "")) + ".";
        }

        void SignalCommand()
        {
            if (!NeedConn()) return;
            if (!conn.HasSignal) { Say("No signal reading yet."); return; }
            Say(Fmt.Signal(conn.SignalDbm) + (conn.Overload ? ". The receiver is overloaded." : "."));
        }

        void InfoCommand()
        {
            if (conn.Url == null) { NeedConn(); return; }
            var r = info ?? new Receiver { Name = ReceiverName(), Url = conn.Url };
            var sb = new StringBuilder(ReceiverDialog.Details(r, null));
            sb.AppendLine();
            sb.AppendLine("This connection:");
            sb.AppendLine("  " + (conn.Ready ? "Listening" : connState));
            if (conn.Channel >= 0) sb.AppendLine($"  Your channel: {conn.Channel + 1}" + (conn.Channels > 0 ? $" of {conn.Channels}" : ""));
            if (conn.Version != "") sb.AppendLine("  KiwiSDR software version " + conn.Version);
            if (conn.SampleRate > 0) sb.AppendLine($"  Audio sample rate {conn.SampleRate:0.###} Hz, {(conn.Compression ? "compressed" : "uncompressed")}");
            sb.AppendLine($"  Coverage {Fmt.KHz(conn.FreqOffsetKHz)} to {Fmt.KHz(conn.FreqOffsetKHz + conn.MaxKHz)}");
            var cfgLoc = Net.Clean(conn.Config.Str("rx_location"));
            var cfgAnt = Net.Clean(conn.Config.Str("rx_antenna"));
            if (cfgLoc != "" && cfgLoc != r.Location) sb.AppendLine("  Location (from the receiver): " + cfgLoc);
            if (cfgAnt != "" && cfgAnt != r.Antenna) sb.AppendLine("  Antenna (from the receiver): " + cfgAnt);
            sb.AppendLine("  " + TimeText());
            TextDialog.Show(this, "Receiver information", sb.ToString());
        }

        void UsersCommand()
        {
            if (!NeedConn()) return;
            var list = conn.Users.Where(u => u.Active).ToList();
            if (list.Count == 0) { Say("No listener information yet; it arrives every 5 seconds."); return; }
            Say($"{list.Count} of {conn.Users.Count} channels in use.");
            foreach (var u in list)
            {
                var who = u.Channel == conn.Channel ? "you" : (u.Name != "" ? u.Name : "unnamed listener");
                var where = u.Location != "" ? ", " + u.Location : "";
                var ext = u.Extension != "" ? ", using " + u.Extension : "";
                Say($"Channel {u.Channel + 1}: {who}{where}, {Fmt.KHz(u.FreqKHz)} {u.Mode.ToUpperInvariant()}{ext}, {u.Connected}.");
            }
        }

        bool watching;
        DateTime lastWatch;

        void WatchCommand()
        {
            watching = !watching;
            lastWatch = DateTime.MinValue;
            Say(watching ? "Signal watch on: the signal is spoken every 2 seconds. Ctrl+W stops." : "Signal watch off.");
        }

        // ---------- receiver settings ----------

        void AgcCommand()
        {
            conn.SetAgc(!conn.Agc);
            Say(conn.Agc ? "AGC on." : $"AGC off, manual gain {conn.ManualGain}.");
        }

        void GainCommand(string arg)
        {
            if (string.IsNullOrWhiteSpace(arg)) { Say(conn.Agc ? $"AGC is on. Manual gain is {conn.ManualGain} when AGC is off; type gain and a number from 0 to 120." : $"Manual gain {conn.ManualGain}."); return; }
            var v = Fmt.ParseNumber(arg);
            if (v == null) { Say("Gain is a number from 0 to 120."); return; }
            conn.SetGain((int)v.Value);
            Say($"AGC off, manual gain {conn.ManualGain}.");
        }

        // ---------- bookmarks and favourites ----------

        void AddBookmark(string name)
        {
            var band = Bands.At(conn.FreqKHz);
            var def = $"{Fmt.KHz(conn.FreqKHz)} {Modes.Name(conn.Mode)}";
            if (string.IsNullOrWhiteSpace(name))
            {
                name = AskDialog.Ask(this, "Add bookmark", $"Name for {def}:", band != null ? $"{band.Short} {Fmt.Num(conn.FreqKHz)}" : Fmt.Num(conn.FreqKHz));
                if (name == null) return;
            }
            settings.Bookmarks.Add(new Bookmark { Name = name, KHz = conn.FreqKHz, Mode = conn.Mode });
            settings.Bookmarks.Sort((a, b) => a.KHz.CompareTo(b.KHz));
            settings.Save();
            Say($"Bookmarked {name}, {def}.");
        }

        void OpenBookmarks()
        {
            using (var d = new BookmarkDialog(settings))
            {
                if (d.ShowDialog(this) != DialogResult.OK || d.Chosen == null) return;
                conn.SetMode(d.Chosen.Mode);
                TuneKHz(d.Chosen.KHz);
                Say($"{d.Chosen.Name}, {Modes.Name(conn.Mode)}.");
            }
        }

        void ToggleFavourite()
        {
            if (conn.Url == null) { NeedConn(); return; }
            if (settings.IsFavourite(conn.Url))
            {
                settings.Favourites.RemoveAll(f => Net.HostKey(f.Url) == Net.HostKey(conn.Url));
                Say("Removed this receiver from your favourites.");
            }
            else
            {
                settings.Favourites.Add(new Favourite { Url = conn.Url, Name = ReceiverName() });
                Say("Added this receiver to your favourites. Ctrl+Shift+O shows them.");
            }
            settings.Save();
        }

        void AnnounceCommand(string arg)
        {
            var v = (arg ?? "").ToLowerInvariant();
            if (v == "on" || v == "off") foreach (var k in settings.Announce.Keys.ToList()) settings.Announce[k] = v == "on";
            else if (settings.Announce.ContainsKey(v)) settings.Announce[v] = !settings.Announce[v];
            else if (v != "") { Say($"Unknown announcement. Choose from: {string.Join(", ", settings.Announce.Keys)}."); return; }
            settings.Save();
            Say("Announcements: " + string.Join(", ", settings.Announce.Select(kv => $"{kv.Key} {(kv.Value ? "on" : "off")}")) + ".");
        }

        // ---------- global shortcuts ----------

        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
        const int WM_HOTKEY = 0x0312;
        const int BringToFrontId = 999;
        readonly Dictionary<int, AppAction> hotkeys = new Dictionary<int, AppAction>();

        static (uint mods, uint vk) Split(Keys k)
        {
            uint mods = 0x4000;  // MOD_NOREPEAT
            if ((k & Keys.Control) != 0) mods |= 2;
            if ((k & Keys.Alt) != 0) mods |= 1;
            if ((k & Keys.Shift) != 0) mods |= 4;
            return (mods, (uint)(k & Keys.KeyCode));
        }

        List<string> RegisterHotkeys()
        {
            UnregisterHotkeys();
            var failed = new List<string>();
            int id = 1;
            foreach (var a in actions.Where(x => x.Global != Keys.None))
            {
                var (m, vk) = Split(a.Global);
                if (RegisterHotKey(Handle, id, m, vk)) hotkeys[id] = a; else failed.Add(KeyText(a.Global));
                id++;
            }
            var (bm, bvk) = Split(Keys.Control | Keys.Alt | Keys.F);
            if (RegisterHotKey(Handle, BringToFrontId, bm, bvk)) hotkeys[BringToFrontId] = null; else failed.Add("Ctrl+Alt+F");
            return failed;
        }

        void UnregisterHotkeys()
        {
            if (!IsHandleCreated) return;
            foreach (var id in hotkeys.Keys) UnregisterHotKey(Handle, id);
            hotkeys.Clear();
        }

        void ToggleGlobalHotkeys()
        {
            settings.GlobalHotkeys = !settings.GlobalHotkeys;
            settings.Save();
            if (settings.GlobalHotkeys)
            {
                var failed = RegisterHotkeys();
                Say("Global shortcuts on." + (failed.Count > 0 ? $" These are used by another program and won't work: {string.Join(", ", failed)}." : " Help, Keyboard shortcuts lists them."));
            }
            else { UnregisterHotkeys(); Say("Global shortcuts off."); }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY && hotkeys.TryGetValue(m.WParam.ToInt32(), out var act))
            {
                if (act == null)
                {
                    if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                    SetForegroundWindow(Handle);
                    Activate();
                    cmdBox.Focus();
                }
                else
                {
                    forceSpeech++;
                    try { RunCommandSafely(() => act.Run(new string[0])); }
                    finally { forceSpeech--; }
                }
                return;
            }
            base.WndProc(ref m);
        }
    }
}
