// Settings saved in %APPDATA%\KiwiSDR Accessible\settings.json
// (KIWI_SETTINGS_DIR overrides the folder, for tests).
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace KiwiAccessible
{
    class Bookmark
    {
        public string Name = "";
        public double KHz;
        public string Mode = "am";
    }

    class Favourite
    {
        public string Url = "";
        public string Name = "";
    }

    class Settings
    {
        public string LastUrl = "";
        public double FreqKHz = 9580;
        public string Mode = "am";
        public int? Lo, Hi;                 // passband, if changed from the mode's default
        public double StepKHz = 5;
        public int Volume = 80;
        public bool Agc = true;
        public int ManualGain = 50;
        public bool NoiseBlanker, NoiseReduction;
        public bool Compression = true;
        public Dictionary<string, bool> Announce = DefaultAnnounce();
        public bool SpeakInBackground = false;
        public bool GlobalHotkeys = false;
        public string MyLocation = "";      // grid locator or "lat, lon", for sorting receivers by distance
        public int ServerSort = 0;
        public bool FreeOnly = true;
        public string RecordFolder = "";
        public List<Bookmark> Bookmarks = new List<Bookmark>();
        public List<Favourite> Favourites = new List<Favourite>();
        public List<string> WebPageOnly = new List<string>();   // receivers that turned this program away (host:port)
        public string LoadProblem;          // not saved: why the settings file was not used

        public static Dictionary<string, bool> DefaultAnnounce() => new Dictionary<string, bool>
        {
            ["freq"] = true, ["band"] = true, ["conn"] = true, ["limit"] = true, ["overload"] = false,
        };

        public static string Folder => Environment.GetEnvironmentVariable("KIWI_SETTINGS_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KiwiSDR Accessible");
        public static string FilePath => Path.Combine(Folder, "settings.json");

        public string RecordingsFolder => RecordFolder != "" ? RecordFolder :
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "KiwiSDR recordings");

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                var j = Json.ParseObject(File.ReadAllText(FilePath));
                if (j == null) return s;
                s.LastUrl = j.Str("lastUrl");
                s.FreqKHz = j.Num("freqKHz") ?? s.FreqKHz;
                if (Modes.Find(j.Str("mode")) != null) s.Mode = j.Str("mode");
                if (j.Num("lo").HasValue && j.Num("hi").HasValue) { s.Lo = (int)j.Num("lo"); s.Hi = (int)j.Num("hi"); }
                s.StepKHz = j.Num("stepKHz") ?? s.StepKHz;
                if (j.Num("volume").HasValue) s.Volume = Math.Max(0, Math.Min(100, (int)j.Num("volume").Value));
                if (j.Get("agc") != null) s.Agc = j.Truthy("agc");
                s.ManualGain = (int)(j.Num("manualGain") ?? s.ManualGain);
                s.NoiseBlanker = j.Truthy("noiseBlanker");
                s.NoiseReduction = j.Truthy("noiseReduction");
                if (j.Get("compression") != null) s.Compression = j.Truthy("compression");
                if (j.Obj("announce") is Dictionary<string, object> a)
                    foreach (var k in s.Announce.Keys.ToList())
                        if (a.ContainsKey(k)) s.Announce[k] = Json.IsTruthy(a[k]);
                s.SpeakInBackground = j.Truthy("speakInBackground");
                s.GlobalHotkeys = j.Truthy("globalHotkeys");
                s.MyLocation = j.Str("myLocation");
                // "sortBy" holds the name; older versions saved only a position, before Country was added at the top
                int sortAt = Array.IndexOf(ReceiverDirectory.SortNames, j.Str("sortBy"));
                s.ServerSort = sortAt >= 0 ? sortAt : j.Num("serverSort") is double old && old >= 1 ? (int)old + 1 : 0;
                if (j.Get("freeOnly") != null) s.FreeOnly = j.Truthy("freeOnly");
                s.RecordFolder = j.Str("recordFolder");
                if (j.Arr("bookmarks") is IList bl)
                    foreach (var o in bl.OfType<Dictionary<string, object>>())
                        s.Bookmarks.Add(new Bookmark { Name = o.Str("name"), KHz = o.Num("kHz") ?? 0, Mode = Modes.Find(o.Str("mode")) != null ? o.Str("mode") : "am" });
                if (j.Arr("favourites") is IList fl)
                    foreach (var o in fl.OfType<Dictionary<string, object>>())
                        if (o.Str("url") != "") s.Favourites.Add(new Favourite { Url = o.Str("url"), Name = o.Str("name") });
                if (j.Arr("webPageOnly") is IList wl) foreach (var o in wl) if (o is string w && w != "") s.WebPageOnly.Add(w);
            }
            catch
            {
                // Unreadable settings: keep a copy so bookmarks and favourites aren't lost, then use defaults.
                try { File.Copy(FilePath, FilePath + ".unreadable", true); s.LoadProblem = $"The settings file could not be read, so defaults are in use. The old file was kept as {FilePath}.unreadable."; } catch { }
                s = new Settings { LoadProblem = s.LoadProblem };
            }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var o = new Dictionary<string, object>
                {
                    ["lastUrl"] = LastUrl, ["freqKHz"] = FreqKHz, ["mode"] = Mode, ["stepKHz"] = StepKHz, ["volume"] = Volume,
                    ["agc"] = Agc, ["manualGain"] = ManualGain, ["noiseBlanker"] = NoiseBlanker, ["noiseReduction"] = NoiseReduction,
                    ["compression"] = Compression, ["announce"] = Announce, ["speakInBackground"] = SpeakInBackground,
                    ["globalHotkeys"] = GlobalHotkeys, ["myLocation"] = MyLocation, ["sortBy"] = ReceiverDirectory.SortNames[Math.Max(0, Math.Min(ReceiverDirectory.SortNames.Length - 1, ServerSort))], ["freeOnly"] = FreeOnly,
                    ["recordFolder"] = RecordFolder,
                    ["bookmarks"] = Bookmarks.Select(b => new Dictionary<string, object> { ["name"] = b.Name, ["kHz"] = b.KHz, ["mode"] = b.Mode }).ToList(),
                    ["webPageOnly"] = WebPageOnly,
                    ["favourites"] = Favourites.Select(f => new Dictionary<string, object> { ["url"] = f.Url, ["name"] = f.Name }).ToList(),
                };
                if (Lo.HasValue && Hi.HasValue) { o["lo"] = Lo.Value; o["hi"] = Hi.Value; }
                File.WriteAllText(FilePath + ".tmp", Json.Serialize(o));
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(FilePath + ".tmp", FilePath);
            }
            catch { /* saving settings is best effort */ }
        }

        public bool IsFavourite(string url) => Favourites.Any(f => Net.HostKey(f.Url) == Net.HostKey(url));
    }
}
