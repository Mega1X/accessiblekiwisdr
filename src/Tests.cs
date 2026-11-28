// Self-tests, run with KiwiAccessible.exe --selftest <mode> <output file> ...
//   directory                     load every receiver directory and write a summary
//   adpcm                         check the ADPCM decoder against known values
//   script <wait ms> <commands>   start the program, type commands separated by ";"
//                                 ("@3000" waits, "key:Ctrl+Up" presses a shortcut,
//                                 "menu:Label=Choice" picks from a menu, "fields" logs the window)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace KiwiAccessible
{
    static class Tests
    {
        public static int Run(string[] args)
        {
            var mode = args.Length > 1 ? args[1] : "";
            var outFile = args.Length > 2 ? args[2] : "selftest.txt";
            try
            {
                switch (mode)
                {
                    case "directory": File.WriteAllText(outFile, DirectoryTest(), new UTF8Encoding(false)); return 0;
                    case "script": return Script(outFile, args.Skip(3).ToArray());
                    case "parse": File.WriteAllText(outFile, ParseTest(), new UTF8Encoding(false)); return 0;
                    default: File.WriteAllText(outFile, "unknown mode " + mode); return 2;
                }
            }
            catch (Exception e)
            {
                File.WriteAllText(outFile, "FAILED: " + e);
                return 1;
            }
        }

        static string DirectoryTest()
        {
            Net.UserAgent = MainForm.UserAgent;
            var res = ReceiverDirectory.Load().GetAwaiter().GetResult();
            var sb = new StringBuilder();
            foreach (var r in res.Report) sb.AppendLine(r);
            sb.AppendLine($"total {res.Receivers.Count}");
            sb.AppendLine($"with free channel {res.Receivers.Count(r => r.Free > 0)}, unknown users {res.Receivers.Count(r => r.Free < 0)}");
            sb.AppendLine($"listed by 2 or more {res.Receivers.Count(r => r.Sources.Count > 1)}");
            var list = ReceiverDirectory.Filter(res.Receivers, "", true, null, 2, null, null, 9580);
            sb.AppendLine("first 15, most free, covering 9580:");
            foreach (var r in list.Take(15)) sb.AppendLine("  " + ReceiverDialog.Describe(r, (51.5, -0.1), false) + "  [" + r.Url + "]");
            sb.AppendLine("names with odd characters left after cleaning:");
            foreach (var r in res.Receivers.Where(r => r.Name.Any(c => c > 0x2000 && !char.IsLetter(c))).Take(10)) sb.AppendLine("  " + r.Name);
            return sb.ToString();
        }

        static string ParseTest()
        {
            var sb = new StringBuilder();
            foreach (var t in new[] { "9580", "9.58", "9,580", "198k", "198", "29.9", "30", "7074.5", "14.2m", "15000hz", "1,602", "6,07", "abc", "31m" })
                sb.AppendLine($"{t} -> {Fmt.ParseFreq(t)?.ToString() ?? "null"}");
            foreach (var d in new[] { -127.0, -121, -110, -100, -85, -73, -60, -33 })
                sb.AppendLine($"{d} dBm -> {Fmt.Signal(d)}");
            foreach (var n in new[] { "0-30 MHz SDR ⁣ \U0001F4E1 GPS ⁣ ⏳\U0001F6AB Limits", "[DL0073SWL] \U0001F1E9\U0001F1EA Berlin", "Kiwi &amp; <b>Test</b>", "Zürich – Ñandú (Ost)" })
                sb.AppendLine($"clean: {Net.Clean(n)}");
            foreach (var u in new[] { "kiwi.example.com", "kiwi.example.com:8074", "http://Kiwi.Example.com:8073/", "https://x.proxy.kiwisdr.com/", "host/path" })
                sb.AppendLine($"url: {u} -> {Net.Canonical(u)} key {Net.HostKey(u)}");
            foreach (var g in new[] { "IO91wm", "FN31", "zz" })
                sb.AppendLine($"grid {g} -> {ReceiverDirectory.FromGrid(g)}");
            foreach (var f in new[] { 153.0, 6000, 9580, 10000, 14200, 27000, 5000 })
                sb.AppendLine($"band at {f}: {Bands.At(f)?.Name}; next {Bands.Next(f, 1)?.Name}; prev {Bands.Next(f, -1)?.Name}");
            var js = JsData.Parse("{a: 1, 'b': [1,2,], \"c\": {d: 'x\\'y'}, // comment\n e: true, }") as Dictionary<string, object>;
            sb.AppendLine("js: " + Json.Serialize(js));
            return sb.ToString();
        }

        static int Script(string outFile, string[] rest)
        {
            int wait = int.Parse(rest[0]);
            var steps = string.Join(" ", rest.Skip(1)).Split(';').Select(x => x.Trim()).Where(x => x != "").ToList();
            var log = new StringBuilder();
            Speech.Muted = Environment.GetEnvironmentVariable("KIWI_SPEAK") != "1";
            MainForm.TestLog = s => { lock (log) log.AppendLine(DateTime.Now.ToString("HH:mm:ss.f") + " " + s); };
            Application.EnableVisualStyles();
            Net.UserAgent = MainForm.UserAgent;
            var opts = StartOptions.Parse(Environment.GetEnvironmentVariable("KIWI_ARGS")?.Split(' ') ?? new string[0]);
            var form = new MainForm(opts, Settings.Load());
            var queue = new Queue<string>(steps);
            var t = new Timer { Interval = wait };
            t.Tick += (s, e) =>
            {
                t.Interval = 1500;
                if (queue.Count == 0) { t.Stop(); form.Close(); return; }
                var step = queue.Dequeue();
                if (step.StartsWith("@")) { t.Interval = int.Parse(step.Substring(1)); return; }
                MainForm.TestLog("> " + step);
                form.TestCommand(step);
            };
            form.Shown += (s, e) => t.Start();
            Application.Run(form);
            File.WriteAllText(outFile, log.ToString(), new UTF8Encoding(false));
            return 0;
        }
    }

    partial class MainForm
    {
        public static Action<string> TestLog;

        public void TestCommand(string step)
        {
            if (step.StartsWith("key:"))
            {
                var name = step.Substring(4);
                var act = actions.FirstOrDefault(a => a.Shortcut != Keys.None && KeyText(a.Shortcut).Equals(name, StringComparison.OrdinalIgnoreCase));
                if (act == null) { TestLog("no shortcut " + name); return; }
                if (act.Ask != null) { TestLog("(asks for a value)"); return; }
                Invoke(act);
                return;
            }
            if (step.StartsWith("menu:"))
            {
                var spec = step.Substring(5).Split('=');
                var act = actions.FirstOrDefault(a => a.Label != null && Ui.Plain(a.Label).StartsWith(spec[0], StringComparison.OrdinalIgnoreCase));
                if (act == null) { TestLog("no menu item " + spec[0]); return; }
                if (act.Choices != null && spec.Length > 1)
                {
                    var choices = act.Choices();
                    var c = choices.FirstOrDefault(x => x.Label.StartsWith(spec[1], StringComparison.OrdinalIgnoreCase));
                    TestLog("choices: " + string.Join(", ", choices.Select(x => x.Label + (x.Current ? "*" : ""))));
                    if (c != null) RunCommandSafely(() => act.Run(c.Args));
                    return;
                }
                Invoke(act);
                return;
            }
            if (step == "fields")
            {
                RefreshFields();
                foreach (var b in new[] { freqBox, sigBox, rxBox, statusBox })
                    TestLog($"[{b.AccessibleName}] {b.Text}");
                TestLog($"[Volume] {volume.Value}  [Play] {playButton.Text}  [Mode] {modeBox.Text}  [Width] {widthBox.Text} ({widthBox.Items.Count})  [Step] {stepBox.Text}  [Band] {bandBox.Text}  [AGC] {agcCheck.Checked}  [NB] {nbCheck.Checked}  [NR] {nrCheck.Checked}");
                TestLog($"[Audio] buffer {audio.BufferedSeconds:0.00} s, peak {audio.TakePeak():0.000}, rate {conn.SampleRate}, channel {conn.Channel}, users {conn.Users.Count}");
                TestLog("[Speech] " + Speech.Engine());
                return;
            }
            cmdBox.Text = step;
            CmdKeyDown(cmdBox, new KeyEventArgs(Keys.Enter));
        }
    }
}
