// Base audio: un brano registrato (MP3, MPEG, M4A, WMA, WAV...) da ascoltare e su cui suonare.
//  - Decodifica con Media Foundation di Windows (niente da installare): primo flusso audio del file, anche di un video.
//  - Velocità senza cambiare l'intonazione: WSOLA (finestre di ~43 ms sovrapposte a metà, ognuna spostata di poco
//    dove assomiglia di più al seguito naturale della precedente), in tempo reale: la velocità cambia mentre suona.
//  - Tratto A-B da ripetere a ciclo, tracciato con il mouse sulla forma d'onda.
//  - Legata al brano con la riga "%%corbol-audio <ms> <file>": <ms> è dove inizia la battuta 1 nella registrazione.
//    Con "Segui lo spartito" la base parte insieme a Suona e alla lezione "A tempo", alla stessa velocità.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace CorbolMusic
{
    // ---------------- Media Foundation ----------------

    [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFSourceReader
    {
        [PreserveSig] int GetStreamSelection(uint stream, [MarshalAs(UnmanagedType.Bool)] out bool selected);
        [PreserveSig] int SetStreamSelection(uint stream, [MarshalAs(UnmanagedType.Bool)] bool selected);
        [PreserveSig] int GetNativeMediaType(uint stream, uint index, out IMFMediaType type);
        [PreserveSig] int GetCurrentMediaType(uint stream, out IMFMediaType type);
        [PreserveSig] int SetCurrentMediaType(uint stream, IntPtr reserved, IMFMediaType type);
        [PreserveSig] int SetCurrentPosition(ref Guid format, IntPtr position);
        [PreserveSig] int ReadSample(uint stream, uint flags, out uint actualStream, out uint streamFlags, out long timestamp, out IMFSample sample);
    }

    // IMFAttributes (30 metodi, qui solo quelli che servono al posto giusto) + IMFMediaType
    [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFMediaType
    {
        void _GetItem(); void _GetItemType(); void _CompareItem(); void _Compare();
        [PreserveSig] int GetUINT32(ref Guid key, out int value);
        void _GetUINT64(); void _GetDouble(); void _GetGUID(); void _GetStringLength(); void _GetString(); void _GetAllocatedString();
        void _GetBlobSize(); void _GetBlob(); void _GetAllocatedBlob(); void _GetUnknown(); void _SetItem(); void _DeleteItem(); void _DeleteAllItems();
        [PreserveSig] int SetUINT32(ref Guid key, int value);
        void _SetUINT64(); void _SetDouble();
        [PreserveSig] int SetGUID(ref Guid key, ref Guid value);
    }

    [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFSample
    {
        void _a01(); void _a02(); void _a03(); void _a04(); void _a05(); void _a06(); void _a07(); void _a08(); void _a09(); void _a10();
        void _a11(); void _a12(); void _a13(); void _a14(); void _a15(); void _a16(); void _a17(); void _a18(); void _a19(); void _a20();
        void _a21(); void _a22(); void _a23(); void _a24(); void _a25(); void _a26(); void _a27(); void _a28(); void _a29(); void _a30();
        void _GetSampleFlags(); void _SetSampleFlags(); void _GetSampleTime();
        [PreserveSig] int SetSampleTime(long time);
        void _GetSampleDuration();
        [PreserveSig] int SetSampleDuration(long duration);
        void _GetBufferCount(); void _GetBufferByIndex();
        [PreserveSig] int ConvertToContiguousBuffer(out IMFMediaBuffer buffer);
        [PreserveSig] int AddBuffer(IMFMediaBuffer buffer);
    }

    [ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFMediaBuffer
    {
        [PreserveSig] int Lock(out IntPtr data, out int maxLength, out int currentLength);
        [PreserveSig] int Unlock();
        [PreserveSig] int GetCurrentLength(out int length);
        [PreserveSig] int SetCurrentLength(int length);
    }

    [ComImport, Guid("3137f1cd-fe5e-4805-a5d8-fb477448cb3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFSinkWriter
    {
        [PreserveSig] int AddStream(IMFMediaType type, out uint index);
        [PreserveSig] int SetInputMediaType(uint index, IMFMediaType type, IntPtr encodingParameters);
        [PreserveSig] int BeginWriting();
        [PreserveSig] int WriteSample(uint index, IMFSample sample);
        void _SendStreamTick(); void _PlaceMarker(); void _NotifyEndOfSegment(); void _Flush();
        [PreserveSig] int Close();   // IMFSinkWriter::Finalize
    }

    // File MP3 da PCM 16 bit stereo, con il codificatore MP3 di Windows (Media Foundation, Windows 8 e successivi).
    // Da usare su un thread MTA (es. ThreadPool) o nella versione da console.
    sealed class Mp3Writer : IDisposable
    {
        [DllImport("mfplat.dll")] static extern int MFStartup(int version, int flags);
        [DllImport("mfplat.dll")] static extern int MFShutdown();
        [DllImport("mfplat.dll")] static extern int MFCreateMediaType(out IMFMediaType type);
        [DllImport("mfplat.dll")] static extern int MFCreateSample(out IMFSample sample);
        [DllImport("mfplat.dll")] static extern int MFCreateMemoryBuffer(int maxLength, out IMFMediaBuffer buffer);
        [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] static extern int MFCreateSinkWriterFromURL(string url, IntPtr byteStream, IntPtr attributes, out IMFSinkWriter writer);

        static Guid MajorType = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), Subtype = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        static Guid Audio = new Guid("73647561-0000-0010-8000-00AA00389B71"), Pcm = new Guid("00000001-0000-0010-8000-00AA00389B71"), Mp3 = new Guid("00000055-0000-0010-8000-00AA00389B71");
        static Guid Channels = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a"), SampleRate = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
        static Guid Bits = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669"), BlockAlign = new Guid("322de230-9eeb-43bd-ab7a-ff412251541d");
        static Guid AvgBytes = new Guid("1aab75c8-cfef-451c-ab95-ac034b8e1731");

        readonly int rate;
        IMFSinkWriter w;
        uint stream;
        long frames;
        bool started, closed;

        public Mp3Writer(string path, int rate, int kbps = 256)
        {
            this.rate = rate;
            Check(MFStartup(0x00020070, 0), L.T("Media Foundation non disponibile", "Media Foundation not available"));
            started = true;
            IMFMediaType outT = null, inT = null;
            try
            {
                path = Path.GetFullPath(path);
                if (File.Exists(path)) File.Delete(path);
                Check(MFCreateSinkWriterFromURL(path, IntPtr.Zero, IntPtr.Zero, out w), L.T("non riesco a creare il file MP3", "cannot create the MP3 file"));
                Check(MFCreateMediaType(out outT), "MFCreateMediaType");
                outT.SetGUID(ref MajorType, ref Audio);
                outT.SetGUID(ref Subtype, ref Mp3);
                outT.SetUINT32(ref Channels, 2);
                outT.SetUINT32(ref SampleRate, rate);
                outT.SetUINT32(ref AvgBytes, kbps * 1000 / 8);
                Check(w.AddStream(outT, out stream), L.T("il codificatore MP3 di Windows non è disponibile", "the Windows MP3 encoder is not available"));
                Check(MFCreateMediaType(out inT), "MFCreateMediaType");
                inT.SetGUID(ref MajorType, ref Audio);
                inT.SetGUID(ref Subtype, ref Pcm);
                inT.SetUINT32(ref Channels, 2);
                inT.SetUINT32(ref SampleRate, rate);
                inT.SetUINT32(ref Bits, 16);
                inT.SetUINT32(ref BlockAlign, 4);
                inT.SetUINT32(ref AvgBytes, rate * 4);
                Check(w.SetInputMediaType(stream, inT, IntPtr.Zero), L.T("il codificatore MP3 non accetta l'audio", "the MP3 encoder does not accept the audio"));
                Check(w.BeginWriting(), "BeginWriting");
            }
            catch { Dispose(); throw; }
            finally
            {
                if (outT != null) Marshal.ReleaseComObject(outT);
                if (inT != null) Marshal.ReleaseComObject(inT);
            }
        }

        // len byte di PCM 16 bit stereo interfogliato (4 byte per campione)
        public void Write(byte[] pcm, int len)
        {
            IMFMediaBuffer buf = null;
            IMFSample s = null;
            try
            {
                Check(MFCreateMemoryBuffer(len, out buf), "MFCreateMemoryBuffer");
                IntPtr data; int max, cur;
                Check(buf.Lock(out data, out max, out cur), "Lock");
                Marshal.Copy(pcm, 0, data, len);
                buf.Unlock();
                buf.SetCurrentLength(len);
                Check(MFCreateSample(out s), "MFCreateSample");
                s.AddBuffer(buf);
                long t0 = frames * 10000000L / rate;   // unità di 100 ns
                frames += len / 4;
                s.SetSampleTime(t0);
                s.SetSampleDuration(frames * 10000000L / rate - t0);
                Check(w.WriteSample(stream, s), L.T("errore di codifica MP3", "MP3 encoding error"));
            }
            finally
            {
                if (s != null) Marshal.ReleaseComObject(s);
                if (buf != null) Marshal.ReleaseComObject(buf);
            }
        }

        public void Finish() { Check(w.Close(), L.T("errore di codifica MP3", "MP3 encoding error")); closed = true; }

        public void Dispose()
        {
            if (w != null) { if (!closed) try { w.Close(); } catch { } Marshal.ReleaseComObject(w); w = null; }
            if (started) { MFShutdown(); started = false; }
        }

        static void Check(int hr, string what)
        {
            if (hr < 0) throw new Exception(what + " (0x" + hr.ToString("X8") + ")");
        }
    }

    static class AudioDecoder
    {
        [DllImport("mfplat.dll")] static extern int MFStartup(int version, int flags);
        [DllImport("mfplat.dll")] static extern int MFShutdown();
        [DllImport("mfplat.dll")] static extern int MFCreateMediaType(out IMFMediaType type);
        [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] static extern int MFCreateSourceReaderFromURL(string url, IntPtr attributes, out IMFSourceReader reader);

        static Guid MajorType = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), Subtype = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        static Guid Audio = new Guid("73647561-0000-0010-8000-00AA00389B71"), Float = new Guid("00000003-0000-0010-8000-00AA00389B71");
        static Guid Channels = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a"), SampleRate = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
        static Guid Bits = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
        const uint FirstAudio = 0xFFFFFFFD, AllStreams = 0xFFFFFFFE;
        public const double MaxMinutes = 30;

        public static readonly string[] Extensions = { ".mp3", ".mpeg", ".mpg", ".mp2", ".mp4", ".m4a", ".aac", ".wma", ".wav", ".flac", ".wmv", ".avi", ".mov", ".m4v", ".3gp" };
        public static bool IsAudio(string path) { return Extensions.Contains(Path.GetExtension(path).ToLowerInvariant()); }

        // File -> stereo alla frequenza "rate". Da chiamare su un thread MTA (es. ThreadPool).
        public static void Decode(string path, int rate, out float[] left, out float[] right, Func<bool> cancelled = null)
        {
            Check(MFStartup(0x00020070, 0), L.T("Media Foundation non disponibile", "Media Foundation not available"));
            IMFSourceReader reader = null;
            IMFMediaType want = null, got = null;
            try
            {
                Check(MFCreateSourceReaderFromURL(Path.GetFullPath(path), IntPtr.Zero, out reader), L.T("formato non riconosciuto", "unrecognised format"));
                reader.SetStreamSelection(AllStreams, false);
                Check(reader.SetStreamSelection(FirstAudio, true), L.T("nel file non c'è audio", "there is no audio in the file"));
                Check(MFCreateMediaType(out want), "MFCreateMediaType");
                want.SetGUID(ref MajorType, ref Audio);
                want.SetGUID(ref Subtype, ref Float);
                Check(reader.SetCurrentMediaType(FirstAudio, IntPtr.Zero, want), L.T("non riesco a decodificare l'audio", "cannot decode the audio"));
                Check(reader.GetCurrentMediaType(FirstAudio, out got), "GetCurrentMediaType");
                int ch, sr, bits;
                Check(got.GetUINT32(ref Channels, out ch), "channels");
                Check(got.GetUINT32(ref SampleRate, out sr), "rate");
                if (got.GetUINT32(ref Bits, out bits) != 0) bits = 32;
                if (ch <= 0 || sr <= 0 || bits != 32) throw new Exception(L.T("formato audio inatteso", "unexpected audio format"));
                long maxFrames = (long)(MaxMinutes * 60 * sr);
                var l = new float[sr * 30];
                var r = new float[sr * 30];
                int frames = 0;
                var tmp = new float[0];
                while (true)
                {
                    if (cancelled != null && cancelled()) throw new OperationCanceledException();
                    uint actual, flags;
                    long ts;
                    IMFSample sample;
                    int hr = reader.ReadSample(FirstAudio, 0, out actual, out flags, out ts, out sample);
                    if (hr != 0) throw new Exception(L.T("errore di decodifica", "decoding error") + " (0x" + hr.ToString("X8") + ")");
                    if (sample != null)
                    {
                        IMFMediaBuffer buf;
                        if (sample.ConvertToContiguousBuffer(out buf) == 0)
                        {
                            IntPtr data;
                            int max, len;
                            if (buf.Lock(out data, out max, out len) == 0)
                            {
                                int n = len / 4;
                                if (tmp.Length < n) tmp = new float[n];
                                Marshal.Copy(data, tmp, 0, n);
                                buf.Unlock();
                                int fr = n / ch;
                                if (frames + fr > l.Length)
                                {
                                    if (frames + fr > maxFrames) throw new Exception(L.F("la registrazione è troppo lunga (al massimo {0} minuti)", "the recording is too long (at most {0} minutes)", MaxMinutes));
                                    int size = Math.Max(frames + fr, l.Length * 2);
                                    Array.Resize(ref l, size);
                                    Array.Resize(ref r, size);
                                }
                                for (int i = 0; i < fr; i++)
                                {
                                    float a = tmp[i * ch], b = ch > 1 ? tmp[i * ch + 1] : a;
                                    l[frames + i] = a;
                                    r[frames + i] = b;
                                }
                                frames += fr;
                            }
                            Marshal.ReleaseComObject(buf);
                        }
                        Marshal.ReleaseComObject(sample);
                    }
                    if ((flags & 2) != 0) break;   // fine del flusso
                }
                left = Resample(l, frames, sr, rate);
                right = Resample(r, frames, sr, rate);
            }
            finally
            {
                if (got != null) Marshal.ReleaseComObject(got);
                if (want != null) Marshal.ReleaseComObject(want);
                if (reader != null) Marshal.ReleaseComObject(reader);
                MFShutdown();
            }
        }

        // Interpolazione cubica (Catmull-Rom)
        static float[] Resample(float[] x, int n, int from, int to)
        {
            if (from == to) { var c = new float[n]; Array.Copy(x, c, n); return c; }
            int m = (int)((long)n * to / from);
            var y = new float[m];
            double step = (double)from / to;
            for (int i = 0; i < m; i++)
            {
                double p = i * step;
                int k = (int)p;
                float t = (float)(p - k);
                float x0 = x[Math.Max(0, k - 1)], x1 = x[Math.Min(n - 1, k)], x2 = x[Math.Min(n - 1, k + 1)], x3 = x[Math.Min(n - 1, k + 2)];
                y[i] = x1 + 0.5f * t * (x2 - x0 + t * (2 * x0 - 5 * x1 + 4 * x2 - x3 + t * (3 * (x1 - x2) + x3 - x0)));
            }
            return y;
        }

        static void Check(int hr, string what)
        {
            if (hr != 0) throw new Exception(what + " (0x" + hr.ToString("X8") + ")");
        }
    }

    // ---------------- velocità senza cambiare intonazione ----------------

    class Wsola
    {
        public const int N = 2048, Hop = N / 2, Tol = 480;
        static readonly float[] Win = MakeWin();
        readonly float[] olaL = new float[N], olaR = new float[N];
        readonly float[] outL = new float[Hop], outR = new float[Hop];
        int outPos = Hop;
        double ana;           // posizione nominale (campioni del file) della prossima finestra
        long prev = -1;       // inizio vero della finestra precedente

        static float[] MakeWin()
        {
            var w = new float[N];
            for (int i = 0; i < N; i++) w[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / N));   // Hann periodica: a metà sovrapposizione somma 1
            return w;
        }

        // Ricomincia dal campione "pos" del file
        public void Reset(double pos)
        {
            Array.Clear(olaL, 0, N); Array.Clear(olaR, 0, N);
            outPos = Hop;
            prev = -1;
            ana = pos - Hop;   // la prima finestra completa esce centrata su "pos"
        }

        // Campione del file che si sente adesso (circa)
        public double Position(double speed) { return prev < 0 ? ana + Hop : prev + outPos; }

        public void Render(float[] srcL, float[] srcR, double speed, float[] dl, float[] dr, int at, int n)
        {
            for (int i = 0; i < n; i++)
            {
                if (outPos >= Hop) Step(srcL, srcR, speed);
                dl[at + i] = outL[outPos];
                dr[at + i] = outR[outPos];
                outPos++;
            }
        }

        void Step(float[] sl, float[] sr, double speed)
        {
            long nominal = (long)Math.Round(ana);
            long start = nominal;
            if (prev >= 0)
            {
                long natural = prev + Hop;
                if (Math.Abs(speed - 1) < 1e-6) start = natural;
                else start = BestMatch(sl, sr, natural, nominal);
            }
            int len = sl.Length;
            for (int i = 0; i < N; i++)
            {
                long k = start + i;
                float a = k >= 0 && k < len ? sl[k] : 0, b = k >= 0 && k < len ? sr[k] : 0;
                olaL[i] += a * Win[i];
                olaR[i] += b * Win[i];
            }
            Array.Copy(olaL, outL, Hop); Array.Copy(olaR, outR, Hop);
            Array.Copy(olaL, Hop, olaL, 0, N - Hop); Array.Copy(olaR, Hop, olaR, 0, N - Hop);
            Array.Clear(olaL, N - Hop, Hop); Array.Clear(olaR, N - Hop, Hop);
            outPos = 0;
            prev = start;
            ana += Hop * speed;
        }

        // Inizio della finestra, vicino a "nominal", che continua meglio la forma d'onda dopo "natural"
        static long BestMatch(float[] sl, float[] sr, long natural, long nominal)
        {
            int len = sl.Length;
            if (natural < 0 || natural + Hop >= len || nominal - Tol < 0 || nominal + Tol + Hop >= len) return nominal;
            long best = nominal;
            double bestC = double.MinValue;
            for (int pass = 0; pass < 2; pass++)
            {
                long from = pass == 0 ? nominal - Tol : best - 2, to = pass == 0 ? nominal + Tol : best + 2;
                int stride = pass == 0 ? 3 : 1;
                for (long d = from; d <= to; d += stride)
                {
                    double c = 0, e = 1e-9;
                    for (int i = 0; i < Hop; i += 4)
                    {
                        float x = sl[natural + i] + sr[natural + i], y = sl[d + i] + sr[d + i];
                        c += x * y; e += y * y;
                    }
                    c /= Math.Sqrt(e);
                    if (c > bestC) { bestC = c; best = d; }
                }
            }
            return best;
        }
    }

    // ---------------- lettore ----------------

    class BackingTrack
    {
        static AudioOut output;
        static volatile BackingTrack active;
        static readonly object startLock = new object();

        public readonly string Path;
        public float[] L, R;
        public int Rate;
        public float[] Peaks = new float[0];
        readonly Wsola w = new Wsola();
        readonly object lk = new object();
        bool playing;
        double speed = 1, delay;   // delay: campioni di silenzio prima di partire
        float volume = 0.9f;
        long loopA = -1, loopB = -1;
        public bool LoopOn;
        public event Action Ended;

        BackingTrack(string path) { Path = path; }

        public double DurationMs { get { return L == null ? 0 : L.Length * 1000.0 / Rate; } }
        public bool Playing { get { return playing; } }
        public double Speed { get { return speed; } }
        public double LoopAMs { get { return loopA < 0 ? -1 : loopA * 1000.0 / Rate; } }
        public double LoopBMs { get { return loopB < 0 ? -1 : loopB * 1000.0 / Rate; } }

        // Uscita audio condivisa da tutte le basi: suona quella attiva
        static int OutputRate(out string error)
        {
            lock (startLock)
            {
                error = null;
                if (output == null) output = AudioOut.Start(RenderActive, out error);
                return output == null ? 0 : output.Rate;
            }
        }

        public static void Shutdown()
        {
            lock (startLock) { if (output != null) { output.Stop(); output = null; } }
        }

        static void RenderActive(float[] left, float[] right, int n)
        {
            var t = active;
            if (t == null) { Array.Clear(left, 0, n); Array.Clear(right, 0, n); return; }
            t.Render(left, right, n);
        }

        // Carica (decodifica) il file: lenta, da chiamare fuori dal thread della finestra
        public static BackingTrack Load(string path, Func<bool> cancelled = null)
        {
            string err;
            int rate = OutputRate(out err);
            if (rate == 0) throw new Exception(err ?? "WASAPI");
            var t = new BackingTrack(path) { Rate = rate };
            AudioDecoder.Decode(path, rate, out t.L, out t.R, cancelled);
            if (t.L.Length == 0) throw new Exception(CorbolMusic.L.T("il file non contiene audio", "the file contains no audio"));
            t.MakePeaks(1200);
            return t;
        }

        void MakePeaks(int n)
        {
            var p = new float[n];
            int len = L.Length;
            for (int i = 0; i < n; i++)
            {
                int a = (int)((long)len * i / n), b = (int)((long)len * (i + 1) / n);
                float m = 0;
                for (int k = a; k < b; k += 4) { float v = Math.Abs(L[k]) + Math.Abs(R[k]); if (v > m) m = v; }
                p[i] = m * 0.5f;
            }
            float max = Math.Max(0.05f, p.DefaultIfEmpty(0).Max());
            for (int i = 0; i < n; i++) p[i] = Math.Min(1, p[i] / max);
            Peaks = p;
        }

        // Suona da "fromMs" (anche negativo: prima c'è silenzio) alla velocità indicata
        public void Play(double fromMs, double spd)
        {
            lock (lk)
            {
                speed = Math.Max(0.25, Math.Min(2, spd));
                long pos = (long)Math.Round(fromMs * Rate / 1000.0);
                delay = pos < 0 ? -pos / speed : 0;
                pos = Math.Max(0, Math.Min(L.Length - 1, pos));
                w.Reset(pos);
                playing = true;
            }
            active = this;
            string err;
            OutputRate(out err);
        }

        public void Pause() { lock (lk) playing = false; }

        public void SetSpeed(double spd) { lock (lk) speed = Math.Max(0.25, Math.Min(2, spd)); }
        public void SetVolume(float v) { volume = Math.Max(0, Math.Min(1.5f, v)); }

        public void Seek(double ms)
        {
            lock (lk)
            {
                long pos = (long)Math.Round(Math.Max(0, Math.Min(DurationMs, ms)) * Rate / 1000.0);
                w.Reset(Math.Min(L.Length - 1, pos));
                delay = 0;
                seekPos = pos;
            }
        }
        long seekPos;

        public void SetLoop(double aMs, double bMs)
        {
            lock (lk)
            {
                if (aMs < 0 || bMs <= aMs) { loopA = loopB = -1; return; }
                loopA = (long)(aMs * Rate / 1000.0);
                loopB = (long)(bMs * Rate / 1000.0);
            }
        }

        // Posizione che si sente (ms del file); mentre aspetta di partire è negativa
        public double PositionMs
        {
            get
            {
                lock (lk)
                {
                    if (!playing) return seekPos * 1000.0 / Rate;
                    double lat = output != null ? output.LatencyMs : 0;
                    return (w.Position(speed) - delay * speed) * 1000.0 / Rate - lat * speed;
                }
            }
        }

        void Render(float[] left, float[] right, int n)
        {
            bool ended = false;
            lock (lk)
            {
                if (!playing) { Array.Clear(left, 0, n); Array.Clear(right, 0, n); return; }
                int done = 0;
                if (delay > 0)
                {
                    int d = (int)Math.Min(n, Math.Ceiling(delay));
                    Array.Clear(left, 0, d); Array.Clear(right, 0, d);
                    delay -= d;
                    done = d;
                }
                while (done < n)
                {
                    int chunk = Math.Min(256, n - done);
                    w.Render(L, R, speed, left, right, done, chunk);
                    done += chunk;
                    double pos = w.Position(speed);
                    if (LoopOn && loopB > loopA && loopA >= 0 && pos >= loopB) w.Reset(loopA);
                    else if (pos >= L.Length + Wsola.N) { playing = false; seekPos = 0; ended = true; Array.Clear(left, done, n - done); Array.Clear(right, done, n - done); break; }
                }
                if (!ended) seekPos = (long)Math.Max(0, w.Position(speed));
                float v = volume;
                for (int i = 0; i < n; i++) { left[i] = AudioEngine.Limit(left[i] * v); right[i] = AudioEngine.Limit(right[i] * v); }
            }
            if (ended) { var e = Ended; if (e != null) ThreadPool.QueueUserWorkItem(delegate { e(); }); }
        }

        // Rendering "offline" (test da riga di comando): da fromMs per durMs alla velocità indicata
        public static void RenderWav(string inPath, string outPath, double spd, double fromMs, double durMs)
        {
            var t = new BackingTrack(inPath) { Rate = 44100 };
            AudioDecoder.Decode(inPath, 44100, out t.L, out t.R);
            if (durMs <= 0) durMs = (t.DurationMs - fromMs) / spd;
            int frames = (int)(durMs * 44100 / 1000);
            var w = new Wsola();
            w.Reset(fromMs * 44.1);
            var l = new float[frames];
            var r = new float[frames];
            w.Render(t.L, t.R, spd, l, r, 0, frames);
            using (var f = new BinaryWriter(File.Create(outPath)))
            {
                int bytes = frames * 4;
                f.Write(Encoding.ASCII.GetBytes("RIFF")); f.Write(36 + bytes); f.Write(Encoding.ASCII.GetBytes("WAVE"));
                f.Write(Encoding.ASCII.GetBytes("fmt ")); f.Write(16); f.Write((short)1); f.Write((short)2); f.Write(44100); f.Write(44100 * 4); f.Write((short)4); f.Write((short)16);
                f.Write(Encoding.ASCII.GetBytes("data")); f.Write(bytes);
                for (int i = 0; i < frames; i++)
                {
                    f.Write((short)Math.Max(-32768, Math.Min(32767, (int)(l[i] * 32767))));
                    f.Write((short)Math.Max(-32768, Math.Min(32767, (int)(r[i] * 32767))));
                }
            }
            Console.WriteLine("decoded " + Path_(inPath) + ": " + (t.DurationMs / 1000).ToString("0.0", CultureInfo.InvariantCulture) + " s, rendered " + frames + " frames at " + (spd * 100) + "%");
        }

        static string Path_(string p) { return System.IO.Path.GetFileName(p); }
    }

    // ---------------- forma d'onda con posizione e tratto A-B ----------------

    class TrackView : Control
    {
        public BackingTrack Track;
        public double Position, Offset = -1;    // ms
        public string Message;                  // "Carico..." o un errore
        public event Action<double> SeekRequested;
        public event Action<double, double> LoopSelected;   // a, b in ms; (-1, -1) = niente tratto
        int downX = -1;
        bool dragging;
        double dragA, dragB = -1;

        static readonly Color Wave = Color.FromArgb(196, 181, 253), Played = Color.FromArgb(124, 58, 237), Loop = Color.FromArgb(60, 22, 163, 74), Head = Color.FromArgb(30, 30, 30), Bar1 = Color.FromArgb(22, 163, 74);

        public TrackView()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Color.FromArgb(250, 250, 252);
            Cursor = Cursors.Hand;
        }

        double MsAt(int x) { return Track == null || Width <= 0 ? 0 : Math.Max(0, Math.Min(1, (double)x / Width)) * Track.DurationMs; }
        int XOf(double ms) { return Track == null || Track.DurationMs <= 0 ? 0 : (int)Math.Round(ms / Track.DurationMs * Width); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            if (Track == null)
            {
                if (Message != null) TextRenderer.DrawText(g, Message, Font, ClientRectangle, Color.DimGray, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
                return;
            }
            double a = dragging ? Math.Min(dragA, dragB) : Track.LoopAMs, b = dragging ? Math.Max(dragA, dragB) : Track.LoopBMs;
            if (a >= 0 && b > a)
                using (var br = new SolidBrush(Track.LoopOn || dragging ? Loop : Color.FromArgb(25, 22, 163, 74))) g.FillRectangle(br, XOf(a), 0, Math.Max(1, XOf(b) - XOf(a)), Height);
            var pk = Track.Peaks;
            int mid = Height / 2, head = XOf(Position);
            using (var pw = new Pen(Wave))
            using (var pp = new Pen(Played))
                for (int x = 0; x < Width; x++)
                {
                    int i = pk.Length == 0 ? 0 : Math.Min(pk.Length - 1, x * pk.Length / Math.Max(1, Width));
                    int h = pk.Length == 0 ? 0 : Math.Max(1, (int)(pk[i] * (Height / 2 - 2)));
                    g.DrawLine(x < head ? pp : pw, x, mid - h, x, mid + h);
                }
            if (Offset >= 0)
                using (var pb = new Pen(Bar1, 2))
                {
                    int x = XOf(Offset);
                    g.DrawLine(pb, x, 0, x, Height);
                    g.FillPolygon(Brushes.Green, new[] { new Point(x, 0), new Point(x + 7, 3), new Point(x, 7) });
                }
            using (var ph = new Pen(Head, 2)) g.DrawLine(ph, head, 0, head, Height);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (Track == null) return;
            if (e.Button == MouseButtons.Right) { if (LoopSelected != null) LoopSelected(-1, -1); Invalidate(); return; }
            downX = e.X;
            dragA = MsAt(e.X);
            dragB = -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (downX < 0 || Track == null) return;
            if (!dragging && Math.Abs(e.X - downX) > 4) dragging = true;
            if (dragging) { dragB = MsAt(e.X); Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (downX < 0 || Track == null) return;
            if (dragging) { if (LoopSelected != null) LoopSelected(Math.Min(dragA, dragB), Math.Max(dragA, dragB)); }
            else if (SeekRequested != null) SeekRequested(MsAt(e.X));
            downX = -1;
            dragging = false;
            Invalidate();
        }
    }

    // ---------------- nella finestra ----------------

    partial class MainForm
    {
        const string TrackDirective = "%%corbol-audio";
        readonly Panel trackPanel = new Panel();
        readonly ToolStrip trackStrip = new ToolStrip();
        ToolStripControlHost trackHost;
        readonly TrackView trackView = new TrackView();
        readonly ToolStripButton tkPlay = new ToolStripButton(), tkLoop = new ToolStripButton { CheckOnClick = true }, tkSync = new ToolStripButton { CheckOnClick = true }, tkCut = new ToolStripButton(), tkClose = new ToolStripButton();
        readonly ToolStripSplitButton tkBar1 = new ToolStripSplitButton();
        readonly ToolStripLabel tkName = new ToolStripLabel(), tkTime = new ToolStripLabel();
        readonly ToolStripComboBox tkSpeed = new ToolStripComboBox(), tkVol = new ToolStripComboBox();
        readonly System.Windows.Forms.Timer trackTimer = new System.Windows.Forms.Timer { Interval = 50 };
        static readonly int[] TrackSpeeds = { 50, 60, 70, 75, 80, 85, 90, 95, 100, 110, 120 };
        static readonly int[] TrackVolumes = { 0, 25, 50, 75, 100, 125 };
        BackingTrack track;                 // base del brano attivo (decodificata)
        string trackPath;                   // file della riga %%corbol-audio del brano attivo, o null
        double trackOffset;                 // ms della registrazione dove inizia la battuta 1
        bool trackFollowing;                // partita con lo spartito (Suona o lezione): si ferma con lui
        int trackLoadId;
        readonly Dictionary<string, BackingTrack> trackCache = new Dictionary<string, BackingTrack>(StringComparer.OrdinalIgnoreCase);

        void BuildTrack()
        {
            trackPanel.Dock = DockStyle.Top;
            trackPanel.Height = S(38);
            trackPanel.BackColor = Color.FromArgb(245, 243, 255);
            trackPanel.Visible = false;
            // una sola barra: la forma d'onda prende lo spazio che resta tra i pulsanti
            trackStrip.Dock = DockStyle.Fill;
            trackStrip.GripStyle = ToolStripGripStyle.Hidden;
            trackStrip.RenderMode = ToolStripRenderMode.System;
            trackStrip.BackColor = trackPanel.BackColor;
            trackStrip.CanOverflow = false;
            trackStrip.LayoutStyle = ToolStripLayoutStyle.HorizontalStackWithOverflow;
            trackStrip.Padding = new Padding(S(4), S(3), S(4), 0);
            trackView.Size = new Size(S(200), S(26));
            trackHost = new ToolStripControlHost(trackView) { AutoSize = false, Size = trackView.Size, Margin = new Padding(S(4), S(2), S(4), S(2)) };

            tkName.Font = new Font("Segoe UI Semibold", 9f);
            tkName.ForeColor = Color.FromArgb(124, 58, 237);
            tkName.AutoSize = false;
            tkName.Width = S(150);
            tkName.TextAlign = ContentAlignment.MiddleLeft;
            tkPlay.DisplayStyle = ToolStripItemDisplayStyle.Image;
            tkPlay.Click += delegate { TrackToggle(); };
            tkTime.AutoSize = false;
            tkTime.Width = S(92);
            tkSpeed.DropDownStyle = ComboBoxStyle.DropDownList;
            tkSpeed.AutoSize = false;
            tkSpeed.Width = S(60);
            foreach (int sp in TrackSpeeds) tkSpeed.Items.Add(sp + "%");
            tkSpeed.SelectedIndex = Math.Max(0, Array.IndexOf(TrackSpeeds, Settings.Get("track.speed", 100)));
            tkSpeed.SelectedIndexChanged += delegate
            {
                Settings.Set("track.speed", TrackSpeeds[Math.Max(0, tkSpeed.SelectedIndex)]);
                if (track != null && track.Playing && !trackFollowing) track.SetSpeed(TrackSpeed);
            };
            tkVol.DropDownStyle = ComboBoxStyle.DropDownList;
            tkVol.AutoSize = false;
            tkVol.Width = S(64);
            foreach (int v in TrackVolumes) tkVol.Items.Add("🔊 " + v + "%");
            tkVol.SelectedIndex = Math.Max(0, Array.IndexOf(TrackVolumes, Settings.Get("track.volume", 75)));
            tkVol.SelectedIndexChanged += delegate { Settings.Set("track.volume", TrackVolumes[Math.Max(0, tkVol.SelectedIndex)]); ApplyTrackVolume(); };
            tkLoop.Checked = Settings.Get("track.loop", true);
            tkLoop.CheckedChanged += delegate { Settings.Set("track.loop", tkLoop.Checked); if (track != null) track.LoopOn = tkLoop.Checked; trackView.Invalidate(); };
            tkBar1.ButtonClick += delegate { TrackSetBar1(); };
            tkBar1.DropDownItems.Add("−100 ms", null, delegate { TrackNudge(-100); });
            tkBar1.DropDownItems.Add("−20 ms", null, delegate { TrackNudge(-20); });
            tkBar1.DropDownItems.Add("+20 ms", null, delegate { TrackNudge(20); });
            tkBar1.DropDownItems.Add("+100 ms", null, delegate { TrackNudge(100); });
            tkSync.Checked = Settings.Get("track.sync", true);
            tkSync.CheckedChanged += delegate { Settings.Set("track.sync", tkSync.Checked); UpdateTrackUi(); };
            tkCut.DisplayStyle = ToolStripItemDisplayStyle.Image;
            tkCut.Image = Glyphs.Make('\uE8C6', S(18), Color.FromArgb(124, 58, 237));
            tkCut.Click += delegate { if (track != null) ShowAudioEdit(track.Path); };
            tkClose.Text = "✕";
            tkClose.Click += delegate { TrackRemove(); };
            trackStrip.Items.AddRange(new ToolStripItem[] { tkName, tkPlay, trackHost, tkTime, tkSpeed, tkVol, tkLoop, new ToolStripSeparator(), tkBar1, tkSync, new ToolStripSeparator(), tkCut, tkClose });
            trackPanel.Controls.Add(trackStrip);
            trackStrip.Resize += delegate { FitTrackView(); };
            trackStrip.ItemAdded += delegate { FitTrackView(); };
            leftSplit.Panel1.Controls.Add(trackPanel);

            trackView.SeekRequested += ms =>
            {
                if (track == null) return;
                if (track.Playing && !trackFollowing) track.Play(ms, TrackSpeed);
                else track.Seek(ms);
                trackView.Position = ms;
                UpdateTrackUi();
            };
            trackView.LoopSelected += (a, b) =>
            {
                if (track == null) return;
                track.SetLoop(a, b);
                if (a >= 0 && !tkLoop.Checked) tkLoop.Checked = true;
                if (a >= 0 && !trackFollowing) { track.Play(a, TrackSpeed); }
                UpdateTrackUi();
            };
            trackTimer.Tick += delegate { TrackTick(); };
            FormClosed += delegate { trackTimer.Stop(); BackingTrack.Shutdown(); };
        }

        void FitTrackView()
        {
            if (trackHost == null) return;
            int others = 0;
            foreach (ToolStripItem it in trackStrip.Items)
                if (it != trackHost && it.Available) others += it.Width + it.Margin.Horizontal;
            int w = Math.Max(S(60), trackStrip.DisplayRectangle.Width - others - trackHost.Margin.Horizontal - S(6));
            if (trackHost.Width != w) trackHost.Size = new Size(w, S(26));
        }

        void ApplyTrackTexts()
        {
            tkLoop.Text = "↻ A-B";
            tkLoop.ToolTipText = L.T("Ripeti il tratto A-B: trascina sulla forma d'onda per sceglierlo, tasto destro per toglierlo", "Loop the A-B section: drag on the waveform to choose it, right-click to clear it");
            tkBar1.Text = "⌖ " + L.T("Battuta 1", "Bar 1");
            tkBar1.ToolTipText = L.T("Segna qui l'inizio della battuta 1 dello spartito: premi mentre la base suona, sull'attacco del brano (la freccia regola di qualche ms)",
                                     "Mark the start of bar 1 of the score here: press while the track plays, on the first beat of the tune (the arrow fine-tunes by a few ms)");
            tkSync.Text = "🔗 " + L.T("Segui lo spartito", "Follow the score");
            tkSync.ToolTipText = L.T("La base parte insieme a «Suona» e alla lezione «A tempo», dalla stessa battuta e alla stessa velocità. Il tempo (♩) del brano deve essere quello della registrazione.",
                                     "The track starts with “Play” and with the “In time” lesson, from the same bar and at the same speed. The tune's tempo (♩) must match the recording.");
            tkSpeed.ToolTipText = L.T("Velocità della base (l'intonazione non cambia)", "Track speed (the pitch does not change)");
            tkVol.ToolTipText = L.T("Volume della base", "Track volume");
            tkCut.ToolTipText = L.T("Taglia e unisci: apri la registrazione nel montaggio audio", "Cut and join: open the recording in the audio editor");
            tkClose.ToolTipText = L.T("Togli la base audio da questo brano", "Remove the backing track from this tune");
            UpdateTrackUi();
            FitTrackView();
        }

        double TrackSpeed { get { return TrackSpeeds[Math.Max(0, tkSpeed.SelectedIndex)] / 100.0; } }
        bool TrackSynced { get { return track != null && tkSync.Checked; } }

        void ApplyTrackVolume()
        {
            if (track != null) track.SetVolume(TrackVolumes[Math.Max(0, tkVol.SelectedIndex)] / 100f);
        }

        // ---------- la riga %%corbol-audio nel testo ----------

        static bool ReadTrackLine(string text, out double offset, out string file)
        {
            offset = 0; file = null;
            foreach (var raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (!line.StartsWith(TrackDirective, StringComparison.OrdinalIgnoreCase)) continue;
                string rest = line.Substring(TrackDirective.Length).Trim();
                int sp = rest.IndexOf(' ');
                if (sp < 0) return false;
                if (!double.TryParse(rest.Substring(0, sp), NumberStyles.Float, CultureInfo.InvariantCulture, out offset)) offset = 0;
                file = rest.Substring(sp + 1).Trim().Trim('"');
                return file.Length > 0;
            }
            return false;
        }

        static string WithTrackLine(string text, string file, double offset)
        {
            var lines = text.Replace("\r\n", "\n").Split('\n').Where(l => !l.Trim().StartsWith(TrackDirective, StringComparison.OrdinalIgnoreCase)).ToList();
            if (file != null)
            {
                int at = lines.FindIndex(l => l.TrimStart().StartsWith("X:"));
                lines.Insert(at + 1, TrackDirective + " " + ((int)Math.Round(offset)).ToString(CultureInfo.InvariantCulture) + " " + file);
            }
            return string.Join("\n", lines);
        }

        string TrackFull(string file)
        {
            if (file == null) return null;
            if (System.IO.Path.IsPathRooted(file)) return file;
            string dir = path != null ? System.IO.Path.GetDirectoryName(path) : Environment.CurrentDirectory;
            return System.IO.Path.GetFullPath(System.IO.Path.Combine(dir, file));
        }

        // Nel testo il percorso relativo quando la registrazione è nella cartella del brano
        string TrackRef(string full)
        {
            if (path != null && string.Equals(System.IO.Path.GetDirectoryName(path), System.IO.Path.GetDirectoryName(full), StringComparison.OrdinalIgnoreCase))
                return System.IO.Path.GetFileName(full);
            return full;
        }

        // Apre un file audio come base del brano attivo
        void OpenAudio(string file)
        {
            LeaveAudio();
            string full = System.IO.Path.GetFullPath(file);
            string text = editor.Text.Replace("\r\n", "\n");
            // brano vuoto: prende il nome della registrazione
            if (tune == null || tune.Elems.Count == 0)
            {
                string title = System.IO.Path.GetFileNameWithoutExtension(full);
                var lines = text.Split('\n').ToList();
                int t = lines.FindIndex(l => l.StartsWith("T:"));
                if (t >= 0) lines[t] = "T:" + title;
                text = string.Join("\n", lines);
            }
            SetText(WithTrackLine(text, TrackRef(full), 0));
            Log("CorbolMusic", L.F("Base audio: «{0}». Premi ▶ per ascoltarla; trascina sulla forma d'onda per ripetere un tratto. Per suonarla insieme allo spartito (e nella lezione «A tempo») premi ⌖ Battuta 1 sull'attacco del brano.",
                                   "Backing track: “{0}”. Press ▶ to listen; drag on the waveform to loop a section. To play it along with the score (and in the “In time” lesson) press ⌖ Bar 1 on the first beat of the tune.",
                                   System.IO.Path.GetFileName(full)), Color.FromArgb(124, 58, 237));
        }

        // Dopo ogni modifica del testo: la base del brano attivo è quella giusta?
        void SyncTrackFromText()
        {
            double off;
            string file;
            string full = ReadTrackLine(editor.Text, out off, out file) ? TrackFull(file) : null;
            trackOffset = off;
            trackView.Offset = full != null ? off : -1;
            if (string.Equals(full, trackPath, StringComparison.OrdinalIgnoreCase)) { UpdateTrackUi(); return; }
            if (track != null) { track.Pause(); trackFollowing = false; }
            track = null;
            trackView.Track = null;
            trackPath = full;
            trackPanel.Visible = full != null;
            FitTrackView();
            if (full == null) { trackTimer.Stop(); return; }
            tkName.Text = "🎵 " + System.IO.Path.GetFileNameWithoutExtension(full);
            tkName.ToolTipText = full;
            BackingTrack cached;
            if (trackCache.TryGetValue(full, out cached)) { TrackReady(cached); return; }
            if (!File.Exists(full)) { trackView.Message = L.F("File non trovato: {0}", "File not found: {0}", full); trackView.Invalidate(); UpdateTrackUi(); return; }
            trackView.Message = L.T("Carico la registrazione...", "Loading the recording...");
            trackView.Invalidate();
            UpdateTrackUi();
            int id = ++trackLoadId;
            ThreadPool.QueueUserWorkItem(delegate
            {
                BackingTrack t = null;
                string err = null;
                try { t = BackingTrack.Load(full, () => id != trackLoadId); }
                catch (OperationCanceledException) { return; }
                catch (Exception ex) { err = ex.Message; }
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        if (id != trackLoadId) return;
                        if (t == null) { trackView.Message = L.T("Non riesco ad aprire la registrazione:", "Cannot open the recording:") + " " + err; trackView.Invalidate(); UpdateTrackUi(); return; }
                        // in memoria al massimo 3 registrazioni (una canzone sono ~90 MB)
                        if (trackCache.Count >= 3) trackCache.Remove(trackCache.Keys.First(k => !string.Equals(k, full, StringComparison.OrdinalIgnoreCase)));
                        trackCache[full] = t;
                        TrackReady(t);
                    });
                }
                catch (InvalidOperationException) { }
            });
        }

        void TrackReady(BackingTrack t)
        {
            track = t;
            track.LoopOn = tkLoop.Checked;
            track.Ended -= TrackEnded;
            track.Ended += TrackEnded;
            ApplyTrackVolume();
            trackView.Track = t;
            trackView.Message = null;
            trackView.Position = t.PositionMs;
            trackView.Invalidate();
            UpdateTrackUi();
            FitTrackView();
        }

        void TrackEnded() { try { BeginInvoke((Action)delegate { trackFollowing = false; UpdateTrackUi(); }); } catch (InvalidOperationException) { } }

        void TrackToggle()
        {
            if (track == null) return;
            if (track.Playing) { TrackStop(); return; }
            if (player.Playing || lessonRunning) StopPlayback();
            double from = track.PositionMs;
            if (track.LoopOn && track.LoopAMs >= 0 && (from < track.LoopAMs || from >= track.LoopBMs)) from = track.LoopAMs;
            if (from >= track.DurationMs - 50) from = 0;
            trackFollowing = false;
            track.Play(from, TrackSpeed);
            UpdateTrackUi();
        }

        void TrackStop()
        {
            if (track != null) track.Pause();
            trackFollowing = false;
            UpdateTrackUi();
        }

        // La base parte con lo spartito: "scoreMs" è la posizione nel brano (ms al tempo scritto) che suona dopo "leadMs" ms reali
        void TrackFollow(double scoreMs, double speed, double leadMs = 0)
        {
            if (!TrackSynced) return;
            track.Play(trackOffset + scoreMs - leadMs * speed, speed);
            trackFollowing = true;
            UpdateTrackUi();
        }

        void TrackFollowStop()
        {
            if (track != null && trackFollowing) track.Pause();
            trackFollowing = false;
            UpdateTrackUi();
        }

        void TrackSetBar1()
        {
            if (track == null) return;
            double pos = Math.Max(0, track.PositionMs);
            SetTrackOffset(pos);
        }

        void TrackNudge(double ms) { if (track != null) SetTrackOffset(Math.Max(0, trackOffset + ms)); }

        void SetTrackOffset(double ms)
        {
            string file;
            double old;
            if (!ReadTrackLine(editor.Text, out old, out file)) return;
            SetText(WithTrackLine(editor.Text, file, ms));   // ferma lo spartito, non la base che suona da sola
            sInfo.Text = L.F("Battuta 1 a {0} nella registrazione", "Bar 1 at {0} in the recording", Clock(ms) + "." + ((int)ms % 1000 / 10).ToString("00"));
        }

        void TrackRemove()
        {
            if (track != null) track.Pause();
            trackFollowing = false;
            SetText(WithTrackLine(editor.Text, null, 0));
        }

        void TrackTick()
        {
            if (track == null) return;
            double p = track.PositionMs;
            trackView.Position = Math.Max(0, p);
            trackView.Invalidate();
            tkTime.Text = Clock(Math.Max(0, p)) + " / " + Clock(track.DurationMs);
            if (!track.Playing) UpdateTrackUi();
        }

        void UpdateTrackUi()
        {
            bool p = track != null && track.Playing;
            tkPlay.Image = Glyphs.Make(p ? Glyphs.Stop : Glyphs.Play, S(18), p ? Color.Firebrick : Color.FromArgb(124, 58, 237));
            tkPlay.ToolTipText = p ? L.T("Ferma la base", "Stop the track") : L.T("Ascolta la base (da dove sei, o dall'inizio del tratto A-B)", "Play the track (from where you are, or from the start of the A-B section)");
            tkPlay.Enabled = tkBar1.Enabled = tkSpeed.Enabled = track != null;
            if (track != null)
            {
                tkTime.Text = Clock(Math.Max(0, track.PositionMs)) + " / " + Clock(track.DurationMs);
                trackView.Position = Math.Max(0, track.PositionMs);
            }
            else tkTime.Text = "";
            if (p) trackTimer.Start();
            else trackTimer.Stop();
            trackView.Invalidate();
        }

        // ---------- prova (/tracktest brano.abc immagine.png [file da aprire...]) ----------

        internal string TrackSnapshot(string png, string[] open)
        {
            var sb = new StringBuilder();
            tkVol.SelectedIndex = 0;   // in prova la base non si sente
            foreach (var f in open)
            {
                OpenFile(f);
                Pump(200);
                sb.Append("open ").Append(System.IO.Path.GetFileName(f)).Append(": tabs=").Append(Docs.Count).Append(" voices=").Append(tune.Voices.Count)
                  .Append(" bars=").Append(tune.MeasureCount).Append(" errors=").Append(tune.Errors.Count).Append(" track=").Append(trackPath != null ? System.IO.Path.GetFileName(trackPath) : "-").Append('\n');
            }
            for (int i = 0; i < 300 && trackPath != null && track == null && trackView.Message != null && !trackView.Message.StartsWith(L.T("Non", "Cannot")) && !trackView.Message.StartsWith(L.T("File non", "File not")); i++) Pump(50);
            if (track == null) return sb + "no track: " + trackView.Message;
            sb.Append("track ").Append((track.DurationMs / 1000).ToString("0.0", CultureInfo.InvariantCulture)).Append(" s, offset=").Append(trackOffset).Append(" panel=").Append(trackPanel.Visible).Append('\n');
            // da sola, al 70%
            tkSpeed.SelectedIndex = Array.IndexOf(TrackSpeeds, 70);
            track.Seek(10000);
            TrackToggle();
            Pump(1500);
            double p1 = track.PositionMs;
            sb.Append("alone 70%: from 10000 after 1.5 s -> ").Append(p1.ToString("0")).Append(" (atteso ~11050) playing=").Append(track.Playing).Append('\n');
            // tratto A-B
            track.SetLoop(12000, 12500);
            track.LoopOn = true;
            track.Play(12000, 1);
            Pump(1300);
            double p2 = track.PositionMs;
            sb.Append("loop 12000-12500 after 1.3 s -> ").Append(p2.ToString("0")).Append(" (dentro il tratto: ").Append(p2 >= 11900 && p2 <= 12600).Append(")\n");
            track.SetLoop(-1, -1);
            TrackStop();
            // battuta 1 e Suona: la base segue lo spartito
            SetTrackOffset(2000);
            sb.Append("offset now ").Append(trackOffset).Append(" line=").Append(editor.Text.Split('\n').FirstOrDefault(l => l.StartsWith(TrackDirective))).Append('\n');
            tkSync.Checked = true;
            Play(1);
            Pump(1200);
            double sp = player.PositionMs, tp = track.PositionMs;
            sb.Append("follow: score=").Append(sp.ToString("0")).Append(" track=").Append(tp.ToString("0")).Append(" diff(track-offset-score)=").Append((tp - trackOffset - sp).ToString("0")).Append(" following=").Append(trackFollowing).Append('\n');
            using (var bmp = new Bitmap(ClientSize.Width, ClientSize.Height))
            {
                DrawToBitmap(bmp, new Rectangle(Point.Empty, ClientSize));
                bmp.Save(png);
            }
            StopPlayback();
            Pump(100);
            sb.Append("after stop: track playing=").Append(track.Playing).Append('\n');
            // lezione "A tempo" al 70%: la base parte con il conteggio, alla stessa velocità
            ShowLesson(true);
            lsMode.SelectedIndex = 1;
            lsAccomp.Checked = false;
            lsSpeed.SelectedIndex = Array.IndexOf(Speeds, 70);
            LessonStart();
            Pump(2500);
            if (lesson != null && lesson.Clocked)
            {
                double lp = player.PositionMs, ltp = track.PositionMs;
                sb.Append("lesson 70%: lessonPos=").Append(lp.ToString("0")).Append(" track=").Append(ltp.ToString("0")).Append(" expected track=").Append((trackOffset + lesson.StartMs + lp * lesson.Speed).ToString("0")).Append(" speed=").Append(track.Speed).Append('\n');
            }
            else sb.Append("lesson not clocked: ").Append(lsInfo.Text).Append('\n');
            LessonStopRun();
            Pump(100);
            sb.Append("after lesson stop: track playing=").Append(track.Playing);
            return sb.ToString();
        }

        // ---------- import ----------

        // Apre un MIDI o un MusicXML come brano nuovo (in ABC), nella scheda attiva se non è stata toccata
        void ImportFile(string file)
        {
            string abc;
            UseWaitCursor = true;
            try { abc = Importer.ToAbc(file); }
            finally { UseWaitCursor = false; }
            if (!cur.Untouched)
            {
                var p = NewTabDoc();
                Docs.Insert(Docs.IndexOf(docTabs.Active) + 1, p);
                Activate(p);
            }
            LoadText(abc, null, false);
            convo.Clear();
            int voices = tune != null ? tune.Voices.Count : 0, bars = tune != null ? tune.MeasureCount : 0;
            string msg = L.F("Importato «{0}»: {1} voci, {2} battute. È un brano nuovo in ABC: salvalo (Ctrl+S) per tenerlo.",
                             "Imported “{0}”: {1} voices, {2} bars. It is a new ABC tune: save it (Ctrl+S) to keep it.", System.IO.Path.GetFileName(file), voices, bars);
            if (tune != null && tune.Errors.Count + tune.Warnings.Count > 0)
                msg += " " + L.T("Alcune battute vanno sistemate: vedi gli avvisi in basso.", "Some bars need fixing: see the warnings below.");
            Log("CorbolMusic", msg, Color.FromArgb(124, 58, 237));
        }
    }
}
