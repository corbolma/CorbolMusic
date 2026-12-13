// Uscita audio WASAPI (modalità condivisa, a eventi) e motore audio: sintetizzatore SoundFont + sequenza.
// La sequenza è suonata dentro il thread audio con precisione al campione: gli eventi MIDI cadono esattamente
// nel punto giusto del buffer. I messaggi "immediati" (anteprima delle note, in futuro la tastiera MIDI)
// entrano da una coda all'inizio di ogni buffer.
// Sound: scelta del suono (GeneralUser GS, SoundFont personale, uscita MIDI) e download di GeneralUser GS.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace CorbolMusic
{
    // ---------------- WASAPI ----------------

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCo { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long def, out long min);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioRenderClient
    {
        [PreserveSig] int GetBuffer(uint frames, out IntPtr data);
        [PreserveSig] int ReleaseBuffer(uint frames, int flags);
    }

    class AudioOut
    {
        public int Rate { get; private set; }
        public double LatencyMs { get; private set; }
        public string Error { get; private set; }
        readonly Action<float[], float[], int> render;
        Thread thread;
        volatile bool stop;
        readonly ManualResetEvent ready = new ManualResetEvent(false);

        [DllImport("avrt.dll", CharSet = CharSet.Unicode)] static extern IntPtr AvSetMmThreadCharacteristics(string task, ref int index);

        AudioOut(Action<float[], float[], int> render) { this.render = render; }

        // Avvia l'uscita sul dispositivo predefinito; null se non è possibile (Error dice perché)
        public static AudioOut Start(Action<float[], float[], int> render, out string error)
        {
            var o = new AudioOut(render);
            o.thread = new Thread(o.Run) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "CorbolMusic audio" };
            o.thread.SetApartmentState(ApartmentState.MTA);
            o.thread.Start();
            o.ready.WaitOne(5000);
            error = o.Error;
            if (o.Error != null || o.Rate == 0) { o.Stop(); if (error == null) error = "WASAPI timeout"; return null; }
            return o;
        }

        public void Stop()
        {
            stop = true;
            if (thread != null && thread != Thread.CurrentThread) thread.Join(2000);
        }

        void Run()
        {
            IAudioClient ac = null;
            IntPtr fmt = IntPtr.Zero;
            try
            {
                int idx = 0;
                try { AvSetMmThreadCharacteristics("Pro Audio", ref idx); } catch { }
                var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo();
                IMMDevice dev;
                Check(en.GetDefaultAudioEndpoint(0, 1, out dev), L.T("nessun dispositivo audio", "no audio device"));
                var iid = typeof(IAudioClient).GUID;
                object o;
                Check(dev.Activate(ref iid, 23, IntPtr.Zero, out o), "Activate");
                ac = (IAudioClient)o;
                Check(ac.GetMixFormat(out fmt), "GetMixFormat");
                int tag = Marshal.ReadInt16(fmt, 0), channels = Marshal.ReadInt16(fmt, 2), rate = Marshal.ReadInt32(fmt, 4), bits = Marshal.ReadInt16(fmt, 14);
                bool isFloat = tag == 3;
                if (tag == unchecked((short)0xFFFE))
                {
                    var sub = new byte[16];
                    Marshal.Copy(fmt + 24, sub, 0, 16);
                    isFloat = new Guid(sub) == new Guid("00000003-0000-0010-8000-00aa00389b71");
                }
                if (!(isFloat && bits == 32) && bits != 16) throw new Exception(L.F("formato audio non supportato ({0} bit)", "unsupported audio format ({0} bit)", bits));
                Check(ac.Initialize(0, 0x00040000, 300000, 0, fmt, IntPtr.Zero), "Initialize");
                var ev = new AutoResetEvent(false);
                Check(ac.SetEventHandle(ev.SafeWaitHandle.DangerousGetHandle()), "SetEventHandle");
                uint bufFrames;
                Check(ac.GetBufferSize(out bufFrames), "GetBufferSize");
                var riid = typeof(IAudioRenderClient).GUID;
                object rc;
                Check(ac.GetService(ref riid, out rc), "GetService");
                var client = (IAudioRenderClient)rc;
                long lat;
                ac.GetStreamLatency(out lat);
                Rate = rate;
                LatencyMs = lat / 10000.0 + bufFrames * 1000.0 / rate / 2;
                var left = new float[bufFrames];
                var right = new float[bufFrames];
                var fbuf = isFloat ? new float[bufFrames * channels] : null;
                var sbuf = isFloat ? null : new short[bufFrames * channels];
                Check(ac.Start(), "Start");
                ready.Set();
                while (!stop)
                {
                    ev.WaitOne(200);
                    uint pad;
                    if (ac.GetCurrentPadding(out pad) != 0) break;
                    int avail = (int)(bufFrames - pad);
                    if (avail <= 0) continue;
                    render(left, right, avail);
                    IntPtr data;
                    if (client.GetBuffer((uint)avail, out data) != 0) break;
                    if (isFloat)
                    {
                        Array.Clear(fbuf, 0, avail * channels);
                        for (int i = 0; i < avail; i++)
                        {
                            fbuf[i * channels] = left[i];
                            if (channels > 1) fbuf[i * channels + 1] = right[i];
                        }
                        Marshal.Copy(fbuf, 0, data, avail * channels);
                    }
                    else
                    {
                        Array.Clear(sbuf, 0, avail * channels);
                        for (int i = 0; i < avail; i++)
                        {
                            sbuf[i * channels] = ToShort(left[i]);
                            if (channels > 1) sbuf[i * channels + 1] = ToShort(right[i]);
                        }
                        Marshal.Copy(sbuf, 0, data, avail * channels);
                    }
                    client.ReleaseBuffer((uint)avail, 0);
                }
                ac.Stop();
            }
            catch (Exception ex)
            {
                Error = L.T("Audio non disponibile:", "Audio not available:") + " " + ex.Message;
                ready.Set();
            }
            finally
            {
                if (fmt != IntPtr.Zero) Marshal.FreeCoTaskMem(fmt);
            }
        }

        static short ToShort(float v)
        {
            int s = (int)(v * 32767);
            return (short)(s > 32767 ? 32767 : s < -32768 ? -32768 : s);
        }

        static void Check(int hr, string what)
        {
            if (hr != 0) throw new Exception(what + " (0x" + hr.ToString("X8") + ")");
        }
    }

    struct MidiEv
    {
        public double Ms;
        public int Status, D1, D2;
        public MidiEv(double ms, int s, int d1, int d2) { Ms = ms; Status = s; D1 = d1; D2 = d2; }
    }

    // ---------------- motore ----------------

    class AudioEngine
    {
        static AudioEngine current;
        static readonly object gate = new object();
        public readonly string SoundFontPath;
        Synth synth;
        readonly AudioOut output;
        readonly ConcurrentQueue<MidiEv> queue = new ConcurrentQueue<MidiEv>();
        readonly object seqLock = new object();
        MidiEv[] seq;
        int seqIdx;
        long samplePos, seqStart;
        double seqFrom, seqEnd;
        volatile bool seqActive;
        Action seqEnded;
        public const float MasterGain = 1.6f;   // calibrato: un brano pieno arriva a circa -4 dBFS

        AudioEngine(string path, SoundFont sf, AudioOut placeholder)
        {
            SoundFontPath = path;
            string err;
            output = AudioOut.Start(Render, out err);
            if (output == null) throw new Exception(err);
            synth = new Synth(sf, output.Rate);
        }

        // Motore per il SoundFont indicato (lo carica la prima volta); null con l'errore se non è possibile
        public static AudioEngine Get(string sf2, out string error)
        {
            error = null;
            lock (gate)
            {
                if (current != null && string.Equals(current.SoundFontPath, sf2, StringComparison.OrdinalIgnoreCase)) return current;
                if (current != null) { current.output.Stop(); current = null; }
                try
                {
                    var sf = SoundFont.Load(sf2);
                    current = new AudioEngine(sf2, sf, null);
                    return current;
                }
                catch (Exception ex) { error = ex.Message; return null; }
            }
        }

        public static void Shutdown()
        {
            lock (gate) { if (current != null) { current.output.Stop(); current = null; } }
        }

        public void Send(int status, int d1, int d2) { queue.Enqueue(new MidiEv(0, status, d1, d2)); }

        public bool SequenceActive { get { return seqActive; } }

        public double PositionMs
        {
            get
            {
                lock (seqLock) return seqFrom + (samplePos - seqStart) * 1000.0 / output.Rate - output.LatencyMs;
            }
        }

        // Voci che cantano (Canto.cs): si sfumano all'inizio, in voxTo e quando si ferma la musica
        Sung[] vox;
        double voxTo;
        bool voxStop;
        float voxFade;
        float[] fadeBuf = new float[0];

        void MixVox(float[] left, float[] right, int off, int n)
        {
            if (fadeBuf.Length < n) fadeBuf = new float[n];
            double from = seqFrom + (samplePos - seqStart) * 1000.0 / output.Rate;
            float step = 1f / (0.02f * output.Rate);
            for (int i = 0; i < n; i++)
            {
                bool down = voxStop || from + i * 1000.0 / output.Rate >= voxTo - 25;
                voxFade = down ? Math.Max(0, voxFade - step) : Math.Min(1, voxFade + step);
                fadeBuf[i] = voxFade;
            }
            foreach (var v in vox) Canto.Mix(v, left, right, off, n, from, output.Rate, fadeBuf);
            if (voxStop && voxFade <= 0) vox = null;
        }

        public void PlaySequence(MidiEv[] events, double fromMs, double endMs, Action ended, Sung[] sung = null, double sungTo = double.MaxValue)
        {
            lock (seqLock)
            {
                vox = sung; voxTo = sungTo; voxStop = false; voxFade = 0;
                seq = events;
                seqIdx = 0;
                seqFrom = fromMs;
                seqEnd = endMs;
                seqStart = samplePos;
                seqEnded = ended;
                seqActive = true;
            }
        }

        public void StopSequence()
        {
            lock (seqLock) { seqActive = false; seq = null; voxStop = true; }
            for (int c = 0; c < 16; c++) { Send(0xB0 | c, 64, 0); Send(0xB0 | c, 123, 0); }
        }

        float[] tl = new float[0], tr = new float[0];

        void Render(float[] left, float[] right, int n)
        {
            if (synth == null) { Array.Clear(left, 0, n); Array.Clear(right, 0, n); return; }
            MidiEv m;
            while (queue.TryDequeue(out m)) synth.Midi(m.Status, m.D1, m.D2);
            Action ended = null;
            lock (seqLock)
            {
                int done = 0;
                while (done < n)
                {
                    int chunk = n - done;
                    if (seqActive && seq != null)
                    {
                        // eventi che cadono in questo pezzo di buffer
                        while (seqIdx < seq.Length)
                        {
                            long at = seqStart + (long)Math.Round((seq[seqIdx].Ms - seqFrom) * output.Rate / 1000.0);
                            if (at > samplePos) { chunk = (int)Math.Min(chunk, at - samplePos); break; }
                            var e = seq[seqIdx++];
                            synth.Midi(e.Status, e.D1, e.D2);
                        }
                        double nowMs = seqFrom + (samplePos - seqStart) * 1000.0 / output.Rate;
                        if (seqIdx >= seq.Length && nowMs >= seqEnd)
                        {
                            seqActive = false;
                            ended = seqEnded;
                        }
                    }
                    synth.Render(left, right, done, chunk);
                    if (vox != null) MixVox(left, right, done, chunk);
                    done += chunk;
                    samplePos += chunk;
                }
            }
            for (int i = 0; i < n; i++) { left[i] = Limit(left[i] * MasterGain); right[i] = Limit(right[i] * MasterGain); }
            if (ended != null) ThreadPool.QueueUserWorkItem(delegate { ended(); });
        }

        // Limitatore morbido: lineare fino a 0,8, poi compresso verso 1
        public static float Limit(float x)
        {
            float a = Math.Abs(x);
            if (a <= 0.8f) return x;
            float y = 0.8f + 0.2f * (float)Math.Tanh((a - 0.8f) / 0.2f);
            return x < 0 ? -y : y;
        }

        // Rendering "offline" in un file WAV a 16 bit, o MP3 se il nome finisce in .mp3 (stesso suono della riproduzione)
        public static void RenderWav(string path, string sf2, MidiEv[] events, double endMs, Action<double> progress, CancellationToken cancel, List<Sung> sung = null)
        {
            const int rate = 44100;
            var syn = new Synth(SoundFont.Load(sf2), rate);
            long total = (long)((endMs + 3000) * rate / 1000);
            var outL = new float[total];
            var outR = new float[total];
            int idx = 0;
            long pos = 0;
            const int block = 512;
            while (pos < total)
            {
                if (cancel.IsCancellationRequested) return;
                while (idx < events.Length && (long)(events[idx].Ms * rate / 1000) <= pos) { var e = events[idx++]; syn.Midi(e.Status, e.D1, e.D2); }
                int n = (int)Math.Min(block, total - pos);
                if (idx < events.Length) n = (int)Math.Max(1, Math.Min(n, (long)(events[idx].Ms * rate / 1000) - pos));
                syn.Render(outL, outR, (int)pos, n);
                if (sung != null) foreach (var v in sung) Canto.Mix(v, outL, outR, (int)pos, n, pos * 1000.0 / rate, rate, null);
                pos += n;
                if (progress != null && (pos / block) % 200 == 0) progress((double)pos / total);
            }
            float peak = 0;
            for (long i = 0; i < total; i++) peak = Math.Max(peak, Math.Max(Math.Abs(outL[i] * MasterGain), Math.Abs(outR[i] * MasterGain)));
            // i file esportati si normalizzano a -1 dBFS (al massimo +12 dB)
            float k = MasterGain * (peak > 0 ? Math.Min(0.89f / peak, 4f) : 1f);
            bool mp3 = path.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase);
            try
            {
                using (var mw = mp3 ? new Mp3Writer(path, rate) : null)
                using (var w = mp3 ? null : new BinaryWriter(File.Create(path)))
                {
                    if (w != null)
                    {
                        int bytes = (int)(total * 4);
                        w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + bytes); w.Write(Encoding.ASCII.GetBytes("WAVE"));
                        w.Write(Encoding.ASCII.GetBytes("fmt ")); w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(rate); w.Write(rate * 4); w.Write((short)4); w.Write((short)16);
                        w.Write(Encoding.ASCII.GetBytes("data")); w.Write(bytes);
                    }
                    var buf = new byte[4 * 4096];
                    long i0 = 0;
                    while (i0 < total)
                    {
                        int cnt = (int)Math.Min(4096, total - i0), b = 0;
                        for (int i = 0; i < cnt; i++)
                        {
                            short l = Clip(outL[i0 + i] * k), r = Clip(outR[i0 + i] * k);
                            buf[b++] = (byte)l; buf[b++] = (byte)(l >> 8); buf[b++] = (byte)r; buf[b++] = (byte)(r >> 8);
                        }
                        if (mw != null) mw.Write(buf, b); else w.Write(buf, 0, b);
                        i0 += cnt;
                    }
                    if (mw != null) mw.Finish();
                }
            }
            catch { if (mp3) try { File.Delete(path); } catch { } throw; }   // niente MP3 a metà
        }

        static short Clip(float v)
        {
            int s = (int)Math.Round(v * 32767);
            return (short)(s > 32767 ? 32767 : s < -32768 ? -32768 : s);
        }
    }

    // ---------------- scelta del suono ----------------

    static class Sound
    {
        public const string GeneralUser = "gm", Custom = "sf2", MidiDevice = "midi";
        // GeneralUser GS v2.0.3 di S. Christian Collins (licenza libera, anche commerciale), fissato a un commit preciso
        public const string GmUrl = "https://raw.githubusercontent.com/mrbumpy409/GeneralUser-GS/97049183643d5fc5a9322a69c5b09efb667c6c3a/GeneralUser-GS.sf2";
        public const string GmSha256 = "9575028c7a1f589f5770fccc8cff2734566af40cd26ed836944e9a5152688cfe";
        public const long GmSize = 32319396;
        public const string GmPage = "https://www.schristiancollins.com/generaluser";

        public static string Mode { get { return Settings.Get("sound", GeneralUser); } set { Settings.Set("sound", value); } }
        public static string CustomPath { get { return Settings.Get("sound.sf2", ""); } set { Settings.Set("sound.sf2", value); } }
        public static string MidiDeviceName { get { return Settings.Get("midi.out", ""); } set { Settings.Set("midi.out", value); } }

        public static string Folder { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CorbolMusic", "soundfonts"); } }
        public static string GmPath { get { return Path.Combine(Folder, "GeneralUser-GS.sf2"); } }
        public static bool GmInstalled { get { try { return new FileInfo(GmPath).Length == GmSize; } catch { return false; } } }

        // SoundFont da usare ora, o null (= uscita MIDI)
        public static string ActiveSoundFont
        {
            get
            {
                if (Mode == Custom && File.Exists(CustomPath)) return CustomPath;
                if (Mode == GeneralUser && GmInstalled) return GmPath;
                return null;
            }
        }

        public static string Describe()
        {
            if (Mode == Custom && File.Exists(CustomPath)) return Path.GetFileNameWithoutExtension(CustomPath);
            if (Mode == GeneralUser) return GmInstalled ? "GeneralUser GS" : L.T("GeneralUser GS (da scaricare)", "GeneralUser GS (to download)");
            return MidiDeviceName.Length > 0 ? MidiDeviceName : L.T("MIDI di Windows", "Windows MIDI");
        }

        // Scarica GeneralUser GS e ne verifica lo SHA-256. Bloccante: da un thread in background.
        public static string DownloadGm(Action<long, long> progress, CancellationToken cancel)
        {
            string tmp = GmPath + ".download";
            try
            {
                try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
                Directory.CreateDirectory(Folder);
                var req = (HttpWebRequest)WebRequest.Create(GmUrl);
                req.UserAgent = "CorbolMusic/" + AppVersion.Text;
                req.Timeout = 30000;
                req.ReadWriteTimeout = 60000;
                using (cancel.Register(delegate { try { req.Abort(); } catch { } }))
                using (var resp = req.GetResponse())
                using (var src = resp.GetResponseStream())
                using (var dst = File.Create(tmp))
                using (var sha = SHA256.Create())
                {
                    var buf = new byte[81920];
                    long got = 0;
                    int n;
                    while ((n = src.Read(buf, 0, buf.Length)) > 0)
                    {
                        if (cancel.IsCancellationRequested) throw new OperationCanceledException();
                        dst.Write(buf, 0, n);
                        sha.TransformBlock(buf, 0, n, null, 0);
                        got += n;
                        if (progress != null) progress(got, GmSize);
                    }
                    sha.TransformFinalBlock(new byte[0], 0, 0);
                    string hex = BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
                    if (hex != GmSha256) throw new Exception(L.T("il file scaricato non corrisponde a quello atteso (SHA-256 diverso).", "the downloaded file does not match the expected one (SHA-256 mismatch)."));
                }
                if (File.Exists(GmPath)) File.Delete(GmPath);
                File.Move(tmp, GmPath);
                File.WriteAllText(Path.Combine(Folder, "GeneralUser-GS-LICENSE.txt"),
                    "GeneralUser GS v2.0.3 by S. Christian Collins - " + GmPage + "\r\n" +
                    "License v2.0: you may use GeneralUser GS without restriction for your own music creation, private or commercial,\r\n" +
                    "and in software projects. Full license: https://github.com/mrbumpy409/GeneralUser-GS/blob/main/documentation/LICENSE.txt\r\n");
                return null;
            }
            catch (Exception ex)
            {
                try { File.Delete(tmp); } catch { }
                if (cancel.IsCancellationRequested || ex is OperationCanceledException) return "";
                return ex.Message;
            }
        }
    }
}
