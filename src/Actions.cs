// The action table. One entry per action: typed command names, menu item,
// shortcut keys and help text all come from here, so changing a command
// means editing one entry.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace KiwiAccessible
{
    class Choice
    {
        public string Label;
        public string[] Args;
        public bool Current;
    }

    class AppAction
    {
        public string Group;
        public string[] Keys = new string[0];            // typed command names
        public List<(string usage, string desc)> Help = new List<(string, string)>();
        public Action<string[]> Run;
        public string Label;                              // menu label; null = typed only
        public string Ask;                                // menu asks for a value with this prompt
        public Func<string> AskDefault;
        public Func<List<Choice>> Choices;               // menu shows a sub-menu of choices
        public Func<bool> Checked;                        // menu shows a tick
        public Keys Shortcut = System.Windows.Forms.Keys.None;
        public Keys Global = System.Windows.Forms.Keys.None;   // optional system-wide shortcut
        public Keys Also = System.Windows.Forms.Keys.None;     // an older shortcut that still works but isn't listed
        public bool Separator;                            // menu separator before this item
    }

    partial class MainForm
    {
        static readonly string[] Groups = { "File", "Tuning", "Mode", "Audio", "Information", "Receiver", "Announcements", "Help" };
        static readonly Dictionary<string, string> GroupMenuText = new Dictionary<string, string>
        {
            ["File"] = "&File", ["Tuning"] = "&Tuning", ["Mode"] = "&Mode", ["Audio"] = "&Audio", ["Information"] = "&Information",
            ["Receiver"] = "R&eceiver", ["Announcements"] = "Annou&ncements", ["Help"] = "&Help",
        };

        static readonly Dictionary<string, string> AnnNames = new Dictionary<string, string>
        {
            ["freq"] = "Frequency after tuning", ["band"] = "Band names when entering a band", ["conn"] = "Connection messages",
            ["limit"] = "Time limit warnings", ["overload"] = "Receiver overload",
        };

        List<AppAction> actions;
        Dictionary<string, bool> announceBeforeOff;
        readonly Dictionary<string, AppAction> byKey = new Dictionary<string, AppAction>();
        readonly Dictionary<Keys, AppAction> byShortcut = new Dictionary<Keys, AppAction>();

        void BuildActions()
        {
            var K = System.Windows.Forms.Keys.Control;
            var S = System.Windows.Forms.Keys.Shift;
            var Alt = System.Windows.Forms.Keys.Alt;
            actions = new List<AppAction>
            {
                // ----- File: receivers and the program -----
                new AppAction {
                    Group = "File", Keys = new[] { "rx", "receivers", "servers", "m" }, Label = "&Choose a receiver...", Shortcut = K | Keys.O,
                    Help = { ("rx", "open the receiver list. \"rx japan\" opens it already searched") },
                    Run = a => OpenReceivers(a),
                },
                new AppAction {
                    Group = "File", Keys = new[] { "favs", "favourites", "favorites" }, Label = "&Favourite receivers...", Shortcut = K | S | Keys.O,
                    Help = { ("favs", "the receiver list showing only your favourites") },
                    Run = a => OpenReceivers(a, favourites: true),
                },
                new AppAction {
                    Group = "File", Keys = new[] { "fav" }, Label = "This receiver is a f&avourite",
                    Checked = () => conn.Url != null && settings.IsFavourite(conn.Url),
                    Help = { ("fav", "add this receiver to your favourites, or remove it") },
                    Run = a => ToggleFavourite(),
                },
                new AppAction {
                    Group = "File", Keys = new[] { "connect", "go" }, Label = "Connect to an a&ddress...",
                    Ask = "Receiver address, for example myradio.example.com:8073:",
                    Help = { ("connect host:8073", "connect to a receiver by its address") },
                    Run = a => ConnectCommand(a),
                },
                new AppAction {
                    Group = "File", Keys = new[] { "location" }, Label = "Your &location, for sorting by distance...", Separator = true,
                    Ask = "Your grid locator (for example IO91wm) or latitude and longitude (for example 51.5, -0.1):", AskDefault = () => settings.MyLocation,
                    Help = { ("location IO91wm", "your location, so the receiver list can be sorted by distance") },
                    Run = a =>
                    {
                        if (a.Length == 0) { Say(settings.MyLocation == "" ? "No location set." : "Your location: " + settings.MyLocation + "."); return; }
                        settings.MyLocation = string.Join(" ", a); settings.Save(); Say("Location saved: " + settings.MyLocation + ".");
                    },
                },
                new AppAction {
                    Group = "File", Label = "Speak announcements when another program is in &front",
                    Checked = () => settings.SpeakInBackground,
                    Run = a => { settings.SpeakInBackground = !settings.SpeakInBackground; settings.Save(); Say($"Announcements in other programs {OnOff(settings.SpeakInBackground)}."); },
                },
                new AppAction {
                    Group = "File", Label = "&Global shortcuts, working in other programs", Checked = () => settings.GlobalHotkeys,
                    Run = a => ToggleGlobalHotkeys(),
                },
                new AppAction {
                    Group = "File", Keys = new[] { "q", "quit", "exit" }, Label = "E&xit", Shortcut = K | Keys.Q, Separator = true,
                    Help = { ("q", "exit") },
                    Run = a => Close(),
                },

                // ----- Tuning -----
                new AppAction {
                    Group = "Tuning", Keys = new[] { "f", "t", "tune", "freq" }, Label = "&Frequency...", Shortcut = K | Keys.F,
                    Ask = "Frequency in kHz (or MHz below 30, for example 9.58):", AskDefault = () => Fmt.Num(conn.FreqKHz),
                    Help = { ("9580", "type a number on its own to tune: 9580 is kHz, 9.58 (below 30) is MHz, 198k forces kHz"), ("f 9580", "the same") },
                    Run = a => TuneTo(string.Join("", a)),
                },
                new AppAction {
                    Group = "Tuning", Keys = new[] { "u", "up" }, Label = "Tune &up one step", Shortcut = Alt | Keys.PageUp, Also = K | Keys.Up, Global = K | Alt | Keys.PageUp, Separator = true,
                    Help = { ("u / d", "tune up / down one step. \"u 0.5\" moves 0.5 kHz") },
                    Run = a => TuneStep(+1, a.FirstOrDefault()),
                },
                new AppAction {
                    Group = "Tuning", Keys = new[] { "d", "down", "dn" }, Label = "Tune &down one step", Shortcut = Alt | Keys.PageDown, Also = K | Keys.Down, Global = K | Alt | Keys.PageDown,
                    Run = a => TuneStep(-1, a.FirstOrDefault()),
                },
                new AppAction { Group = "Tuning", Label = "Tune up a tenth of a step", Shortcut = Alt | S | Keys.PageUp, Also = K | S | Keys.Up, Run = a => TuneStep(+1, null, settings.StepKHz / 10) },
                new AppAction { Group = "Tuning", Label = "Tune down a tenth of a step", Shortcut = Alt | S | Keys.PageDown, Also = K | S | Keys.Down, Run = a => TuneStep(-1, null, settings.StepKHz / 10) },
                new AppAction {
                    Group = "Tuning", Keys = new[] { "step" }, Label = "Tuning &step",
                    Choices = () => Steps.Select(x => new Choice { Label = Fmt.Step(x), Args = new[] { x.ToString(CultureInfo.InvariantCulture) }, Current = Math.Abs(x - settings.StepKHz) < 1e-9 }).ToList(),
                    Help = { ("step 5", "set the tuning step in kHz: step 0.1, step 9") },
                    Run = a => StepCommand(a.FirstOrDefault()),
                },
                new AppAction {
                    Group = "Tuning", Keys = new[] { "band", "bands" }, Label = "&Band", Separator = true,
                    Choices = () => Bands.All.Select(b => new Choice { Label = b.Name, Args = new[] { b.Short }, Current = Bands.At(conn.FreqKHz) == b }).ToList(),
                    Help = { ("band 31m", "go to a band: band 49m, band 20m, band mw, band lw, band cb. 31m on its own also works"), ("band + / band -", "next / previous band") },
                    Run = a => BandCommand(string.Join(" ", a)),
                },
                new AppAction { Group = "Tuning", Label = "&Next band", Shortcut = K | Keys.PageUp, Run = a => NextBand(+1) },
                new AppAction { Group = "Tuning", Label = "&Previous band", Shortcut = K | Keys.PageDown, Run = a => NextBand(-1) },
                new AppAction {
                    Group = "Tuning", Keys = new[] { "bm" }, Label = "Bookmark this frequency...", Shortcut = K | Keys.D, Separator = true,
                    Help = { ("bm", "bookmark this frequency and mode. \"bm BBC\" names it straight away") },
                    Run = a => AddBookmark(string.Join(" ", a)),
                },
                new AppAction {
                    Group = "Tuning", Keys = new[] { "bms", "bookmarks" }, Label = "B&ookmarks...", Shortcut = K | Keys.B,
                    Help = { ("bms", "open your bookmarks; Enter tunes, Delete removes, F2 renames") },
                    Run = a => OpenBookmarks(),
                },

                // ----- Mode and filter -----
                new AppAction {
                    Group = "Mode", Keys = new[] { "mode" }, Label = "&Mode",
                    Choices = () => Modes.All.Select(m => new Choice { Label = m.Name, Args = new[] { m.Id }, Current = m.Id == conn.Mode }).ToList(),
                    Help = { ("am, usb, lsb, cw, sam, nbfm", "type a mode's name to switch to it. All modes: " + string.Join(", ", Modes.All.Select(m => m.Id))) },
                    Run = a => ModeCommand(a.FirstOrDefault()),
                },
                new AppAction { Group = "Mode", Label = "Ne&xt mode (AM, SAM, LSB, USB, CW, FM)", Shortcut = K | S | Keys.M, Run = a => NextMode() },
                new AppAction {
                    Group = "Mode", Keys = new[] { "w", "width", "filter" }, Label = "Filter &width", Separator = true,
                    Choices = () => WidthList(conn.Mode).Select(w => new Choice { Label = Fmt.Hz(w), Args = new[] { w.ToString() }, Current = w == conn.Hi - conn.Lo }).ToList(),
                    Help = { ("w 2400", "filter width in Hz, or kHz with k: w 2.4k. \"w+\" wider, \"w-\" narrower, \"w default\" the usual width") },
                    Run = a => WidthCommand(string.Join("", a)),
                },
                new AppAction { Group = "Mode", Label = "W&ider filter", Shortcut = K | Keys.OemPeriod, Run = a => WiderNarrower(+1) },
                new AppAction { Group = "Mode", Label = "&Narrower filter", Shortcut = K | Keys.Oemcomma, Run = a => WiderNarrower(-1) },
                new AppAction { Group = "Mode", Label = "&Usual filter for this mode", Run = a => WidthCommand("default") },

                // ----- Audio -----
                new AppAction {
                    Group = "Audio", Keys = new[] { "p", "play", "stop", "listen" }, Label = "&Play or stop", Shortcut = K | Keys.P, Global = K | Alt | Keys.P,
                    Checked = () => conn.Ready || connecting,
                    Help = { ("p", "start or stop listening. Stopping disconnects, so the channel is free for someone else") },
                    Run = a => PlayStop(),
                },
                new AppAction {
                    Group = "Audio", Keys = new[] { "vol", "v", "volume" }, Label = "&Volume...", Shortcut = K | S | Keys.V, Separator = true,
                    Ask = "Volume, 0 to 100:", AskDefault = () => settings.Volume.ToString(),
                    Help = { ("vol 70", "set the volume, 0 to 100. \"vol\" says it, \"vol+\" and \"vol-\" change it by 5") },
                    Run = a => VolumeCommand(a.FirstOrDefault()),
                },
                new AppAction { Group = "Audio", Keys = new[] { "+", "=" }, Label = "Volume up", Shortcut = K | Keys.Oemplus, Global = K | Alt | Keys.Home, Run = a => VolumeCommand("+") },
                new AppAction { Group = "Audio", Keys = new[] { "-" }, Label = "Volume down", Shortcut = K | Keys.OemMinus, Global = K | Alt | Keys.End, Run = a => VolumeCommand("-") },
                new AppAction {
                    Group = "Audio", Keys = new[] { "mute", "0" }, Label = "&Mute or unmute", Shortcut = K | Keys.M,
                    Help = { ("mute", "mute, or put the volume back") },
                    Run = a => Mute(),
                },
                new AppAction {
                    Group = "Audio", Keys = new[] { "level" }, Label = "Audio &level", Shortcut = K | Keys.L,
                    Help = { ("level", "say the loudest audio level since you last asked") },
                    Run = a => LevelCommand(),
                },
                new AppAction {
                    Group = "Audio", Keys = new[] { "rec", "record" }, Label = "&Record", Shortcut = K | Keys.R, Separator = true,
                    Checked = () => audio.Recording,
                    Help = { ("rec", "start or stop recording what you hear, as a WAV file in Music\\KiwiSDR recordings") },
                    Run = a => RecordCommand(),
                },
                new AppAction {
                    Group = "Audio", Keys = new[] { "recfolder" }, Label = "Open the recordings &folder",
                    Help = { ("recfolder", "open the recordings folder") },
                    Run = a =>
                    {
                        System.IO.Directory.CreateDirectory(settings.RecordingsFolder);
                        System.Diagnostics.Process.Start("explorer.exe", "\"" + settings.RecordingsFolder + "\"");
                    },
                },

                // ----- Information -----
                new AppAction {
                    Group = "Information", Keys = new[] { "s", "status" }, Label = "&Status", Shortcut = K | Keys.D1, Global = K | Alt | Keys.S,
                    Help = { ("s", "status: frequency, mode, signal, receiver, channels in use, time limit") },
                    Run = a => Say(StatusText()),
                },
                new AppAction {
                    Group = "Information", Keys = new[] { "sig", "signal" }, Label = "Si&gnal strength", Shortcut = K | Keys.D2, Global = K | Alt | Keys.G,
                    Help = { ("sig", "signal strength in S units and dBm") },
                    Run = a => SignalCommand(),
                },
                new AppAction {
                    Group = "Information", Keys = new[] { "info" }, Label = "&Receiver information...", Shortcut = K | Keys.D3,
                    Help = { ("info", "everything known about this receiver, in a window") },
                    Run = a => InfoCommand(),
                },
                new AppAction {
                    Group = "Information", Keys = new[] { "time" }, Label = "&Time limit", Shortcut = K | Keys.D4,
                    Help = { ("time", "how long you have been connected and any time limit") },
                    Run = a => { if (NeedConn()) Say(TimeText()); },
                },
                new AppAction {
                    Group = "Information", Keys = new[] { "users", "who" }, Label = "Other &listeners", Shortcut = K | Keys.D5,
                    Help = { ("users", "who else is listening, and where they are tuned") },
                    Run = a => UsersCommand(),
                },
                new AppAction {
                    Group = "Information", Keys = new[] { "watch" }, Label = "Signal &watch, every 2 seconds", Shortcut = K | Keys.W, Separator = true,
                    Checked = () => watching,
                    Help = { ("watch", "speak the signal every 2 seconds. \"watch\" again stops") },
                    Run = a => WatchCommand(),
                },

                // ----- Receiver settings -----
                new AppAction {
                    Group = "Receiver", Keys = new[] { "agc" }, Label = "&AGC", Shortcut = K | Keys.G, Checked = () => conn.Agc,
                    Help = { ("agc", "automatic gain control on or off") },
                    Run = a => AgcCommand(),
                },
                new AppAction {
                    Group = "Receiver", Keys = new[] { "gain" }, Label = "Manual &gain...", Shortcut = K | S | Keys.G,
                    Ask = "Manual gain, 0 to 120 (turns AGC off):", AskDefault = () => conn.ManualGain.ToString(),
                    Help = { ("gain 60", "turn AGC off and set the gain, 0 to 120") },
                    Run = a => GainCommand(a.FirstOrDefault()),
                },
                new AppAction {
                    Group = "Receiver", Keys = new[] { "nb" }, Label = "Noise &blanker", Shortcut = K | S | Keys.B, Separator = true, Checked = () => conn.NoiseBlanker,
                    Help = { ("nb / nr", "noise blanker / noise reduction on or off") },
                    Run = a => { conn.SetNoiseBlanker(!conn.NoiseBlanker); Say($"Noise blanker {OnOff(conn.NoiseBlanker)}."); },
                },
                new AppAction {
                    Group = "Receiver", Keys = new[] { "nr" }, Label = "Noise &reduction", Shortcut = K | S | Keys.N, Checked = () => conn.NoiseReduction,
                    Run = a => { conn.SetNoiseReduction(!conn.NoiseReduction); Say($"Noise reduction {OnOff(conn.NoiseReduction)}."); },
                },
                new AppAction {
                    Group = "Receiver", Keys = new[] { "comp" }, Label = "&Compressed audio (uses less data)", Checked = () => conn.Compression,
                    Help = { ("comp", "compressed audio on or off. Off sounds slightly better and uses four times the data") },
                    Run = a => { conn.SetCompression(!conn.Compression); Say($"Compressed audio {OnOff(conn.Compression)}."); },
                },
                new AppAction {
                    Group = "Receiver", Keys = new[] { "here", "k" }, Label = "I'm &still listening (resets the inactivity timer)", Shortcut = K | Keys.K, Global = K | Alt | Keys.K, Separator = true,
                    Help = { ("here", "tell the receiver you are still listening, when it warns about inactivity") },
                    Run = a => StillHere(),
                },

                // ----- Announcements -----
                new AppAction {
                    Group = "Announcements", Keys = new[] { "announce", "ann" },
                    Help = { ("announce", "say which announcements are on"), ("announce off", "turn all off. \"announce on\" turns all on"), ("announce band", "turn one on or off: " + string.Join(", ", Settings.DefaultAnnounce().Keys)) },
                    Run = a => AnnounceCommand(a.FirstOrDefault()),
                },
            };

            foreach (var k in AnnNames.Keys)
            {
                var key = k;
                actions.Add(new AppAction
                {
                    Group = "Announcements", Label = AnnNames[key], Checked = () => Ann(key),
                    Run = a => { settings.Announce[key] = !Ann(key); settings.Save(); Say($"{AnnNames[key]} {OnOff(settings.Announce[key])}."); },
                });
            }
            actions.Add(new AppAction { Group = "Announcements", Label = "Turn all announcements o&n", Separator = true, Run = a => AnnounceCommand("on") });
            actions.Add(new AppAction { Group = "Announcements", Label = "Turn all announcements o&ff", Run = a => AnnounceCommand("off") });
            actions.Add(new AppAction
            {
                Group = "Announcements", Label = "Switch all announcements off or back on", Shortcut = K | S | Keys.A,
                Run = a =>
                {
                    if (settings.Announce.Values.Any(v => v))
                    {
                        announceBeforeOff = new Dictionary<string, bool>(settings.Announce);
                        AnnounceCommand("off");
                    }
                    else if (announceBeforeOff != null)
                    {
                        foreach (var kv in announceBeforeOff) settings.Announce[kv.Key] = kv.Value;
                        announceBeforeOff = null;
                        AnnounceCommand(null);
                    }
                    else AnnounceCommand("on");
                },
            });

            // ----- Help -----
            actions.Add(new AppAction
            {
                Group = "Help", Keys = new[] { "h", "help", "?" }, Label = "&Typed commands", Shortcut = Keys.F1,
                Help = { ("h / help", "this list of commands") },
                Run = a => ShowCommandHelp(),
            });
            actions.Add(new AppAction { Group = "Help", Label = "&Keyboard shortcuts", Run = a => ShowShortcutHelp() });
            actions.Add(new AppAction
            {
                Group = "Help", Keys = new[] { "menu" },
                Help = { ("menu", "go to the menu bar (Alt or F10 also does)") },
                Run = a => BeginInvoke(new Action(() => SendKeys.Send("{F10}"))),
            });
            actions.Add(new AppAction { Group = "Help", Label = "&About KiwiSDR Accessible", Separator = true, Run = a => ShowAbout() });

            foreach (var act in actions)
            {
                foreach (var k in act.Keys) byKey[k] = act;
                if (act.Shortcut != System.Windows.Forms.Keys.None) byShortcut[act.Shortcut] = act;
                if (act.Also != System.Windows.Forms.Keys.None) byShortcut[act.Also] = act;
            }
        }

        // Run an action as the menu does: ask for a value first if needed.
        void Invoke(AppAction act)
        {
            RunCommandSafely(() =>
            {
                if (act.Ask != null)
                {
                    var v = AskDialog.Ask(this, Ui.Plain(act.Label).TrimEnd('.'), act.Ask, act.AskDefault?.Invoke() ?? "");
                    if (v != null) act.Run(new[] { v });
                    return;
                }
                act.Run(new string[0]);
            });
        }

        void Act(string key, params string[] args) => byKey[key].Run(args);

        // ---------- typed commands ----------

        static readonly Regex Joined = new Regex(@"^([a-z]+)([+\-]$|[+\-]?\d.*$)", RegexOptions.IgnoreCase);

        void RunLine(string line)
        {
            var parts = Regex.Split(line.Trim(), @"\s+").ToList();
            var first = parts[0].ToLowerInvariant();

            // "31m", "49m": a band. A number on its own tunes, except 0, which mutes.
            if (Regex.IsMatch(first, @"^\d+m$") && parts.Count == 1 && Bands.Find(first) is Band band && band.Short == first) { GoToBand(band); return; }
            if (first != "0" && Regex.IsMatch(first, @"^[\d.]") && Fmt.ParseFreq(string.Join("", parts)) is double k) { TuneKHz(k); return; }

            // A value can follow the command with no space when it starts with
            // a digit, + or -: "v70", "f9580", "w2400", "vol+", "u0.5".
            var m = Joined.Match(parts[0]);
            if (m.Success && !byKey.ContainsKey(first)) { parts.RemoveAt(0); parts.Insert(0, m.Groups[2].Value); parts.Insert(0, m.Groups[1].Value); }
            var cmd = parts[0].ToLowerInvariant();
            var args = parts.Skip(1).ToArray();

            if (Modes.Find(cmd) != null && args.Length == 0) { SetMode(cmd); return; }
            if (Modes.Find(cmd) != null && args.Length > 0 && Fmt.ParseFreq(string.Join("", args)) is double f2) { conn.SetMode(cmd); TuneKHz(f2); return; }
            if (!byKey.TryGetValue(cmd, out var act)) { Say($"Unknown command \"{cmd}\". Type h for help, or press Alt for the menus."); return; }
            act.Run(args);
        }

        string HelpText()
        {
            var sb = new StringBuilder();
            sb.AppendLine("Type a command in the Command box and press Enter. Enter on an empty box repeats the last command; Up and Down go through earlier commands.");
            sb.AppendLine("A number can follow a command with or without a space: \"v70\" and \"v 70\" both work.");
            sb.AppendLine("A mode name with a frequency switches both: \"usb 14200\", \"am 9.58\".");
            sb.AppendLine("Every action is also in the menus (press Alt), most with a shortcut key. Help, Keyboard shortcuts lists them.");
            foreach (var g in Groups)
            {
                var lines = actions.Where(a => a.Group == g).SelectMany(a => a.Help).ToList();
                if (lines.Count == 0) continue;
                sb.AppendLine();
                sb.AppendLine(g == "File" ? "Receivers and the program" : g == "Receiver" ? "Receiver settings" : g == "Mode" ? "Mode and filter" : g);
                foreach (var (usage, desc) in lines) sb.AppendLine("  " + usage.PadRight(16) + desc);
            }
            sb.AppendLine();
            sb.AppendLine("Starting options: KiwiAccessible.exe --url <address> --freq <kHz> --mode <mode> --no-resume --quiet --debug --help");
            sb.AppendLine("Settings are saved in " + Settings.FilePath);
            return sb.ToString();
        }

        void ShowCommandHelp() => TextDialog.Show(this, "Typed commands", HelpText());

        void ShowShortcutHelp()
        {
            var sb = new StringBuilder();
            sb.AppendLine("Shortcut keys in the main window:");
            foreach (var g in Groups)
            {
                var list = actions.Where(a => a.Group == g && a.Shortcut != System.Windows.Forms.Keys.None).ToList();
                if (list.Count == 0) continue;
                sb.AppendLine();
                sb.AppendLine(g);
                foreach (var a in list) sb.AppendLine($"  {KeyText(a.Shortcut)}: {Ui.Plain(a.Label).TrimEnd('.')}");
            }
            sb.AppendLine();
            sb.AppendLine("Moving around the window: Tab and Shift+Tab. Alt with an underlined letter jumps to a control:");
            sb.AppendLine("  Alt+C command, Alt+V volume, Alt+P play or stop, Alt+O mode, Alt+W filter width, Alt+S tuning step,");
            sb.AppendLine("  Alt+B band, Alt+G AGC, Alt+L noise blanker, Alt+R noise reduction, Alt+Y history.");
            sb.AppendLine();
            sb.AppendLine("In the receiver list: type to search, Down arrow moves to the list, Enter connects,");
            sb.AppendLine("  Space shows details, Ctrl+F adds or removes a favourite.");
            sb.AppendLine("In the bookmarks: Enter tunes, Delete removes, F2 renames.");
            sb.AppendLine();
            sb.AppendLine("Global shortcuts, when turned on in the File menu, work while you are in other programs:");
            foreach (var a in actions.Where(a => a.Global != System.Windows.Forms.Keys.None)) sb.AppendLine($"  {KeyText(a.Global)}: {Ui.Plain(a.Label).TrimEnd('.')}");
            sb.AppendLine("  Ctrl+Alt+F: bring this window to the front.");
            TextDialog.Show(this, "Keyboard shortcuts", sb.ToString());
        }

        void ShowAbout()
        {
            TextDialog.Show(this, "About KiwiSDR Accessible",
                "KiwiSDR Accessible " + Version + "\n\n" +
                "A screen-reader friendly client for KiwiSDR receivers.\n\n" +
                "The receiver protocol follows kiwiclient (https://github.com/jks-prv/kiwiclient) and the KiwiSDR software by John Seamons. " +
                "Receiver lists come from kiwisdr.com (through rx.linkfanel.net), receiverbook.de and rx.skywavelinux.com.\n\n" +
                "Free software under the GNU General Public License, version 3.\n\n" +
                "Speech: " + Speech.Engine() + ". NVDA is reached through the NVDA Controller Client by NV Access (LGPL 2.1). " +
                "Audio output uses NAudio (MIT licence).");
        }

        public static string KeyText(Keys k)
        {
            var parts = new List<string>();
            if ((k & System.Windows.Forms.Keys.Control) != 0) parts.Add("Ctrl");
            if ((k & System.Windows.Forms.Keys.Alt) != 0) parts.Add("Alt");
            if ((k & System.Windows.Forms.Keys.Shift) != 0) parts.Add("Shift");
            var key = k & System.Windows.Forms.Keys.KeyCode;
            string name;
            switch (key)
            {
                case Keys.Oemplus: name = "Plus"; break;
                case Keys.OemMinus: name = "Minus"; break;
                case Keys.OemPeriod: name = "Period"; break;
                case Keys.Oemcomma: name = "Comma"; break;
                case Keys.PageUp: name = "Page Up"; break;
                case Keys.PageDown: name = "Page Down"; break;
                default:
                    name = key >= Keys.D0 && key <= Keys.D9 ? ((int)(key - Keys.D0)).ToString() : key.ToString();
                    break;
            }
            parts.Add(name);
            return string.Join("+", parts);
        }

        // ---------- the menu bar ----------

        void BuildMenu()
        {
            var bar = new MainMenu();
            foreach (var g in Groups)
            {
                var top = new MenuItem(GroupMenuText[g]);
                bool first = true;
                foreach (var act in actions.Where(a => a.Group == g && a.Label != null))
                {
                    if (act.Separator && !first) top.MenuItems.Add("-");
                    first = false;
                    var item = new MenuItem(MenuText(act)) { Tag = act };
                    if (act.Choices != null)
                    {
                        item.MenuItems.Add(new MenuItem("(none)"));
                        item.Popup += (s, e) => FillChoices(item, act);
                    }
                    else item.Click += (s, e) => Invoke(act);
                    top.MenuItems.Add(item);
                }
                top.Popup += (s, e) =>
                {
                    foreach (MenuItem mi in top.MenuItems)
                        if (mi.Tag is AppAction a && a.Checked != null) mi.Checked = a.Checked();
                };
                bar.MenuItems.Add(top);
            }
            Menu = bar;
        }

        static string MenuText(AppAction a) =>
            a.Label + (a.Shortcut != System.Windows.Forms.Keys.None ? "\t" + KeyText(a.Shortcut) : "");

        void FillChoices(MenuItem parent, AppAction act)
        {
            parent.MenuItems.Clear();
            var choices = act.Choices();
            if (choices.Count == 0) { parent.MenuItems.Add(new MenuItem("Nothing to choose") { Enabled = false }); return; }
            foreach (var c in choices)
            {
                var ch = c;
                var mi = new MenuItem(ch.Label.Replace("&", "&&")) { RadioCheck = true, Checked = ch.Current };
                mi.Click += (s, e) => RunCommandSafely(() => act.Run(ch.Args));
                parent.MenuItems.Add(mi);
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // On a combo box, Alt+Up and Alt+Down open and close its list, as everywhere in Windows.
            var key = keyData & System.Windows.Forms.Keys.KeyCode;
            if ((keyData & System.Windows.Forms.Keys.Modifiers) == System.Windows.Forms.Keys.Alt && (key == System.Windows.Forms.Keys.Up || key == System.Windows.Forms.Keys.Down) && ActiveControl is ComboBox)
                return base.ProcessCmdKey(ref msg, keyData);
            if (byShortcut.TryGetValue(keyData, out var act)) { Invoke(act); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }
}
