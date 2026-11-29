// One connection to a KiwiSDR: the audio websocket ("/<time>/SND"), which also
// carries the S-meter, the tuning commands and the server's messages.
// Ported from kiwiclient (github.com/jks-prv/kiwiclient) and checked against
// the KiwiSDR server and web client sources.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace KiwiAccessible
{
    class ReceiverOfflineException : Exception { }

    enum StopReason { Closed, Busy, AppsLimited, NeedPassword, Down, Kicked, DailyLimit, Inactivity, Redirect, Failed, Lost }

    class KiwiStop
    {
        public StopReason Reason;
        public string Message;
        public string RedirectUrl;
        public bool WasReady;          // audio had started before it stopped
        public int Slots = -1;         // AppsLimited: how many program connections the owner allows
        // The receiver turned us away on purpose: don't keep knocking.
        public bool Final => Reason != StopReason.Lost && Reason != StopReason.Failed && Reason != StopReason.Redirect;
    }

    class KiwiUser
    {
        public int Channel;
        public string Name = "", Location = "", Mode = "", Connected = "", Extension = "";
        public double FreqKHz;
        public int RemainingType, RemainingSec;   // 1 inactivity, 2 per-day limit
        public bool Active => Connected != "" && Connected != "0:00:00" || FreqKHz > 0 || Name != "";
    }

    static class Modes
    {
        public class Mode
        {
            public string Id, Name; public int Lo, Hi; public bool Stereo;
            public bool Sideband => Id == "usb" || Id == "usn" || Id == "lsb" || Id == "lsn" || Id == "cw" || Id == "cwn";
        }

        // Default passbands from kiwiclient and the web client, in Hz around the tuned frequency.
        public static readonly Mode[] All =
        {
            new Mode { Id = "am",   Name = "AM",                       Lo = -4900, Hi = 4900 },
            new Mode { Id = "amn",  Name = "AM narrow",                Lo = -2500, Hi = 2500 },
            new Mode { Id = "amw",  Name = "AM wide",                  Lo = -6000, Hi = 6000 },
            new Mode { Id = "sam",  Name = "Synchronous AM",           Lo = -4900, Hi = 4900 },
            new Mode { Id = "sau",  Name = "Synchronous AM, upper sideband", Lo = 0, Hi = 4900 },
            new Mode { Id = "sal",  Name = "Synchronous AM, lower sideband", Lo = -4900, Hi = 0 },
            new Mode { Id = "sas",  Name = "Synchronous AM, stereo",   Lo = -4900, Hi = 4900, Stereo = true },
            new Mode { Id = "qam",  Name = "C-QUAM AM stereo",         Lo = -4900, Hi = 4900, Stereo = true },
            new Mode { Id = "lsb",  Name = "LSB",                      Lo = -2700, Hi = -300 },
            new Mode { Id = "lsn",  Name = "LSB narrow",               Lo = -2400, Hi = -300 },
            new Mode { Id = "usb",  Name = "USB",                      Lo = 300, Hi = 2700 },
            new Mode { Id = "usn",  Name = "USB narrow",               Lo = 300, Hi = 2400 },
            new Mode { Id = "cw",   Name = "CW",                       Lo = 300, Hi = 700 },
            new Mode { Id = "cwn",  Name = "CW narrow",                Lo = 470, Hi = 530 },
            new Mode { Id = "nbfm", Name = "Narrow FM",                Lo = -6000, Hi = 6000 },
            new Mode { Id = "nnfm", Name = "Narrow FM, narrower",      Lo = -3000, Hi = 3000 },
        };

        // The modes Ctrl+Shift+M steps through.
        public static readonly string[] Common = { "am", "sam", "lsb", "usb", "cw", "nbfm" };

        public static Mode Find(string id)
        {
            id = (id ?? "").ToLowerInvariant();
            if (id == "fm" || id == "nfm") id = "nbfm";
            return All.FirstOrDefault(m => m.Id == id);
        }

        public static string Name(string id) => Find(id)?.Name ?? (id ?? "").ToUpperInvariant();
    }

    class KiwiConnection
    {
        const string Ident = "KiwiSDR Accessible";
        public static bool Debug;

        readonly SynchronizationContext ui;
        readonly AudioOut audio;
        ClientWebSocket ws;
        CancellationTokenSource cts;
        readonly SemaphoreSlim sendLock = new SemaphoreSlim(1, 1);
        Timer keepalive;
        int generation;

        // ---------- what the program can read ----------
        public string Url { get; private set; }
        public bool Ready { get; private set; }          // audio is flowing
        public double FreqKHz { get; private set; } = 10000;
        public string Mode { get; private set; } = "am";
        public int Lo { get; private set; } = -4900;
        public int Hi { get; private set; } = 4900;
        public bool Agc { get; private set; } = true;
        public int ManualGain { get; private set; } = 50;
        public bool NoiseBlanker { get; private set; }
        public bool NoiseReduction { get; private set; }
        public bool Compression { get; private set; } = true;
        public double SampleRate { get; private set; }
        public double FreqOffsetKHz { get; private set; }
        public double MaxKHz { get; private set; } = 30000;
        public int Channel { get; private set; } = -1;
        public int Channels { get; private set; } = -1;
        public string Version { get; private set; } = "";
        public Dictionary<string, object> Config { get; private set; }   // the receiver's public settings (load_cfg)
        public List<KiwiUser> Users { get; private set; } = new List<KiwiUser>();
        public DateTime ConnectedAt { get; private set; }
        public bool Overload { get; private set; }
        public bool Stereo => Modes.Find(Mode)?.Stereo == true;

        // S-meter in dBm: the latest reading and a 1-second average.
        double smeterLast = -127, smeterAvg = -127;
        DateTime lastSmeter = DateTime.MinValue;
        public double SignalDbm { get { lock (sm) return smeterAvg; } }
        public double SignalNow { get { lock (sm) return smeterLast; } }
        public bool HasSignal => (DateTime.UtcNow - lastSmeter).TotalSeconds < 3;
        readonly object sm = new object();

        // ---------- events, all raised on the UI thread ----------
        public event Action<string> Progress;
        public event Action Started;
        public event Action<KiwiStop> Stopped;
        public event Action UsersChanged;
        public event Action<string> Log;

        public KiwiConnection(SynchronizationContext ui, AudioOut audio)
        {
            this.ui = ui;
            this.audio = audio;
        }

        void Post(int gen, Action a) => ui.Post(_ => { if (gen == generation) a(); }, null);

        // Restore the listening settings before connecting.
        public void Preset(double kHz, string mode, int? lo, int? hi, bool agc, int gain, bool nb, bool nr, bool compression)
        {
            FreqKHz = kHz;
            var m = Modes.Find(mode) ?? Modes.Find("am");
            Mode = m.Id;
            Lo = lo ?? m.Lo; Hi = hi ?? m.Hi;
            Agc = agc; ManualGain = gain; NoiseBlanker = nb; NoiseReduction = nr; Compression = compression;
        }

        public void Connect(string url, string password)
        {
            Disconnect();
            int gen = ++generation;
            Url = Net.Canonical(url) ?? url;
            Ready = false;
            Users = new List<KiwiUser>();
            Channel = -1; Channels = -1; Config = null; Version = ""; SampleRate = 0; Overload = false;
            decoder = new ImaAdpcm();
            silentMessage = null;
            var c = new CancellationTokenSource();
            cts = c;
            Task.Run(() => Run(gen, password, c.Token));
        }

        public void Disconnect()
        {
            generation++;
            Ready = false;
            keepalive?.Dispose(); keepalive = null;
            var c = cts; cts = null;
            var w = ws; ws = null;
            try { c?.Cancel(); } catch { }
            if (w != null)
            {
                // Tell the receiver we are leaving so the channel is freed at once.
                Task.Run(async () =>
                {
                    try
                    {
                        using (var t = new CancellationTokenSource(1500))
                            await w.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", t.Token).ConfigureAwait(false);
                    }
                    catch { }
                    try { w.Abort(); w.Dispose(); } catch { }
                });
            }
            audio.Clear();
        }

        async Task Run(int gen, string password, CancellationToken ct)
        {
            var stop = new KiwiStop { Reason = StopReason.Lost };
            var sock = new ClientWebSocket();
            try
            {
                var u = Net.Normalize(Url);
                // Receivers behind kiwisdr.com's proxy are often moved (proxy -> proxy2, port 80 -> 8073).
                // The websocket can't follow an HTTP redirect, so find the final address first, as a browser would.
                Post(gen, () => Progress?.Invoke("Connecting to " + u.Host + "..."));
                var final = await FollowRedirects(u, ct).ConfigureAwait(false);
                if (gen != generation) return;
                if (final.Host != u.Host || final.Port != u.Port)
                {
                    var moved = final;
                    Post(gen, () => Log?.Invoke($"redirected to {moved.Host}:{moved.Port}"));
                }
                u = final;
                var scheme = u.Scheme == "https" ? "wss" : "ws";
                long ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                // The path the KiwiSDR web page uses. Current receivers ignore kiwirecorder's
                // older "/<time>/SND" form, and this program is a listener like the web page.
                var wsUri = new Uri($"{scheme}://{u.Host}:{u.Port}/ws/kiwi/{ts}/SND");
                try { sock.Options.SetRequestHeader("User-Agent", Net.UserAgent); } catch { }
                sock.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
                using (var t = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    t.CancelAfter(15000);
                    await sock.ConnectAsync(wsUri, t.Token).ConfigureAwait(false);
                }
                if (gen != generation) { sock.Abort(); return; }
                ws = sock;
                ConnectedAt = DateTime.Now;
                await Send("SET auth t=kiwi p=" + (string.IsNullOrEmpty(password) ? "" : Uri.EscapeDataString(password))).ConfigureAwait(false);
                keepalive = new Timer(_ => Tick(gen, sock), null, 1000, 1000);

                var buf = new byte[65536];
                var msg = new List<byte>(65536);
                while (!ct.IsCancellationRequested)
                {
                    msg.Clear();
                    WebSocketReceiveResult r;
                    do
                    {
                        r = await sock.ReceiveAsync(new ArraySegment<byte>(buf), ct).ConfigureAwait(false);
                        if (r.MessageType == WebSocketMessageType.Close) break;
                        for (int i = 0; i < r.Count; i++) msg.Add(buf[i]);
                    } while (!r.EndOfMessage);
                    if (r.MessageType == WebSocketMessageType.Close)
                    {
                        stop.Message = "The receiver closed the connection.";
                        break;
                    }
                    if (gen != generation) return;
                    var reason = Handle(gen, msg.ToArray());
                    if (reason != null) { stop = reason; break; }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception) when (gen == generation && silentMessage != null)
            {
                stop.Reason = StopReason.Failed;
                stop.Message = silentMessage;
            }
            catch (ReceiverOfflineException) when (gen == generation)
            {
                stop.Reason = StopReason.Down;
                stop.Message = "This receiver is offline: kiwisdr.com's relay says it isn't connected at the moment.";
            }
            catch (Exception e)
            {
                if (gen != generation) return;
                var inner = e.InnerException?.Message;
                if (!Ready && (inner ?? e.Message).Contains("(404)"))
                    inner = "nothing at this address answers as a KiwiSDR (404 Not Found). The receiver may be offline or have moved.";
                stop.Reason = Ready ? StopReason.Lost : StopReason.Failed;
                stop.Message = (Ready ? "Connection lost: " : "Could not connect: ") + (e is OperationCanceledException ? "no answer from the receiver" : (inner ?? e.Message));
            }
            finally
            {
                if (gen == generation)
                {
                    keepalive?.Dispose(); keepalive = null;
                    try { sock.Abort(); } catch { }
                }
            }
            if (gen != generation) return;
            stop.WasReady = Ready;
            if (stop.Message == null) stop.Message = "The connection ended.";
            Post(gen, () =>
            {
                Ready = false;
                ws = null;
                audio.Clear();
                Stopped?.Invoke(stop);
            });
        }

        // Ask for the receiver's /status page without following redirects, and follow them
        // by hand (up to 5) to learn the final host and port. If anything goes wrong, the
        // original address is used, so this can only help.
        static async Task<Uri> FollowRedirects(Uri start, CancellationToken ct)
        {
            var here = start;
            try
            {
                using (var handler = new System.Net.Http.HttpClientHandler { AllowAutoRedirect = false })
                using (var http = new System.Net.Http.HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) })
                {
                    http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", Net.UserAgent);
                    for (int hop = 0; hop < 8; hop++)
                    {
                        var probe = new Uri($"{here.Scheme}://{here.Host}:{here.Port}/status");
                        using (var resp = await http.GetAsync(probe, System.Net.Http.HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                        {
                            int code = (int)resp.StatusCode;
                            // kiwisdr.com's relay ends its chain this way when the receiver isn't connected to it
                            bool notFound = resp.Headers.TryGetValues("X-Kiwi", out var xk) && xk.Any(v => v.IndexOf("not_found", StringComparison.OrdinalIgnoreCase) >= 0)
                                || resp.Headers.Location?.OriginalString.IndexOf("kiwi_not_found", StringComparison.OrdinalIgnoreCase) >= 0;
                            if (notFound) throw new ReceiverOfflineException();
                            if (code < 300 || code > 399 || resp.Headers.Location == null) break;
                            var next = resp.Headers.Location.IsAbsoluteUri ? resp.Headers.Location : new Uri(probe, resp.Headers.Location);
                            if (next.Scheme != "http" && next.Scheme != "https") break;
                            here = next;
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (ReceiverOfflineException) { throw; }
            catch { /* no status page or no answer: try the address as given */ }
            return here;
        }

        DateTime lastUsers = DateTime.MinValue;

        // A receiver that accepts the connection but sends no audio: give up after this long.
        const int SilentLimitSeconds = 20;
        string silentMessage;

        void Tick(int gen, ClientWebSocket sock)
        {
            if (gen != generation || ws == null) return;
            if (!Ready && silentMessage == null && (DateTime.Now - ConnectedAt).TotalSeconds > SilentLimitSeconds)
            {
                silentMessage = $"Could not connect: the receiver accepted the connection but sent no audio for {SilentLimitSeconds} seconds.";
                try { sock.Abort(); } catch { }
                return;
            }
            _ = Send("SET keepalive");
            if (Ready && (DateTime.UtcNow - lastUsers).TotalSeconds >= 5)
            {
                lastUsers = DateTime.UtcNow;
                _ = Send("SET GET_USERS");
            }
            FlushTune();
        }

        async Task Send(string text)
        {
            var w = ws;
            if (w == null || w.State != WebSocketState.Open) return;
            var bytes = Encoding.UTF8.GetBytes(text);
            if (Debug && text != "SET keepalive") { var g0 = generation; Post(g0, () => Log?.Invoke("send " + text)); }
            await sendLock.WaitAsync().ConfigureAwait(false);
            try { await w.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None).ConfigureAwait(false); }
            catch (Exception e) { var g = generation; Post(g, () => Log?.Invoke("Send failed: " + e.Message)); }
            finally { sendLock.Release(); }
        }

        void SendNow(string text) => _ = Send(text);

        // ---------- receiving ----------

        KiwiStop Handle(int gen, byte[] m)
        {
            if (m.Length < 3) return null;
            var tag = Encoding.ASCII.GetString(m, 0, 3);
            if (tag == "SND") { Sound(gen, m); return null; }
            var body = m.Length > 4 ? Encoding.UTF8.GetString(m, 4, m.Length - 4) : "";
            if (Debug) { var b = body.Length > 160 ? body.Substring(0, 160) + "..." : body; Post(gen, () => Log?.Invoke($"recv {tag} {b}")); }
            if (tag != "MSG") return null;
            foreach (var pair in body.Split(' '))
            {
                if (pair == "") continue;
                int eq = pair.IndexOf('=');
                var name = eq > 0 ? pair.Substring(0, eq) : pair;
                var value = eq > 0 ? pair.Substring(eq + 1) : null;
                var stop = Param(gen, name, value);
                if (stop != null) return stop;
            }
            return null;
        }

        static string Decode(string v)
        {
            if (v == null) return "";
            try { return Uri.UnescapeDataString(v.Replace("+", "%20")); } catch { return v; }
        }

        string reasonDisabled = "";

        KiwiStop Param(int gen, string name, string value)
        {
            switch (name)
            {
                case "too_busy":
                    // Sent once audio is flowing, it means the receiver decided (after 10 seconds) that
                    // this is a program rather than its own web page, and the owner limits those.
                    if (Ready)
                        return new KiwiStop
                        {
                            Reason = StopReason.AppsLimited, Slots = int.TryParse(value, out var n) ? n : -1,
                            Message = value == "0"
                                ? "This receiver's owner allows only its own web page, not other programs like this one."
                                : $"This receiver allows {value} connections from programs other than its web page, and they are all in use.",
                        };
                    return new KiwiStop { Reason = StopReason.Busy, Message = $"All {value} channels on this receiver are in use." };
                case "monitor":
                    return new KiwiStop { Reason = StopReason.Busy, Message = "All channels on this receiver are in use. Try again later or choose another receiver." };
                case "redirect":
                    return new KiwiStop { Reason = StopReason.Redirect, RedirectUrl = Decode(value), Message = "The receiver sent us to " + Decode(value) + "." };
                case "badp":
                    switch (value)
                    {
                        case "0": return null;
                        case "1": return new KiwiStop { Reason = StopReason.NeedPassword, Message = "This receiver wants a password, or its only free channels need one." };
                        case "2": return new KiwiStop { Reason = StopReason.Failed, Message = "The receiver is still starting up. Try again in a moment." };
                        case "5": return new KiwiStop { Reason = StopReason.Busy, Message = "This receiver allows only one connection from each address, and you already have one." };
                        case "6": return new KiwiStop { Reason = StopReason.Failed, Message = "The receiver is updating its database. Try again in a minute." };
                        default: return new KiwiStop { Reason = StopReason.Busy, Message = "The receiver refused the connection (code " + value + ")." };
                    }
                case "reason_disabled":
                    reasonDisabled = Net.Clean(Decode(value));
                    return null;
                case "down":
                    return new KiwiStop { Reason = StopReason.Down, Message = "This receiver is not taking listeners at the moment." + (reasonDisabled != "" ? " Reason: " + reasonDisabled : "") };
                case "kiwi_kick":
                    {
                        var p = Decode(value).Split(new[] { ',' }, 2);
                        return new KiwiStop { Reason = StopReason.Kicked, Message = "The receiver's owner disconnected you" + (p.Length > 1 && p[1] != "" ? ": " + Net.Clean(p[1]) : ".") };
                    }
                case "ip_limit":
                    {
                        var p = Decode(value).Split(',');
                        return new KiwiStop { Reason = StopReason.DailyLimit, Message = $"You have used this receiver's daily time limit of {p[0]} minutes. Try another receiver." };
                    }
                case "inactivity_timeout":
                    return new KiwiStop { Reason = StopReason.Inactivity, Message = $"Disconnected: this receiver stops listeners who don't tune for {value} minutes." };
                case "password_timeout":
                    return new KiwiStop { Reason = StopReason.NeedPassword, Message = "The receiver timed out waiting for a password." };
                case "audio_rate":
                    if (int.TryParse(value, out var ar)) SendNow($"SET AR OK in={ar} out=48000");
                    return null;
                case "sample_rate":
                    if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var sr))
                    {
                        SampleRate = sr;
                        audio.SetInputRate(sr);
                        Setup(gen);
                    }
                    return null;
                case "bandwidth":
                    if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var bw) && bw > 0) MaxKHz = bw / 1000;
                    return null;
                case "freq_offset":
                    if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var fo)) FreqOffsetKHz = fo;
                    return null;
                case "version_maj": Version = value + (Version.Contains(".") ? Version.Substring(Version.IndexOf('.')) : ""); return null;
                case "version_min": Version = (Version.Contains(".") ? Version.Substring(0, Version.IndexOf('.')) : Version) + "." + value; return null;
                case "rx_chans": if (int.TryParse(value, out var rc)) Channels = rc; return null;
                case "is_local":
                    if (int.TryParse((value ?? "").Split(',')[0], out var ch)) Channel = ch;
                    return null;
                case "load_cfg":
                    try { var cfg = Json.ParseObject(Decode(value)); Post(gen, () => Config = cfg); } catch { }
                    return null;
                case "user_cb":
                    try { var list = ParseUsers(value); Post(gen, () => { Users = list; UsersChanged?.Invoke(); }); } catch { }
                    return null;
                case "audio_adpcm_state":
                    return null;
            }
            return null;
        }

        static List<KiwiUser> ParseUsers(string json)
        {
            var list = new List<KiwiUser>();
            if (!(Json.Parse(json) is object[] arr)) return list;
            foreach (var o in arr)
            {
                if (!(o is Dictionary<string, object> d)) continue;
                list.Add(new KiwiUser
                {
                    Channel = (int)(d.Num("i") ?? -1),
                    Name = Net.Clean(Decode(d.Str("n"))),
                    Location = Net.Clean(Decode(d.Str("g"))),
                    FreqKHz = (d.Num("f") ?? 0) / 1000,
                    Mode = d.Str("m"),
                    Connected = d.Str("t"),
                    Extension = Net.Clean(Decode(d.Str("e"))),
                    RemainingType = (int)(d.Num("rt") ?? 0),
                    RemainingSec = (int)(d.Num("rn") ?? 0),
                });
            }
            return list;
        }

        // The receiver is ready for our settings once it has said its sample rate.
        void Setup(int gen)
        {
            SendNow("SET squelch=0 param=0");
            SendNow("SET genattn=0");
            SendNow("SET gen=0 mix=-1");
            SendNow("SET ident_user=" + Uri.EscapeDataString(Ident));
            SendNow("SET compression=" + (Compression ? 1 : 0));
            SendTuneNow();
            SendAgc();
            SendNb();
            SendNr();
            SendNow("SET keepalive");
        }

        // ---------- sound ----------

        ImaAdpcm decoder = new ImaAdpcm();
        short[] pcm = new short[8192];
        DateTime lastOverload = DateTime.MinValue;

        void Sound(int gen, byte[] m)
        {
            if (m.Length < 10) return;
            int flags = m[3];
            int smeter = (m[8] << 8) | m[9];
            double dbm = 0.1 * smeter - 127;
            lock (sm)
            {
                smeterLast = dbm;
                smeterAvg = (DateTime.UtcNow - lastSmeter).TotalSeconds > 2 ? dbm : smeterAvg * 0.9 + dbm * 0.1;
                lastSmeter = DateTime.UtcNow;
            }
            if ((flags & 0x02) != 0) lastOverload = DateTime.UtcNow;
            Overload = (DateTime.UtcNow - lastOverload).TotalSeconds < 2;

            int at = 10;
            bool stereo = (flags & 0x08) != 0;
            int n;
            if (stereo)
            {
                at += 10;   // GPS time stamp
                n = Math.Max(0, (m.Length - at) / 2);
                if (pcm.Length < n) pcm = new short[n];
                for (int i = 0; i < n; i++) pcm[i] = (short)((m[at + 2 * i] << 8) | m[at + 2 * i + 1]);
            }
            else if ((flags & 0x10) != 0)
            {
                n = (m.Length - at) * 2;
                if (pcm.Length < n) pcm = new short[n];
                decoder.Decode(m, at, m.Length - at, pcm);
            }
            else
            {
                n = (m.Length - at) / 2;
                if (pcm.Length < n) pcm = new short[n];
                for (int i = 0; i < n; i++) pcm[i] = (short)((m[at + 2 * i] << 8) | m[at + 2 * i + 1]);
            }
            audio.Add(pcm, n, stereo);
            if (!Ready && gen == generation)
            {
                Ready = true;
                Post(gen, () => Started?.Invoke());
            }
        }

        // ---------- tuning and settings ----------

        bool tunePending;
        DateTime lastTune = DateTime.MinValue;
        readonly object tuneLock = new object();

        public void SetFrequency(double kHz)
        {
            FreqKHz = Math.Round(Math.Max(FreqOffsetKHz, Math.Min(FreqOffsetKHz + MaxKHz, kHz)), 3);
            QueueTune();
        }

        public void SetMode(string id)
        {
            var m = Modes.Find(id);
            if (m == null) return;
            bool wasStereo = Stereo;
            Mode = m.Id; Lo = m.Lo; Hi = m.Hi;
            if (wasStereo != m.Stereo) audio.Clear();
            QueueTune();
        }

        public void SetPassband(int lo, int hi)
        {
            if (hi <= lo) return;
            Lo = lo; Hi = hi;
            QueueTune();
        }

        // Up to 10 tuning commands a second; the latest one always gets through.
        void QueueTune()
        {
            lock (tuneLock)
            {
                if ((DateTime.UtcNow - lastTune).TotalMilliseconds >= 100) { SendTuneNow(); return; }
                tunePending = true;
            }
            var g = generation;
            Task.Delay(110).ContinueWith(_ => { if (g == generation) FlushTune(); });
        }

        void FlushTune()
        {
            lock (tuneLock)
            {
                if (!tunePending) return;
                SendTuneNow();
            }
        }

        void SendTuneNow()
        {
            tunePending = false;
            lastTune = DateTime.UtcNow;
            if (ws == null) return;
            double baseband = FreqKHz - FreqOffsetKHz;
            SendNow(string.Format(CultureInfo.InvariantCulture, "SET mod={0} low_cut={1} high_cut={2} freq={3:0.000}", Mode, Lo, Hi, baseband));
        }

        public void SetAgc(bool on) { Agc = on; SendAgc(); }
        public void SetGain(int gain) { ManualGain = Math.Max(0, Math.Min(120, gain)); Agc = false; SendAgc(); }

        void SendAgc() =>
            SendNow($"SET agc={(Agc ? 1 : 0)} hang=0 thresh=-100 slope=6 decay=1000 manGain={ManualGain}");

        public void SetNoiseBlanker(bool on) { NoiseBlanker = on; SendNb(); }

        void SendNb()
        {
            if (ws == null) return;
            // standard blanker, the web client's default gate and threshold
            SendNow("SET nb algo=" + (NoiseBlanker ? 1 : 0));
            if (NoiseBlanker)
            {
                SendNow("SET nb type=0 param=0 pval=100");
                SendNow("SET nb type=0 param=1 pval=50");
            }
            SendNow("SET nb type=0 en=" + (NoiseBlanker ? 1 : 0));
        }

        public void SetNoiseReduction(bool on) { NoiseReduction = on; SendNr(); }

        void SendNr()
        {
            if (ws == null) return;
            // spectral noise reduction with the web client's defaults
            SendNow("SET nr algo=" + (NoiseReduction ? 3 : 0));
            if (NoiseReduction)
            {
                SendNow("SET nr type=0 param=0 pval=1");
                SendNow("SET nr type=0 param=1 pval=0.95");
                SendNow("SET nr type=0 param=2 pval=1000");
                SendNow("SET nr type=0 param=3 pval=0");
            }
            SendNow("SET nr type=0 en=" + (NoiseReduction ? 1 : 0));
        }

        public void SetCompression(bool on) { Compression = on; decoder = new ImaAdpcm(); SendNow("SET compression=" + (on ? 1 : 0)); }

        // "I'm still here": resets the receiver's inactivity timer, as closing the
        // warning panel does in the web page.
        public void StillHere() => SendNow("SET inactivity_ack");

        public KiwiUser Me => Users.FirstOrDefault(u => u.Channel == Channel);
    }

    // IMA ADPCM, as the KiwiSDR compresses audio: low nibble first, state kept across packets.
    class ImaAdpcm
    {
        static readonly int[] StepTable = {
            7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34,
            37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143,
            157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494,
            544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552,
            1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026,
            4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442,
            11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623,
            27086, 29794, 32767 };
        static readonly int[] IndexTable = { -1, -1, -1, -1, 2, 4, 6, 8, -1, -1, -1, -1, 2, 4, 6, 8 };

        int index, prev;

        int One(int code)
        {
            int step = StepTable[index];
            index = Math.Max(0, Math.Min(StepTable.Length - 1, index + IndexTable[code]));
            int diff = step >> 3;
            if ((code & 1) != 0) diff += step >> 2;
            if ((code & 2) != 0) diff += step >> 1;
            if ((code & 4) != 0) diff += step;
            if ((code & 8) != 0) diff = -diff;
            prev = Math.Max(-32768, Math.Min(32767, prev + diff));
            return prev;
        }

        public void Decode(byte[] src, int at, int len, short[] dst)
        {
            for (int i = 0; i < len; i++)
            {
                int b = src[at + i];
                dst[2 * i] = (short)One(b & 0x0F);
                dst[2 * i + 1] = (short)One(b >> 4);
            }
        }
    }
}
