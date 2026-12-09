// Lettore di SoundFont 2 (.sf2): campioni a 16 bit, preset, strumenti e generatori.
// Per ogni preset si precalcolano le "regioni": combinazioni zona-preset x zona-strumento con i generatori già
// uniti secondo le regole SF2 (strumento: valore assoluto, globale sovrascritto dal locale; preset: si somma).
// I modulatori personalizzati (pmod/imod) non sono letti: il sintetizzatore applica quelli predefiniti.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CorbolMusic
{
    static class Gen
    {
        public const int StartOffset = 0, EndOffset = 1, StartLoopOffset = 2, EndLoopOffset = 3, StartCoarse = 4,
            ModLfoToPitch = 5, VibLfoToPitch = 6, ModEnvToPitch = 7, FilterFc = 8, FilterQ = 9, ModLfoToFilterFc = 10,
            ModEnvToFilterFc = 11, EndCoarse = 12, ModLfoToVolume = 13, ChorusSend = 15, ReverbSend = 16, Pan = 17,
            DelayModLfo = 21, FreqModLfo = 22, DelayVibLfo = 23, FreqVibLfo = 24,
            DelayModEnv = 25, AttackModEnv = 26, HoldModEnv = 27, DecayModEnv = 28, SustainModEnv = 29, ReleaseModEnv = 30,
            KeyToModEnvHold = 31, KeyToModEnvDecay = 32,
            DelayVolEnv = 33, AttackVolEnv = 34, HoldVolEnv = 35, DecayVolEnv = 36, SustainVolEnv = 37, ReleaseVolEnv = 38,
            KeyToVolEnvHold = 39, KeyToVolEnvDecay = 40, Instrument = 41, KeyRange = 43, VelRange = 44,
            StartLoopCoarse = 45, Keynum = 46, Velocity = 47, Attenuation = 48, EndLoopCoarse = 50,
            CoarseTune = 51, FineTune = 52, SampleId = 53, SampleModes = 54, ScaleTuning = 56, ExclusiveClass = 57,
            RootKey = 58, Count = 61;

        public static int[] Defaults()
        {
            var g = new int[Count];
            g[FilterFc] = 13500;
            foreach (var i in new[] { DelayModLfo, DelayVibLfo, DelayModEnv, AttackModEnv, HoldModEnv, DecayModEnv, ReleaseModEnv,
                                      DelayVolEnv, AttackVolEnv, HoldVolEnv, DecayVolEnv, ReleaseVolEnv }) g[i] = -12000;
            g[ScaleTuning] = 100;
            g[RootKey] = -1;
            g[Keynum] = -1;
            g[Velocity] = -1;
            return g;
        }

        // Generatori che a livello di preset non si sommano (indirizzi, modi, indici)
        public static bool PresetAdditive(int g)
        {
            switch (g)
            {
                case StartOffset: case EndOffset: case StartLoopOffset: case EndLoopOffset: case StartCoarse: case EndCoarse:
                case StartLoopCoarse: case EndLoopCoarse: case Keynum: case Velocity: case SampleModes: case ExclusiveClass:
                case RootKey: case Instrument: case SampleId: case KeyRange: case VelRange:
                    return false;
            }
            return g < Count;
        }
    }

    class SfSample
    {
        public string Name;
        public int Start, End, LoopStart, LoopEnd, Rate, OrigPitch, Correction;
    }

    // Modulatore SF2: Amount * f(Src) * f(AmtSrc) si somma al generatore Dest.
    // Le sorgenti sono codificate come nello standard: indice (7 bit), CC, direzione, polarità, curva.
    class SfMod
    {
        public int Src, Dest, AmtSrc, Trans;
        public double Amount;
        public bool Same(SfMod o) { return Src == o.Src && Dest == o.Dest && AmtSrc == o.AmtSrc && Trans == o.Trans; }
        public SfMod Clone() { return new SfMod { Src = Src, Dest = Dest, AmtSrc = AmtSrc, Trans = Trans, Amount = Amount }; }

        // Sorgenti generali
        public const int None = 0, Velocity = 2, Key = 3, PolyPressure = 10, ChanPressure = 13, PitchWheel = 14, PwSensitivity = 16, Link = 127;
        public const int CcFlag = 0x80, Negative = 0x100, Bipolar = 0x200, Concave = 0x400, Switch = 0xC00;

        // Modulatori predefiniti dello standard SF2 2.04 che dipendono solo dalla nota (velocity, tasto, CC al momento
        // della nota). Volume (CC7/CC11), pan, pitch bend e modulation wheel sono applicati in tempo reale dal sintetizzatore.
        public static List<SfMod> Defaults()
        {
            return new List<SfMod>
            {
                new SfMod { Src = Velocity | Negative | Concave, Dest = Gen.Attenuation, Amount = 960 },
                // Il predefinito "velocity -> filtro" (-2400 cent) non c'è: FluidSynth, il riferimento per cui sono pensati
                // i SoundFont GM come GeneralUser, lo disattiva (modifica di S. Christian Collins, autore di GeneralUser).
                new SfMod { Src = 91 | CcFlag, Dest = Gen.ReverbSend, Amount = 200 },
                new SfMod { Src = 93 | CcFlag, Dest = Gen.ChorusSend, Amount = 200 },
            };
        }

        // Il modulatore "velocity -> filtro" predefinito dello standard: se un SoundFont lo ridefinisce identico,
        // FluidSynth lo ignora comunque, e così facciamo noi
        public bool IsDefaultVelToFilter
        {
            get { return Dest == Gen.FilterFc && Src == (Velocity | Negative) && AmtSrc == (Velocity | Switch); }
        }

        // Valore di una sorgente come in FluidSynth: i valori a 7 bit si dividono per 128, le curve concava e convessa
        // usano le tabelle a 128 punti; risultato 0..1 (unipolare) o -1..1 (bipolare)
        public static double Eval(int src, int key, int vel, int[] cc)
        {
            int index = src & 0x7F;
            bool isCc = (src & CcFlag) != 0;
            double v, range = 128;
            if (isCc) v = cc[index];
            else
            {
                switch (index)
                {
                    case None: return 1;
                    case Velocity: v = vel; break;
                    case Key: v = key; break;
                    case PitchWheel: v = 8192; range = 16384; break;
                    case PwSensitivity: v = 2; break;
                    default: v = 0; break;   // pressioni (non usate) e link
                }
            }
            double norm = v / range, inv = 1 - 1 / range - norm;
            double x = (src & Negative) != 0 ? inv : norm;
            int curve = (src >> 10) & 0x3F;
            if ((src & Bipolar) != 0)
            {
                double t = x >= (range - 1) / range ? x : -1 + 2 * x;
                return Math.Sign(t) * Curve(curve, Math.Abs(t), range);
            }
            return Curve(curve, x, range);
        }

        static double Curve(int type, double x, double range)
        {
            switch (type)
            {
                case 1: return Math.Min(ConcaveTab(128 * x), (range - 1) / range);   // concava
                case 2: return Math.Min(ConvexTab(128 * x), (range - 1) / range);    // convessa
                case 3: return x >= 0.5 ? 1 : 0;                                      // interruttore
                default: return x;                                                    // lineare
            }
        }

        // Curve SF2 (come le tabelle di FluidSynth, interpolate): i = 0..127
        static double ConcaveAt(int i) { return i <= 0 ? 0 : i >= 127 ? 1 : -(400.0 / 960) * Math.Log10((127 - i) / 127.0); }
        static double ConvexAt(int i) { return i <= 0 ? 0 : i >= 127 ? 1 : 1 + (400.0 / 960) * Math.Log10(i / 127.0); }
        static double ConcaveTab(double v) { if (v < 0) return 0; int i = (int)v; return i >= 127 ? 1 : ConcaveAt(i) + (ConcaveAt(i + 1) - ConcaveAt(i)) * (v - i); }
        public static double ConvexTab(double v) { if (v < 0) return 0; int i = (int)v; return i >= 127 ? 1 : ConvexAt(i) + (ConvexAt(i + 1) - ConvexAt(i)) * (v - i); }
    }

    class SfRegion
    {
        public List<SfMod> Mods;
        public int KeyLo, KeyHi, VelLo, VelHi;
        public int[] G;
        public SfSample Sample;
    }

    class SfPreset
    {
        public string Name;
        public int Bank, Program;
        public List<SfRegion> Regions = new List<SfRegion>();
    }

    class SoundFont
    {
        public short[] Data;
        public string Name = "";
        public readonly List<SfPreset> Presets = new List<SfPreset>();
        readonly Dictionary<int, SfPreset> byNumber = new Dictionary<int, SfPreset>();

        class Zone
        {
            public Dictionary<int, int> G = new Dictionary<int, int>();   // generatore -> valore (range: lo | hi << 8)
            public List<SfMod> Mods = new List<SfMod>();
            public bool Has(int g) { return G.ContainsKey(g); }
        }

        public static SoundFont Load(string path)
        {
            var sf = new SoundFont();
            using (var br = new BinaryReader(File.OpenRead(path)))
            {
                if (Tag(br) != "RIFF") throw new InvalidDataException("not a RIFF file");
                br.ReadInt32();
                if (Tag(br) != "sfbk") throw new InvalidDataException("not a SoundFont 2 file");
                var chunks = new Dictionary<string, byte[]>();
                long len = br.BaseStream.Length;
                while (br.BaseStream.Position + 8 <= len)
                {
                    string id = Tag(br);
                    int size = br.ReadInt32();
                    long next = br.BaseStream.Position + size + (size & 1);
                    if (id == "LIST")
                    {
                        string type = Tag(br);
                        long end = br.BaseStream.Position - 4 + size;
                        while (br.BaseStream.Position + 8 <= end)
                        {
                            string cid = Tag(br);
                            int csize = br.ReadInt32();
                            long cnext = br.BaseStream.Position + csize + (csize & 1);
                            if (cid == "smpl")
                            {
                                var bytes = br.ReadBytes(csize);
                                sf.Data = new short[csize / 2];
                                Buffer.BlockCopy(bytes, 0, sf.Data, 0, csize / 2 * 2);
                            }
                            else if (type == "pdta" || cid == "INAM") chunks[cid] = br.ReadBytes(csize);
                            br.BaseStream.Position = cnext;
                        }
                    }
                    br.BaseStream.Position = next;
                }
                if (sf.Data == null) throw new InvalidDataException("no samples");
                byte[] inam;
                if (chunks.TryGetValue("INAM", out inam)) sf.Name = Str(inam, 0, inam.Length);
                sf.Build(chunks);
            }
            return sf;
        }

        static string Tag(BinaryReader br) { return Encoding.ASCII.GetString(br.ReadBytes(4)); }

        static string Str(byte[] b, int off, int max)
        {
            int n = 0;
            while (n < max && off + n < b.Length && b[off + n] != 0) n++;
            return Encoding.ASCII.GetString(b, off, n).Trim();
        }

        static int U16(byte[] b, int o) { return b[o] | (b[o + 1] << 8); }
        static int I16(byte[] b, int o) { return (short)(b[o] | (b[o + 1] << 8)); }
        static int I32(byte[] b, int o) { return b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24); }

        byte[] Need(Dictionary<string, byte[]> c, string id)
        {
            byte[] b;
            if (!c.TryGetValue(id, out b)) throw new InvalidDataException("missing " + id);
            return b;
        }

        // Zone di una lista di "bag": per ogni bag i suoi generatori
        static List<Zone> Zones(byte[] bag, byte[] gen, byte[] mod, int from, int to)
        {
            var res = new List<Zone>();
            for (int b = from; b < to; b++)
            {
                int g0 = U16(bag, b * 4), g1 = U16(bag, (b + 1) * 4);
                int m0 = U16(bag, b * 4 + 2), m1 = U16(bag, (b + 1) * 4 + 2);
                var z = new Zone();
                for (int k = m0; k < m1 && (k + 1) * 10 <= mod.Length; k++)
                {
                    var m = new SfMod { Src = U16(mod, k * 10), Dest = U16(mod, k * 10 + 2), Amount = I16(mod, k * 10 + 4), AmtSrc = U16(mod, k * 10 + 6), Trans = U16(mod, k * 10 + 8) };
                    // modulatori collegati ad altri modulatori (link) non supportati: si ignorano
                    if ((m.Dest & 0x8000) != 0 || m.Dest >= Gen.Count) continue;
                    if ((m.Src & SfMod.CcFlag) == 0 && (m.Src & 0x7F) == SfMod.Link) continue;
                    // un modulatore uguale nella stessa zona sostituisce il precedente
                    z.Mods.RemoveAll(x => x.Same(m));
                    z.Mods.Add(m);
                }
                for (int k = g0; k < g1; k++)
                {
                    int op = U16(gen, k * 4);
                    int amount = op == Gen.KeyRange || op == Gen.VelRange ? U16(gen, k * 4 + 2) : I16(gen, k * 4 + 2);
                    if (op < Gen.Count) z.G[op] = amount;
                }
                res.Add(z);
            }
            return res;
        }

        void Build(Dictionary<string, byte[]> c)
        {
            byte[] phdr = Need(c, "phdr"), pbag = Need(c, "pbag"), pgen = Need(c, "pgen"),
                   inst = Need(c, "inst"), ibag = Need(c, "ibag"), igen = Need(c, "igen"), shdr = Need(c, "shdr");
            byte[] pmod, imod;
            if (!c.TryGetValue("pmod", out pmod)) pmod = new byte[0];
            if (!c.TryGetValue("imod", out imod)) imod = new byte[0];

            var samples = new List<SfSample>();
            for (int i = 0; i + 46 <= shdr.Length; i += 46)
                samples.Add(new SfSample
                {
                    Name = Str(shdr, i, 20), Start = I32(shdr, i + 20), End = I32(shdr, i + 24), LoopStart = I32(shdr, i + 28), LoopEnd = I32(shdr, i + 32),
                    Rate = I32(shdr, i + 36), OrigPitch = shdr[i + 40], Correction = (sbyte)shdr[i + 41]
                });
            foreach (var s in samples) if (s.Rate <= 0) s.Rate = 44100;

            int ninst = inst.Length / 22;
            var instZones = new List<Tuple<Zone, List<Zone>>>();
            for (int i = 0; i < ninst - 1; i++)
            {
                var zs = Zones(ibag, igen, imod, U16(inst, i * 22 + 20), U16(inst, (i + 1) * 22 + 20));
                Zone global = null;
                if (zs.Count > 0 && !zs[0].Has(Gen.SampleId)) { global = zs[0]; zs.RemoveAt(0); }
                instZones.Add(Tuple.Create(global, zs.Where(z => z.Has(Gen.SampleId)).ToList()));
            }

            int npre = phdr.Length / 38;
            for (int i = 0; i < npre - 1; i++)
            {
                var p = new SfPreset { Name = Str(phdr, i * 38, 20), Program = U16(phdr, i * 38 + 20), Bank = U16(phdr, i * 38 + 22) };
                var zs = Zones(pbag, pgen, pmod, U16(phdr, i * 38 + 24), U16(phdr, (i + 1) * 38 + 24));
                Zone pglobal = null;
                if (zs.Count > 0 && !zs[0].Has(Gen.Instrument)) { pglobal = zs[0]; zs.RemoveAt(0); }
                foreach (var pz in zs)
                {
                    int ii;
                    if (!pz.G.TryGetValue(Gen.Instrument, out ii) || ii < 0 || ii >= instZones.Count) continue;
                    int pk = Range(pz, pglobal, Gen.KeyRange), pv = Range(pz, pglobal, Gen.VelRange);
                    var inz = instZones[ii];
                    foreach (var iz in inz.Item2)
                    {
                        int ik = Range(iz, inz.Item1, Gen.KeyRange), iv = Range(iz, inz.Item1, Gen.VelRange);
                        int klo = Math.Max(pk & 0xFF, ik & 0xFF), khi = Math.Min(pk >> 8, ik >> 8);
                        int vlo = Math.Max(pv & 0xFF, iv & 0xFF), vhi = Math.Min(pv >> 8, iv >> 8);
                        if (klo > khi || vlo > vhi) continue;
                        var g = Gen.Defaults();
                        if (inz.Item1 != null) foreach (var kv in inz.Item1.G) g[kv.Key] = kv.Value;
                        foreach (var kv in iz.G) g[kv.Key] = kv.Value;
                        var add = new Dictionary<int, int>();
                        if (pglobal != null) foreach (var kv in pglobal.G) add[kv.Key] = kv.Value;
                        foreach (var kv in pz.G) add[kv.Key] = kv.Value;
                        foreach (var kv in add) if (Gen.PresetAdditive(kv.Key)) g[kv.Key] += kv.Value;
                        int sid = g[Gen.SampleId];
                        if (sid < 0 || sid >= samples.Count) continue;
                        p.Regions.Add(new SfRegion { KeyLo = klo, KeyHi = khi, VelLo = vlo, VelHi = vhi, G = g, Sample = samples[sid], Mods = Combine(inz.Item1, iz, pglobal, pz) });
                    }
                }
                Presets.Add(p);
                int key = p.Bank * 128 + p.Program;
                if (!byNumber.ContainsKey(key)) byNumber[key] = p;
            }
        }

        // Modulatori di una regione (SF2 2.04, 9.5): predefiniti, sostituiti da quelli dello strumento (il locale vince
        // sul globale); quelli del preset si sommano (il locale vince sul globale del preset).
        static List<SfMod> Combine(Zone instGlobal, Zone inst, Zone presetGlobal, Zone preset)
        {
            var list = SfMod.Defaults();
            var instMods = new List<SfMod>();
            if (instGlobal != null) instMods.AddRange(instGlobal.Mods);
            foreach (var m in inst.Mods) { instMods.RemoveAll(x => x.Same(m)); instMods.Add(m); }
            foreach (var m in instMods) { list.RemoveAll(x => x.Same(m)); list.Add(m.Clone()); }
            var preMods = new List<SfMod>();
            if (presetGlobal != null) preMods.AddRange(presetGlobal.Mods);
            foreach (var m in preset.Mods) { preMods.RemoveAll(x => x.Same(m)); preMods.Add(m); }
            foreach (var m in preMods)
            {
                var same = list.FirstOrDefault(x => x.Same(m));
                if (same != null) same.Amount += m.Amount; else list.Add(m.Clone());
            }
            return list;
        }

        static int Range(Zone z, Zone global, int g)
        {
            int v;
            if (z.G.TryGetValue(g, out v)) return v;
            if (global != null && global.G.TryGetValue(g, out v)) return v;
            return 127 << 8;
        }

        // Preset per banco e programma, con i ripieghi abituali (banco 0, programma 0)
        public SfPreset Find(int bank, int program)
        {
            SfPreset p;
            if (byNumber.TryGetValue(bank * 128 + program, out p)) return p;
            if (bank == 128)
            {
                if (byNumber.TryGetValue(128 * 128, out p)) return p;
                return Presets.FirstOrDefault(x => x.Bank == 128);
            }
            if (byNumber.TryGetValue(program, out p)) return p;
            if (byNumber.TryGetValue(0, out p)) return p;
            return Presets.FirstOrDefault();
        }
    }
}
