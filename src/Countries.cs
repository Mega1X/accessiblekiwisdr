using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace KiwiAccessible
{
    // Works out which country a receiver is in. The owner's location text is read first, since it says what the owner
    // meant; if it names no country, the receiver's coordinates are looked up in built-in country borders
    // (Natural Earth 1:50m, public domain, stored in hundredths of a degree).
    static class Countries
    {
        public const string Unknown = "Unknown";

        class Country
        {
            public string Name, Iso;
            public List<short[]> Rings = new List<short[]>();   // x0,y0,x1,y1,... absolute, hundredths of a degree
            public short MinX = short.MaxValue, MinY = short.MaxValue, MaxX = short.MinValue, MaxY = short.MinValue;
        }

        // "names" are the English names and common short forms; "weak" are other spellings and languages
        // ("Island" is Iceland in German, "Maurice" is Mauritius in French), which the coordinates overrule.
        static readonly Lazy<(List<Country> list, Dictionary<string, string> names, Dictionary<string, string> weak)> data =
            new Lazy<(List<Country>, Dictionary<string, string>, Dictionary<string, string>)>(Load);

        static (List<Country>, Dictionary<string, string>, Dictionary<string, string>) Load()
        {
            var list = new List<Country>();
            var names = new Dictionary<string, string>();
            var weak = new Dictionary<string, string>();
            try
            {
                using (var raw = Assembly.GetExecutingAssembly().GetManifestResourceStream("data.countries.bin.gz"))
                using (var gz = new GZipStream(raw, CompressionMode.Decompress))
                using (var br = new BinaryReader(gz, Encoding.UTF8))
                {
                    string Str() { int n = br.ReadInt16(); return Encoding.UTF8.GetString(br.ReadBytes(n)); }
                    int count = br.ReadInt32();
                    for (int i = 0; i < count; i++)
                    {
                        var c = new Country { Name = Str(), Iso = Str() };
                        var aliases = Str();
                        names[Key(c.Name)] = c.Name;
                        foreach (var a in aliases.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            var k = Key(a);
                            if (k.Length >= 4 && !weak.ContainsKey(k)) weak[k] = c.Name;
                        }
                        int rings = br.ReadInt32();
                        for (int r = 0; r < rings; r++)
                        {
                            int n = br.ReadInt32();
                            var pts = new short[n * 2];
                            int x = 0, y = 0;
                            for (int p = 0; p < n; p++)
                            {
                                x += br.ReadInt16(); y += br.ReadInt16();
                                pts[p * 2] = (short)x; pts[p * 2 + 1] = (short)y;
                                if (x < c.MinX) c.MinX = (short)x; if (x > c.MaxX) c.MaxX = (short)x;
                                if (y < c.MinY) c.MinY = (short)y; if (y > c.MaxY) c.MaxY = (short)y;
                            }
                            c.Rings.Add(pts);
                        }
                        list.Add(c);
                    }
                }
            }
            catch { }
            foreach (var kv in Extra) names[Key(kv.Key)] = kv.Value;
            names.Remove("georgia");   // usually the US state; the coordinates decide
            weak["holland"] = "Netherlands"; weak["america"] = "United States";
            weak["georgia"] = "Georgia";
            foreach (var k in names.Keys) weak.Remove(k);
            return (list, names, weak);
        }

        // Names and short forms owners use that the border data doesn't list.
        static readonly Dictionary<string, string> Extra = new Dictionary<string, string>
        {
            ["UK"] = "United Kingdom", ["U.K."] = "United Kingdom", ["GB"] = "United Kingdom", ["Great Britain"] = "United Kingdom",
            ["Britain"] = "United Kingdom", ["England"] = "United Kingdom", ["Scotland"] = "United Kingdom", ["Wales"] = "United Kingdom",
            ["Northern Ireland"] = "United Kingdom", ["Cymru"] = "United Kingdom",
            ["USA"] = "United States", ["U.S.A."] = "United States", ["US"] = "United States", ["U.S."] = "United States",
            ["United States"] = "United States", ["United States of America"] = "United States",
            ["NZ"] = "New Zealand", ["Aotearoa"] = "New Zealand", ["The Netherlands"] = "Netherlands",
            ["Nederland"] = "Netherlands", ["Deutschland"] = "Germany", ["BRD"] = "Germany",
            ["Österreich"] = "Austria", ["Schweiz"] = "Switzerland", ["Suisse"] = "Switzerland", ["Svizzera"] = "Switzerland",
            ["España"] = "Spain", ["Italia"] = "Italy", ["Sverige"] = "Sweden", ["Norge"] = "Norway", ["Danmark"] = "Denmark",
            ["Suomi"] = "Finland", ["Polska"] = "Poland", ["Česko"] = "Czech Republic", ["Czechia"] = "Czech Republic",
            ["Magyarország"] = "Hungary", ["Hrvatska"] = "Croatia", ["Slovensko"] = "Slovakia", ["Slovenija"] = "Slovenia",
            ["Eesti"] = "Estonia", ["Latvija"] = "Latvia", ["Lietuva"] = "Lithuania", ["Éire"] = "Ireland",
            ["Eire"] = "Ireland", ["Republic of Ireland"] = "Ireland", ["Belgique"] = "Belgium", ["België"] = "Belgium",
            ["Россия"] = "Russia", ["Russian Federation"] = "Russia", ["Україна"] = "Ukraine", ["Korea"] = "South Korea",
            ["Republic of Korea"] = "South Korea", ["Nippon"] = "Japan", ["Nihon"] = "Japan", ["UAE"] = "United Arab Emirates",
            ["Brasil"] = "Brazil", ["México"] = "Mexico", ["Türkiye"] = "Turkey", ["Turkiye"] = "Turkey", ["Hellas"] = "Greece",
            ["Ελλάδα"] = "Greece", ["România"] = "Romania", ["Srbija"] = "Serbia", ["Portugal"] = "Portugal",
            ["Tasmania"] = "Australia", ["Canary Islands"] = "Spain", ["Islas Canarias"] = "Spain", ["Madeira"] = "Portugal",
            ["Azores"] = "Portugal", ["Açores"] = "Portugal", ["Hawaii"] = "United States", ["Alaska"] = "United States",
            ["Sicily"] = "Italy", ["Sicilia"] = "Italy", ["Sardinia"] = "Italy", ["Sardegna"] = "Italy", ["Corsica"] = "France",
            ["Corse"] = "France", ["Crete"] = "Greece", ["Shetland"] = "United Kingdom", ["Orkney"] = "United Kingdom",
        };

        // Regions that name a country only when the coordinates can't (some, like Georgia, are also countries).
        static readonly Dictionary<string, string> Regions = BuildRegions();

        static Dictionary<string, string> BuildRegions()
        {
            var d = new Dictionary<string, string>();
            void Add(string country, string list) { foreach (var n in list.Split(',')) d[Key(n)] = country; }
            Add("United States", "Alabama,Arizona,Arkansas,California,Colorado,Connecticut,Delaware,Florida,Georgia,Idaho,Illinois,Indiana,Iowa,Kansas,Kentucky,Louisiana,Maine,Maryland,Massachusetts,Michigan,Minnesota,Mississippi,Missouri,Montana,Nebraska,Nevada,New Hampshire,New Jersey,New Mexico,New York,North Carolina,North Dakota,Ohio,Oklahoma,Oregon,Pennsylvania,Rhode Island,South Carolina,South Dakota,Tennessee,Texas,Utah,Vermont,Virginia,Washington,West Virginia,Wisconsin,Wyoming");
            Add("Canada", "Alberta,British Columbia,Manitoba,New Brunswick,Newfoundland,Labrador,Nova Scotia,Ontario,Prince Edward Island,Quebec,Québec,Saskatchewan,Yukon,Nunavut,Northwest Territories");
            Add("Australia", "New South Wales,Queensland,South Australia,Victoria,Western Australia,Northern Territory,Australian Capital Territory");
            Add("United Kingdom", "Yorkshire,West Yorkshire,North Yorkshire,South Yorkshire,East Yorkshire,Cornwall,Devon,Kent,Essex,Surrey,Sussex,Norfolk,Suffolk,Cumbria,Lancashire");
            Add("Germany", "Bayern,Bavaria,Niedersachsen,Nordrhein-Westfalen,NRW,Sachsen,Thüringen,Hessen,Brandenburg,Schleswig-Holstein,Baden-Württemberg,Rheinland-Pfalz,Mecklenburg-Vorpommern,Saarland,Sachsen-Anhalt");
            return d;
        }

        // Two-letter state and province codes, accepted only in capitals as the last word ("Milford, PA").
        static readonly Dictionary<string, string> Codes = BuildCodes();

        static Dictionary<string, string> BuildCodes()
        {
            var d = new Dictionary<string, string>();
            foreach (var c in "AL,AK,AZ,AR,CA,CO,CT,DE,FL,GA,HI,ID,IL,IN,IA,KS,KY,LA,ME,MD,MA,MI,MN,MS,MO,MT,NE,NV,NH,NJ,NM,NY,NC,ND,OH,OK,OR,PA,RI,SC,SD,TN,TX,UT,VT,VA,WA,WV,WI,WY".Split(','))
                d[c] = "United States";
            foreach (var c in "AB,BC,MB,NB,NL,NS,ON,PE,QC,SK,YT,NT,NU".Split(',')) d[c] = "Canada";
            foreach (var c in "NSW,QLD,VIC,TAS,ACT".Split(',')) d[c] = "Australia";
            return d;
        }

        // Lower case, accents removed, dots and extra spaces dropped: "U.S.A." -> "usa", "Québec" -> "quebec".
        static string Key(string s)
        {
            var sb = new StringBuilder();
            foreach (var ch in (s ?? "").Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark || ch == '.') continue;
                sb.Append(char.ToLowerInvariant(ch));
            }
            return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
        }

        public static string Of(Receiver r)
        {
            var found = FromText(r.Location);
            double? lat = r.Lat, lon = r.Lon;
            if ((lat == null || lon == null || lat == 0 && lon == 0) && ReceiverDirectory.FromGrid(r.Grid) is var g && g != null)
            { lat = g.Value.lat; lon = g.Value.lon; }
            string point = lat.HasValue && lon.HasValue && !(lat == 0 && lon == 0) ? FromPoint(lat.Value, lon.Value) : null;
            var strong = found.Where(f => f.kind == Kind.Name).Select(f => f.country).ToList();
            // The owner's own words win, but where they name two ("Hsinchu, Taiwan, China") the coordinates choose.
            if (strong.Count > 0) return point != null && strong.Contains(point) ? point : strong[0];
            if (point != null) return point;
            var region = found.FirstOrDefault(f => f.kind == Kind.Region).country;
            return region ?? found.FirstOrDefault().country ?? Unknown;
        }

        public enum Kind { Name, Region, Weak }

        // Every country the text names, last first ("Glenbeigh, Kerry / Ireland"). Each part between commas is read from
        // its end: its longest ending that is a name counts, then the words before it ("Jersey United Kingdom").
        // Regions such as US states count only when the coordinates can't settle it.
        public static List<(string country, Kind kind)> FromText(string text)
        {
            var found = new List<(string, Kind)>();
            if (string.IsNullOrWhiteSpace(text)) return found;
            var (_, names, weak) = data.Value;
            var parts = Regex.Split(text, @"[,/;|()\[\]]+| - ").Select(p => p.Trim()).Where(p => p != "").ToList();
            for (int i = parts.Count - 1; i >= 0; i--)
            {
                var words = parts[i].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
                while (words.Count > 0)
                {
                    int matched = 0;
                    for (int take = words.Count; take >= 1 && matched == 0; take--)
                    {
                        var tail = string.Join(" ", words.Skip(words.Count - take));
                        var k = Key(tail);
                        bool shortOk = k.Length > 2 || IsCapitals(tail);
                        if (names.TryGetValue(k, out var c) && shortOk) { found.Add((c, Kind.Name)); matched = take; }
                        else if (Regions.TryGetValue(k, out var rg)) { found.Add((rg, Kind.Region)); matched = take; }   // "New Jersey" is not Jersey
                        else if (take == 1 && IsCapitals(tail) && Codes.TryGetValue(tail.Trim('.'), out var cd)) { found.Add((cd, Kind.Region)); matched = 1; }
                        else if (weak.TryGetValue(k, out var w)) { found.Add((w, Kind.Weak)); matched = take; }
                    }
                    if (matched == 0) break;   // "Panama City" is not Panama
                    words.RemoveRange(words.Count - matched, matched);
                }
            }
            return found;
        }

        static bool IsCapitals(string s) => s.Any(char.IsLetter) && s.Where(char.IsLetter).All(char.IsUpper);

        public static string FromPoint(double lat, double lon)
        {
            var list = data.Value.list;
            int x = (int)Math.Round(lon * 100), y = (int)Math.Round(lat * 100);
            foreach (var c in list)
            {
                if (x < c.MinX || x > c.MaxX || y < c.MinY || y > c.MaxY) continue;
                bool inside = false;
                foreach (var ring in c.Rings)
                    if (InRing(ring, x, y)) inside = !inside;     // holes (San Marino inside Italy) cancel out
                if (inside) return c.Name;
            }
            // On the coast or a small island the borders may just miss: take the nearest border point within about 30 km.
            const int reach = 30;   // hundredths of a degree
            string best = null; double bestD = double.MaxValue;
            foreach (var c in list)
            {
                if (x < c.MinX - reach || x > c.MaxX + reach || y < c.MinY - reach || y > c.MaxY + reach) continue;
                foreach (var ring in c.Rings)
                    for (int i = 0; i < ring.Length; i += 2)
                    {
                        double dx = ring[i] - x, dy = ring[i + 1] - y;
                        if (Math.Abs(dx) > reach || Math.Abs(dy) > reach) continue;
                        double d = dx * dx + dy * dy;
                        if (d < bestD) { bestD = d; best = c.Name; }
                    }
            }
            return best;
        }

        static bool InRing(short[] r, int x, int y)
        {
            bool inside = false;
            int n = r.Length / 2;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                int xi = r[i * 2], yi = r[i * 2 + 1], xj = r[j * 2], yj = r[j * 2 + 1];
                if ((yi > y) != (yj > y) && x < (double)(xj - xi) * (y - yi) / (yj - yi) + xi) inside = !inside;
            }
            return inside;
        }
    }
}
