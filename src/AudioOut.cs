// Audio output. The receiver sends 16-bit audio at about 12 kHz (the exact
// rate differs a little from receiver to receiver, and from the sound card's
// clock). Samples are queued and played at 48 kHz stereo through a resampler
// whose ratio is nudged so the queue stays near its target: no drift, no gaps.
using System;
using System.IO;
using NAudio.Wave;

namespace KiwiAccessible
{
    class AudioOut : IWaveProvider, IDisposable
    {
        const int OutRate = 48000;
        public WaveFormat WaveFormat { get; } = new WaveFormat(OutRate, 16, 2);

        readonly object gate = new object();
        float[] ring = new float[2 * 48000 * 4];   // interleaved L,R at the input rate; up to 4 s at 48 kHz
        int head, count;                          // in frames
        double inRate = 12000;
        double pos;                               // fractional read position, frames past head
        bool buffering = true;
        float lastL, lastR;

        WaveOutEvent device;
        WaveFileWriter recorder;
        public string RecordingPath { get; private set; }

        public float Volume = 1f;                 // 0..1, already squared for a natural feel
        public event Action<string> Problem;

        // Highest sample level heard since the last call, 0..1.
        float peak;
        public float TakePeak() { lock (gate) { var p = peak; peak = 0; return p; } }

        public double BufferedSeconds { get { lock (gate) return count / inRate; } }
        public bool Running => device != null;

        public void Start()
        {
            if (device != null) return;
            try
            {
                device = new WaveOutEvent { DesiredLatency = 200, NumberOfBuffers = 3 };
                device.Init(this);
                device.PlaybackStopped += (s, e) => { if (e.Exception != null) Problem?.Invoke("Sound card problem: " + e.Exception.Message); };
                device.Play();
            }
            catch (Exception e)
            {
                device?.Dispose();
                device = null;
                Problem?.Invoke("Could not open the sound card: " + e.Message);
            }
        }

        public void Stop()
        {
            var d = device;
            device = null;
            try { d?.Stop(); } catch { }
            d?.Dispose();
            Clear();
        }

        public void Clear()
        {
            lock (gate) { head = count = 0; pos = 0; buffering = true; }
        }

        public void SetInputRate(double rate)
        {
            if (rate < 1000 || rate > 200000) return;
            lock (gate)
            {
                if (Math.Abs(rate - inRate) > 1) { head = count = 0; pos = 0; buffering = true; }
                inRate = rate;
            }
        }

        // Add received samples. stereo: interleaved left/right.
        public void Add(short[] samples, int n, bool stereo)
        {
            lock (gate)
            {
                int frames = stereo ? n / 2 : n;
                int cap = ring.Length / 2;
                // More than 2 seconds behind (the network stalled, then caught up): drop the oldest.
                int max = (int)(inRate * 2);
                if (count + frames > max)
                {
                    int drop = count + frames - (int)(inRate * 0.5);
                    drop = Math.Min(drop, count);
                    head = (head + drop) % cap; count -= drop; pos = 0;
                }
                for (int f = 0; f < frames; f++)
                {
                    float l = stereo ? samples[2 * f] / 32768f : samples[f] / 32768f;
                    float r = stereo ? samples[2 * f + 1] / 32768f : l;
                    int w = (head + count) % cap;
                    ring[2 * w] = l; ring[2 * w + 1] = r;
                    if (count < cap) count++; else head = (head + 1) % cap;
                }
                if (buffering && count >= inRate * Target) buffering = false;
                if (recorder != null) Record(samples, frames, stereo);
            }
        }

        // The recording keeps the receiver's own sample rate: a sixth of the size of the 48 kHz output.
        byte[] recBuf = new byte[0];

        void Record(short[] samples, int frames, bool stereo)
        {
            int ch = recorder.WaveFormat.Channels;
            int need = frames * ch * 2;
            if (recBuf.Length < need) recBuf = new byte[need];
            int o = 0;
            for (int f = 0; f < frames; f++)
            {
                short l = stereo ? samples[2 * f] : samples[f];
                short r = stereo ? samples[2 * f + 1] : l;
                if (ch == 1) { short m = (short)((l + r) / 2); recBuf[o++] = (byte)m; recBuf[o++] = (byte)(m >> 8); }
                else { recBuf[o++] = (byte)l; recBuf[o++] = (byte)(l >> 8); recBuf[o++] = (byte)r; recBuf[o++] = (byte)(r >> 8); }
            }
            try { recorder.Write(recBuf, 0, need); }
            catch (Exception e) { StopRecordingLocked(); Problem?.Invoke("Recording stopped: " + e.Message); }
        }

        const double Target = 0.35;   // seconds kept queued

        public int Read(byte[] buffer, int offset, int bytes)
        {
            int frames = bytes / 4;
            lock (gate)
            {
                int cap = ring.Length / 2;
                // Nudge the speed by up to half a percent to keep the queue at its target.
                double fill = count / inRate;
                double adjust = Math.Max(-0.005, Math.Min(0.005, (fill - Target) * 0.01));
                double step = inRate / OutRate * (1 + adjust);
                float vol = Volume;
                for (int i = 0; i < frames; i++)
                {
                    float l, r;
                    if (buffering || count < 2)
                    {
                        if (!buffering) buffering = true;   // ran dry: wait for a cushion again
                        // fade to silence rather than click
                        lastL *= 0.995f; lastR *= 0.995f;
                        l = lastL; r = lastR;
                    }
                    else
                    {
                        int a = head, b = (head + 1) % cap;
                        float t = (float)pos;
                        l = ring[2 * a] + (ring[2 * b] - ring[2 * a]) * t;
                        r = ring[2 * a + 1] + (ring[2 * b + 1] - ring[2 * a + 1]) * t;
                        lastL = l; lastR = r;
                        pos += step;
                        while (pos >= 1 && count > 1) { pos -= 1; head = (head + 1) % cap; count--; }
                    }
                    float al = Math.Abs(l), ar = Math.Abs(r);
                    if (al > peak) peak = al;
                    if (ar > peak) peak = ar;
                    WriteSample(buffer, offset + 4 * i, l * vol);
                    WriteSample(buffer, offset + 4 * i + 2, r * vol);
                }
            }
            return frames * 4;
        }

        static void WriteSample(byte[] b, int at, float v)
        {
            int s = (int)Math.Round(v * 32767);
            if (s > 32767) s = 32767; else if (s < -32768) s = -32768;
            b[at] = (byte)s; b[at + 1] = (byte)(s >> 8);
        }

        // ---------- recording what is received (before the volume control) ----------

        public void StartRecording(string path, bool stereo)
        {
            lock (gate)
            {
                StopRecordingLocked();
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                recorder = new WaveFileWriter(path, new WaveFormat((int)Math.Round(inRate), 16, stereo ? 2 : 1));
                RecordingPath = path;
            }
        }

        public TimeSpan RecordingLength { get { lock (gate) return recorder != null ? recorder.TotalTime : TimeSpan.Zero; } }

        public string StopRecording()
        {
            lock (gate) { var p = RecordingPath; StopRecordingLocked(); return p; }
        }

        void StopRecordingLocked()
        {
            try { recorder?.Dispose(); } catch { }
            recorder = null;
            RecordingPath = null;
        }

        public bool Recording { get { lock (gate) return recorder != null; } }

        public void Dispose()
        {
            Stop();
            lock (gate) StopRecordingLocked();
        }
    }
}
