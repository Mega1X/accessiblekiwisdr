// The receiver list, gathered from every public KiwiSDR directory that can be
// read without a browser, merged so each receiver appears once.
//   rx.linkfanel.net     the map.kiwisdr.com data, made from kiwisdr.com/public every few minutes
//   receiverbook.de      receivers registered with Receiverbook
//   rx.skywavelinux.com  another copy of the kiwisdr.com list, plus hand-picked Web-888 receivers
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace KiwiAccessible
{
    class Receiver
    {
        public string Name = "", Url = "", Location = "", Antenna = "", Hardware = "", Software = "", Bands = "", Grid = "";
        public int Users = -1, Channels = -1;     // -1 = not known
        public int Snr = -1;                     // dB, all bands
        public int AppSlots = -1;                // connections allowed from programs other than the web page; -1 = not known
        public double? Lat, Lon;
        public bool Offline;
        public readonly List<string> Sources = new List<string>();

        public string Key => Net.HostKey(Url);
        string country;
        public string Country => country ?? (country = Countries.Of(this));
        public int Free => Users >= 0 && Channels > 0 ? Math.Max(0, Channels - Users) : -1;

        // Lowest and highest frequency in kHz, from "0-30000000" style bands.
        public (double lo, double hi)? Range
        {
            get
            {
                var m = Regex.Match(Bands ?? "", @"^\s*(\d+)\s*-\s*(\d+)");
                if (!m.Success) return null;
                return (double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) / 1000, double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) / 1000);
            }
        }
    }

    static class Net
    {
        public static string UserAgent = "KiwiSDR-Accessible";
        static HttpClient client;

        public static HttpClient Client
        {
            get
            {
                if (client == null)
                {
                    System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
                    client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
                    client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgent);
                }
                return client;
            }
        }

        public static async Task<string> GetText(string url)
        {
            var bytes = await Client.GetByteArrayAsync(url).ConfigureAwait(false);
            return Encoding.UTF8.GetString(bytes);
        }

        // "http://Host.example:8073/path" -> "host.example:8073". No port means 8073 for
        // a bare host, 80 or 443 for a URL with a scheme.
        public static string HostKey(string url)
        {
            var u = Normalize(url);
            if (u == null) return (url ?? "").ToLowerInvariant();
            return u.Host.ToLowerInvariant() + ":" + u.Port;
        }

        public static Uri Normalize(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var t = text.Trim();
            if (!Regex.IsMatch(t, @"^[a-z]+://", RegexOptions.IgnoreCase))
            {
                // host or host:port, KiwiSDRs use 8073 unless told otherwise
                if (!Regex.IsMatch(t, @"^[^/]+:\d+")) { var slash = t.IndexOf('/'); t = (slash >= 0 ? t.Substring(0, slash) : t) + ":8073"; }
                t = "http://" + t;
            }
            if (!Uri.TryCreate(t, UriKind.Absolute, out var u)) return null;
            if (u.Scheme != "http" && u.Scheme != "https" && u.Scheme != "ws" && u.Scheme != "wss") return null;
            if (string.IsNullOrEmpty(u.Host)) return null;
            return u;
        }

        // The address a person would type and the program saves: "http://host:port".
        public static string Canonical(string text)
        {
            var u = Normalize(text);
            if (u == null) return null;
            var scheme = u.Scheme == "https" || u.Scheme == "wss" ? "https" : "http";
            return $"{scheme}://{u.Host.ToLowerInvariant()}:{u.Port}";
        }

        // Receiver names are full of emoji, flags and invisible joiners that a
        // screen reader would read aloud one by one. Keep letters, digits and punctuation.
        public static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            // some lists escape their emoji twice, leaving "⛰" in the text
            s = Regex.Replace(s, @"\\u([0-9a-fA-F]{4})", m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());
            s = System.Net.WebUtility.HtmlDecode(s);
            // separators a screen reader would name ("bar", "bullet") become commas
            s = Regex.Replace(s, @"\s*[|•·●▪►》《»«¦]+\s*", ", ");
            s = Regex.Replace(s, "<[^>]*>", " ");
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsHighSurrogate(c) && i + 1 < s.Length) { i++; sb.Append(' '); continue; }   // emoji and flags
                if (char.IsSurrogate(c)) continue;
                var cat = CharUnicodeInfo.GetUnicodeCategory(c);
                if (cat == UnicodeCategory.OtherSymbol || cat == UnicodeCategory.Format || cat == UnicodeCategory.Control
                    || cat == UnicodeCategory.NonSpacingMark && c >= '︀' && c <= '️'
                    || cat == UnicodeCategory.PrivateUse) { sb.Append(' '); continue; }
                if (c >= '←' && c <= '⯿') { sb.Append(' '); continue; }   // arrows, boxes, dingbats
                sb.Append(c);
            }
            var r = Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
            r = Regex.Replace(r, @"\s+([,.;:!?)])", "$1");
            r = Regex.Replace(r, @"([(\[])\s+", "$1");
            r = Regex.Replace(r, @"(\(\s*\)|\[\s*\])", "");
            r = Regex.Replace(r, @"([,/\-])(\s*[,/\-])+", "$1");
            r = Regex.Replace(r, @"^\s*,|,\s*$", "");
            r = Regex.Replace(r, @"\s+", " ").Trim(' ', ',', '-', '/', '.');
            return r;
        }
    }

    static class ReceiverDirectory
    {
        public class Result
        {
            public List<Receiver> Receivers = new List<Receiver>();
            public List<string> Report = new List<string>();   // "linkfanel 839" or "receiverbook failed: ..."
            public DateTime Loaded = DateTime.Now;
        }

        static int Int(object v)
        {
            var n = Json.ToNum(v);
            return n.HasValue ? (int)n.Value : -1;
        }

        static (double?, double?) Gps(string s)
        {
            var m = Regex.Match(s ?? "", @"(-?\d+(?:\.\d+)?)\s*,\s*(-?\d+(?:\.\d+)?)");
            if (!m.Success) return (null, null);
            return (double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
        }

        // "rx8.wf3" -> 8 channels
        static int ChannelsFromMode(string mode)
        {
            var m = Regex.Match(mode ?? "", @"rx(\d+)");
            return m.Success ? int.Parse(m.Groups[1].Value) : -1;
        }

        // An entry in kiwisdr.com's own format (linkfanel, skywavelinux, and each receiver's /status page).
        public static Receiver FromKiwiCom(Dictionary<string, object> d)
        {
            var r = new Receiver
            {
                Name = Net.Clean(d.Str("name")),
                Url = d.Str("url"),
                Location = Net.Clean(d.Str("loc")),
                Antenna = Net.Clean(d.Str("antenna")),
                Hardware = Net.Clean(d.Str("sdr_hw")),
                Software = Net.Clean(d.Str("sw_version")).Replace("KiwiSDR_v", "KiwiSDR "),
                Bands = d.Str("bands"),
                Grid = d.Str("grid"),
                Users = Int(d.Get("users")),
                Offline = d.Str("offline") == "yes" || (d.Str("status") != "" && d.Str("status") != "active"),
            };
            r.AppSlots = d.Get("ext_api") != null ? Int(d.Get("ext_api")) : -1;
            r.Channels = ChannelsFromMode(d.Str("mode"));
            if (r.Channels < 0) { int um = Int(d.Get("users_max")); if (um > 0 && um <= 16) r.Channels = um; }
            var snr = d.Str("snr");
            if (snr != "") r.Snr = Int(snr.Split(',')[0]);
            (r.Lat, r.Lon) = Gps(d.Str("gps"));
            return r;
        }

        static List<Receiver> ParseKiwiCom(string text, string variable, string source, Func<Dictionary<string, object>, bool> keep = null)
        {
            var list = new List<Receiver>();
            if (!(JsData.ParseVariable(text, variable) is IList arr)) return list;
            foreach (var o in arr)
            {
                if (!(o is Dictionary<string, object> d)) continue;
                if (keep != null && !keep(d)) continue;
                var r = FromKiwiCom(d);
                if (Net.Normalize(r.Url) == null) continue;
                r.Sources.Add(source);
                list.Add(r);
            }
            return list;
        }

        static List<Receiver> ParseReceiverbook(string html)
        {
            var list = new List<Receiver>();
            if (!(JsData.ParseVariable(html, "var receivers") is IList sites)) return list;
            foreach (var so in sites)
            {
                if (!(so is Dictionary<string, object> site)) continue;
                double? lat = null, lon = null;
                if (site.Obj("location")?.Arr("coordinates") is IList c && c.Count >= 2) { lon = Json.ToNum(c[0]); lat = Json.ToNum(c[1]); }
                if (!(site.Arr("receivers") is IList rs)) continue;
                foreach (var ro in rs)
                {
                    if (!(ro is Dictionary<string, object> rd)) continue;
                    if (!string.Equals(rd.Str("type"), "KiwiSDR", StringComparison.OrdinalIgnoreCase)) continue;
                    var r = new Receiver
                    {
                        Name = Net.Clean(rd.Str("label")),
                        Url = rd.Str("url"),
                        Location = Net.Clean(site.Str("label")),
                        Software = rd.Str("version") != "" ? "KiwiSDR " + rd.Str("version") : "KiwiSDR",
                        Lat = lat, Lon = lon,
                    };
                    if (Net.Normalize(r.Url) == null) continue;
                    r.Sources.Add("Receiverbook");
                    list.Add(r);
                }
            }
            return list;
        }

        class Source
        {
            public string Name, Url;
            public Func<string, List<Receiver>> Parse;
        }

        static readonly Source[] Sources =
        {
            new Source { Name = "kiwisdr.com list (linkfanel)", Url = "http://rx.linkfanel.net/kiwisdr_com.js", Parse = t => ParseKiwiCom(t, "kiwisdr_com", "kiwisdr.com") },
            new Source { Name = "Receiverbook", Url = "https://www.receiverbook.de/map", Parse = ParseReceiverbook },
            new Source { Name = "kiwisdr.com list (skywavelinux copy)", Url = "http://rx.skywavelinux.com/kiwisdr_com.js", Parse = t => ParseKiwiCom(t, "kiwisdr_com", "skywavelinux") },
            new Source
            {
                Name = "Web-888 receivers (skywavelinux)", Url = "http://rx.skywavelinux.com/static_rx.js",
                Parse = t => ParseKiwiCom(t, "static_rx", "skywavelinux Web-888", d => Regex.IsMatch(d.Str("sw_version") + " " + d.Str("sdr_hw"), "web-?888|kiwi", RegexOptions.IgnoreCase)),
            },
        };

        public static async Task<Result> Load()
        {
            var tasks = Sources.Select(async s =>
            {
                try
                {
                    var text = await Net.GetText(s.Url).ConfigureAwait(false);
                    return (s, list: s.Parse(text), error: (string)null);
                }
                catch (Exception e)
                {
                    var msg = e is TaskCanceledException ? "timed out" : (e.InnerException ?? e).Message;
                    return (s, list: (List<Receiver>)null, error: msg);
                }
            }).ToList();
            var results = await Task.WhenAll(tasks).ConfigureAwait(false);

            var res = new Result();
            var byKey = new Dictionary<string, Receiver>();
            foreach (var (s, list, error) in results)
            {
                if (list == null) { res.Report.Add($"{s.Name}: could not be read ({error})"); continue; }
                int added = 0;
                foreach (var r in list)
                {
                    if (byKey.TryGetValue(r.Key, out var have)) { Merge(have, r); continue; }
                    byKey[r.Key] = r;
                    r.Url = Net.Canonical(r.Url) ?? r.Url;
                    added++;
                }
                res.Report.Add($"{s.Name}: {list.Count} receivers, {added} not in the lists before it");
            }
            if (byKey.Count == 0) throw new Exception(string.Join("; ", res.Report));
            res.Receivers = byKey.Values.ToList();
            return res;
        }

        // The first list a receiver came from wins; later ones only fill gaps.
        static void Merge(Receiver into, Receiver from)
        {
            foreach (var s in from.Sources) if (!into.Sources.Contains(s)) into.Sources.Add(s);
            if (into.Location == "") into.Location = from.Location;
            if (into.Antenna == "") into.Antenna = from.Antenna;
            if (into.Hardware == "") into.Hardware = from.Hardware;
            if (into.Bands == "") into.Bands = from.Bands;
            if (into.Grid == "") into.Grid = from.Grid;
            if (into.Users < 0) into.Users = from.Users;
            if (into.Channels < 0) into.Channels = from.Channels;
            if (into.Snr < 0) into.Snr = from.Snr;
            if (into.AppSlots < 0) into.AppSlots = from.AppSlots;
            if (into.Lat == null) { into.Lat = from.Lat; into.Lon = from.Lon; }
        }

        // ---------- searching and sorting ----------

        public static readonly string[] SortNames = { "Country", "Town", "Name", "Most free channels", "Best signal-to-noise", "Nearest to me" };
        public const int SortCountry = 0, SortTown = 1, SortName = 2, SortFree = 3, SortSnr = 4, SortNearest = 5;

        public static double DistanceKm(double lat1, double lon1, double lat2, double lon2)
        {
            double R = 6371, rad = Math.PI / 180;
            double dLat = (lat2 - lat1) * rad, dLon = (lon2 - lon1) * rad;
            double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(lat1 * rad) * Math.Cos(lat2 * rad) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
            return 2 * R * Math.Asin(Math.Min(1, Math.Sqrt(a)));
        }

        public static List<Receiver> Filter(IEnumerable<Receiver> all, string query, bool freeOnly, ICollection<string> favouritesOnly,
            int sort, double? myLat, double? myLon, double? coversKHz, ICollection<string> webOnly = null)
        {
            var words = (query ?? "").ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var q = all.Where(r =>
            {
                if (r.AppSlots == 0 || webOnly != null && webOnly.Contains(r.Key)) return false;   // the owner allows only the web page
                if (freeOnly && (r.Offline || r.Free == 0)) return false;
                if (favouritesOnly != null && !favouritesOnly.Contains(r.Key)) return false;
                if (coversKHz.HasValue && r.Range is var rg && rg.HasValue && (coversKHz < rg.Value.lo || coversKHz > rg.Value.hi)) return false;
                if (words.Length == 0) return true;
                var hay = (r.Name + " " + r.Location + " " + r.Country + " " + r.Antenna + " " + r.Url + " " + r.Grid + " " + r.Hardware).ToLowerInvariant();
                return words.All(w => hay.Contains(w));
            });
            var cmp = StringComparer.CurrentCultureIgnoreCase;
            switch (sort)
            {
                case SortName: q = q.OrderBy(r => r.Name, cmp); break;
                case SortFree: q = q.OrderByDescending(r => r.Free).ThenBy(r => r.Name, cmp); break;
                case SortSnr: q = q.OrderByDescending(r => r.Snr).ThenBy(r => r.Name, cmp); break;
                case SortNearest:
                    if (myLat.HasValue && myLon.HasValue)
                        q = q.OrderBy(r => r.Lat.HasValue && r.Lon.HasValue ? DistanceKm(myLat.Value, myLon.Value, r.Lat.Value, r.Lon.Value) : double.MaxValue);
                    break;
                case SortTown: q = q.OrderBy(r => r.Location == "" ? "￿" : r.Location, cmp).ThenBy(r => r.Name, cmp); break;
                default:   // country, then town, then name; unknown countries last
                    q = q.OrderBy(r => r.Country == Countries.Unknown ? 1 : 0).ThenBy(r => r.Country, cmp)
                         .ThenBy(r => r.Location == "" ? "￿" : r.Location, cmp).ThenBy(r => r.Name, cmp);
                    break;
            }
            return q.ToList();
        }

        // ---------- one receiver's own status page ----------

        // http://host:port/status gives "key=value" lines in kiwisdr.com's format.
        public static async Task<Receiver> GetStatus(string url)
        {
            var u = Net.Canonical(url);
            var text = await Net.GetText(u + "/status").ConfigureAwait(false);
            var d = new Dictionary<string, object>();
            foreach (var line in text.Split('\n'))
            {
                int eq = line.IndexOf('=');
                if (eq > 0) d[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
            if (d.Count == 0) throw new Exception("no status information");
            var r = FromKiwiCom(d);
            r.Url = u;
            return r;
        }

        // Maidenhead locator ("IO91wm") to latitude and longitude of the square's centre.
        public static (double lat, double lon)? FromGrid(string grid)
        {
            var g = (grid ?? "").Trim().ToUpperInvariant();
            if (!Regex.IsMatch(g, @"^[A-R]{2}\d{2}([A-X]{2})?$")) return null;
            double lon = (g[0] - 'A') * 20 - 180, lat = (g[1] - 'A') * 10 - 90;
            lon += (g[2] - '0') * 2; lat += (g[3] - '0');
            if (g.Length >= 6) { lon += (g[4] - 'A') * (2.0 / 24) + 1.0 / 24; lat += (g[5] - 'A') * (1.0 / 24) + 0.5 / 24; }
            else { lon += 1; lat += 0.5; }
            return (lat, lon);
        }
    }
}
