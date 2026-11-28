// How numbers are written and read: frequencies, signal strength, widths.
using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace KiwiAccessible
{
    static class Fmt
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // 9580 -> "9580 kHz", 14070.15 -> "14070.15 kHz"
        public static string KHz(double k) => Num(Math.Round(k, 3)) + " kHz";

        public static string Num(double v) => v.ToString("0.###", Inv);

        public static string Hz(int hz) => hz % 1000 == 0 ? (hz / 1000) + " kHz" : Math.Abs(hz) >= 1000 ? (hz / 1000.0).ToString("0.##", Inv) + " kHz" : hz + " Hz";

        public static string Step(double kHz) => kHz < 1 ? Math.Round(kHz * 1000) + " Hz" : Num(kHz) + " kHz";

        // S-meter on the HF scale: S9 = -73 dBm, 6 dB per S unit.
        public static string SUnits(double dbm)
        {
            if (dbm > -73) return $"S9 plus {Math.Round(dbm + 73)} dB";
            double s = (dbm + 127) / 6;
            if (s < 1) return "below S1";
            return "S" + Math.Floor(s);
        }

        public static string Signal(double dbm) => $"{SUnits(dbm)}, {Math.Round(dbm)} dBm";

        // A typed frequency: "9580", "9580k", "9.58" (below 30 means MHz), "9.58m", "9,580".
        // Returns kHz, or null if it isn't a frequency.
        public static double? ParseFreq(string text)
        {
            var t = (text ?? "").Trim().ToLowerInvariant().Replace(" ", "");
            if (t == "") return null;
            t = Regex.Replace(t, @"(?<=\d),(?=\d{3}(\D|$))", "");   // thousands separators
            t = t.Replace(',', '.');
            var m = Regex.Match(t, @"^(\d+(?:\.\d*)?|\.\d+)(khz|k|mhz|m|hz)?$");
            if (!m.Success) return null;
            var v = double.Parse(m.Groups[1].Value, Inv);
            switch (m.Groups[2].Value)
            {
                case "khz": case "k": return v;
                case "mhz": case "m": return v * 1000;
                case "hz": return v / 1000;
                default: return v < 30 ? v * 1000 : v;
            }
        }

        public static double? ParseNumber(string text)
        {
            var t = (text ?? "").Trim().Replace(',', '.');
            return double.TryParse(t, NumberStyles.Float, Inv, out var v) ? v : (double?)null;
        }

        public static string Minutes(int seconds)
        {
            if (seconds < 60) return seconds + (seconds == 1 ? " second" : " seconds");
            int m = (seconds + 30) / 60;
            if (m < 60) return m + (m == 1 ? " minute" : " minutes");
            int h = m / 60; m %= 60;
            return h + (h == 1 ? " hour" : " hours") + (m > 0 ? $" {m} {(m == 1 ? "minute" : "minutes")}" : "");
        }
    }
}
