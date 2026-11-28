// Broadcast, amateur and other bands from longwave to 30 MHz, for the Bands
// menu, Ctrl+Page Up / Page Down, and saying which band a frequency is in.
using System.Linq;

namespace KiwiAccessible
{
    class Band
    {
        public string Name, Short, Mode;
        public double Lo, Hi, Start;   // kHz; Start is where choosing the band tunes to
        public double Step;            // a sensible tuning step there, kHz
        public bool Ham;
    }

    static class Bands
    {
        static Band B(string name, string shortName, double lo, double hi, double start, string mode, double step, bool ham = false) =>
            new Band { Name = name, Short = shortName, Lo = lo, Hi = hi, Start = start, Mode = mode, Step = step, Ham = ham };

        public static readonly Band[] All =
        {
            B("Longwave broadcast", "lw", 148.5, 283.5, 153, "am", 9),
            B("Non-directional beacons", "ndb", 283.5, 526.5, 300, "usb", 1),
            B("Mediumwave broadcast", "mw", 526.5, 1705, 531, "am", 9),
            B("160 metre amateur band", "160m", 1800, 2000, 1840, "lsb", 1, true),
            B("120 metre broadcast band", "120m", 2300, 2495, 2310, "am", 5),
            B("Time signals, 2.5 MHz", "wwv2", 2495, 2505, 2500, "am", 5),
            B("90 metre broadcast band", "90m", 3200, 3400, 3250, "am", 5),
            B("80 metre amateur band", "80m", 3500, 4000, 3700, "lsb", 1, true),
            B("75 metre broadcast band", "75m", 3900, 4000, 3950, "am", 5),
            B("60 metre broadcast band", "60m", 4750, 5060, 4800, "am", 5),
            B("Time signals, 5 MHz", "wwv5", 4995, 5005, 5000, "am", 5),
            B("60 metre amateur band", "60mham", 5351.5, 5366.5, 5357, "usb", 1, true),
            B("49 metre broadcast band", "49m", 5900, 6200, 6000, "am", 5),
            B("40 metre amateur band", "40m", 7000, 7200, 7100, "lsb", 1, true),
            B("41 metre broadcast band", "41m", 7200, 7450, 7300, "am", 5),
            B("31 metre broadcast band", "31m", 9400, 9900, 9500, "am", 5),
            B("Time signals, 10 MHz", "wwv10", 9995, 10005, 10000, "am", 5),
            B("30 metre amateur band", "30m", 10100, 10150, 10120, "cw", 0.1, true),
            B("25 metre broadcast band", "25m", 11600, 12100, 11700, "am", 5),
            B("22 metre broadcast band", "22m", 13570, 13870, 13600, "am", 5),
            B("20 metre amateur band", "20m", 14000, 14350, 14200, "usb", 1, true),
            B("Time signals, 15 MHz", "wwv15", 14995, 15005, 15000, "am", 5),
            B("19 metre broadcast band", "19m", 15100, 15800, 15200, "am", 5),
            B("16 metre broadcast band", "16m", 17480, 17900, 17500, "am", 5),
            B("17 metre amateur band", "17m", 18068, 18168, 18120, "usb", 1, true),
            B("15 metre broadcast band", "15m", 18900, 19020, 18950, "am", 5),
            B("Time signals, 20 MHz", "wwv20", 19995, 20005, 20000, "am", 5),
            B("15 metre amateur band", "15mham", 21000, 21450, 21250, "usb", 1, true),
            B("13 metre broadcast band", "13m", 21450, 21850, 21500, "am", 5),
            B("12 metre amateur band", "12m", 24890, 24990, 24940, "usb", 1, true),
            B("11 metre broadcast band", "11m", 25670, 26100, 25700, "am", 5),
            B("CB radio", "cb", 26965, 27405, 27185, "am", 10),
            B("10 metre amateur band", "10m", 28000, 29700, 28500, "usb", 1, true),
        };

        // The most specific band containing a frequency (time-signal slots win over the
        // broadcast band around them).
        public static Band At(double kHz) =>
            All.Where(b => kHz >= b.Lo && kHz <= b.Hi).OrderBy(b => b.Hi - b.Lo).FirstOrDefault();

        public static Band Find(string name)
        {
            var n = (name ?? "").Trim().ToLowerInvariant().Replace(" ", "");
            if (n == "") return null;
            if (!n.EndsWith("m") && double.TryParse(n, out _)) n += "m";
            return All.FirstOrDefault(b => b.Short == n)
                ?? All.FirstOrDefault(b => b.Short.StartsWith(n))
                ?? All.FirstOrDefault(b => b.Name.ToLowerInvariant().Replace(" ", "").Contains(n));
        }

        public static Band Next(double kHz, int dir)
        {
            // time-signal slots are only 10 kHz wide: in the Band menu, but not stepped through
            var sorted = All.Where(b => !b.Short.StartsWith("wwv") && !(kHz >= b.Lo && kHz <= b.Hi)).OrderBy(b => b.Start).ToList();
            return dir > 0 ? sorted.FirstOrDefault(b => b.Start > kHz) : sorted.LastOrDefault(b => b.Start < kHz);
        }
    }
}
