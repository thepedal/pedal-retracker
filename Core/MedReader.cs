// SPDX-License-Identifier: GPL-3.0-or-later
// MED and OctaMED modules: MMD0 to MMD3, and the packed MMDC.
using System;
using System.Collections.Generic;
using System.Linq;

namespace PedalReTracker
{
    public enum MedType { Empty, Sample, ExtSample, Octaves, Synth, Hybrid, Midi }

    public sealed class MedInstrument
    {
        public string Name = "";
        public MedType Type;
        public List<Sample> Samples = new();        // one, or one for each octave, the highest first; a synth's waveforms end to end
        public int Transpose, Hold, Decay, DefaultNote;
        public int[] VolList = Array.Empty<int>(), WaveList = Array.Empty<int>(), Shapes = Array.Empty<int>();
        public int VolSpeed, WaveSpeed;
        public bool Synth => Type is MedType.Synth or MedType.Hybrid;
    }

    public static class MedReader
    {
        // The program that wrote the file, as far as it can be told; some commands changed over the years.
        public const int Med2 = 0, Med3 = 1, Octa3 = 3, Octa5 = 5, Studio1 = 7, Studio2 = 8;

        public static bool Is(byte[] b) => b.Length > 52 && b[0] == 'M' && b[1] == 'M' && b[2] == 'D' && (b[3] is >= (byte)'0' and <= (byte)'3' || b[3] == 'C');
        public static bool Old(byte[] b) => b.Length > 8 && b[0] == 'M' && b[1] == 'E' && b[2] == 'D' && b[3] is 2 or 3 or 4;

        public static Module Read(byte[] b, Report rep)
        {
            int B(long o) => o >= 0 && o < b.Length ? b[o] : 0;
            int S(long o) => (sbyte)B(o);
            int W(long o) => B(o) << 8 | B(o + 1);
            long L(long o) => (uint)(W(o) << 16 | W(o + 2));
            string Text(long o, long n) { var t = new System.Text.StringBuilder(); for (long i = 0; i < n && B(o + i) is var c && c != 0; i++) t.Append(c < 32 ? ' ' : (char)c); return t.ToString().Trim(); }

            bool packed = b[3] == 'C'; int ver = packed ? 0 : b[3] - '0';
            long song = L(8), blocks = L(16), smps = L(24), exp = L(32);
            if (song < 52 || song + 788 > b.Length || blocks < 52 || blocks >= b.Length) throw new ModuleException("The file's header is damaged.");
            int nBlocks = W(song + 504), nIns = B(song + 787), flags = B(song + 767), flags2 = B(song + 768), ext = exp > 0 ? W(exp + 10) : 0, nExt = exp > 0 ? W(exp + 8) : 0;
            if (nIns > 63 || nBlocks == 0 || blocks + 4L * nBlocks > b.Length) throw new ModuleException("The file's header is damaged.");
            bool mix = ver >= 2 && (flags2 & 0x80) != 0, bpm = (flags2 & 0x20) != 0, eight = (flags & 0x40) != 0, hex = (flags & 0x10) != 0; int perBeat = 1 + (flags2 & 0x1F), transpose = S(song + 766);
            var m = new Module
            {
                Kind = Kind.Med, Format = $"{(ver == 0 ? "MED or OctaMED" : ver == 3 ? "OctaMED Soundstudio" : "OctaMED")} module (MMD{(char)b[3]})", Title = exp > 0 ? Text(L(exp + 44), Math.Min(200, L(exp + 48))) : "",
                Speed = Math.Clamp(B(song + 769), 1, 32), GlobalVolume = B(song + 786) is > 0 and <= 64 and var mv ? mv : 64,
                HexVolume = hex, FastSlides = (flags & 0x20) == 0,
                Version = ext > 18 ? Studio2 : ver >= 3 || ext > 10 ? Studio1 : ext > 4 || ver == 2 ? Octa5 : ver == 1 || exp > 0 && L(exp + 48) > 0 ? Octa3 : exp > 0 ? Med3 : Med2,
            };
            m.MedTempo = t => Tempo(t, eight, mix, bpm, perBeat);
            m.Tempo = Tempo(W(song + 764), eight, mix, bpm, perBeat);
            if (B(51) > 0) rep.Add($"The file holds {B(51) + 1} songs; only the first is converted");

            // ── Positions ────────────────────────────────────────────────────
            int len = W(song + 506);
            if (ver < 2) for (int i = 0; i < Math.Min(len, 256); i++) { m.Orders.Add(B(song + 508 + i)); m.SectionStart.Add(0); }
            else
            {
                long table = L(song + 508), sections = L(song + 512); int nSeq = W(song + 522);
                for (int i = 0; i < Math.Min(len, 4096) && sections + 2 * i + 2 <= b.Length; i++)
                {
                    int s = W(sections + 2 * i); if (s >= nSeq) continue;
                    long q = L(table + 4 * s); if (q <= 0 || q + 42 > b.Length) continue;
                    int n = W(q + 40), start = m.Orders.Count;
                    for (int k = 0; k < n && q + 44 + 2 * k <= b.Length; k++) if (W(q + 42 + 2 * k) is < 0x8000 and var o) { m.Orders.Add(o); m.SectionStart.Add(start); }
                    if (L(q + 32) > 0) rep.Add("Jumps and stops in the list of positions are left out");
                    if (m.Orders.Count > 20000) throw new ModuleException("The song's list of positions is damaged.");
                }
            }
            if (m.Orders.Count == 0) throw new ModuleException("The song has no positions to play.");

            // ── Blocks ───────────────────────────────────────────────────────
            m.Channels = 4; long cells = 0; bool cut = false;
            for (int i = 0; i < nBlocks; i++)
            {
                long o = L(blocks + 4L * i); if (o <= 0 || o + 2 > b.Length) continue;
                int t = ver == 0 ? B(o) : W(o), r = (ver == 0 ? B(o + 1) : W(o + 2)) + 1;
                if (t > 64 || r > 9999) throw new ModuleException($"Block {i} is damaged.");
                m.Channels = Math.Max(m.Channels, t); cells += t * r;
            }
            if (cells > 8_000_000) throw new ModuleException("The file's blocks are damaged.");
            for (int i = 0; i < nBlocks; i++)
            {
                long o = L(blocks + 4L * i); if (o <= 0 || o + 2 > b.Length) { m.Patterns.Add(null); continue; }
                int tr = ver == 0 ? B(o) : W(o), rows = (ver == 0 ? B(o + 1) : W(o + 2)) + 1, size = ver == 0 ? 3 : 4;
                var a = new Cell[rows, m.Channels]; m.Patterns.Add(a);
                long q = o + (ver == 0 ? 2 : 8); Func<long, int> D = B; long wide = 0; int pages = 0; long pageTable = 0;
                if (packed)
                {
                    // Runs of zeros are left out.
                    var u = new byte[tr * rows * 3]; long p = q;
                    for (int k = 0; k < u.Length && p < b.Length;)
                    {
                        int c = b[p++];
                        if (c >= 0x80) { k += 256 - c; continue; }
                        for (c++; c > 0 && k < u.Length; c--) u[k++] = (byte)B(p++);
                    }
                    q = 0; D = z => z < u.Length ? u[z] : 0;
                }
                else cut |= q + (long)tr * rows * size > b.Length;
                if (ver > 0 && L(o + 4) is > 0 and var info && info + 24 <= b.Length)
                {
                    if (L(info + 12) is > 0 and var pt) { pages = Math.Min(16, W(pt)); pageTable = pt + 4; }
                    if (L(info + 16) is > 0 and var xt) wide = L(xt);           // a second argument for each command, 7-bit volumes
                }
                var extra = pages > 0 ? new List<(int, int)[,]>() : null; if (extra != null) m.Pages[i] = extra;
                for (int page = 0; page <= pages; page++)
                {
                    long at = page == 0 ? q : L(pageTable + 4 * (page - 1)); if (page > 0 && at == 0) continue;
                    var e = page > 0 ? new (int, int)[rows, m.Channels] : null; if (e != null) extra.Add(e);
                    for (int r = 0; r < rows; r++)
                        for (int c = 0; c < tr; c++)
                        {
                            ref var k = ref a[r, c]; int n = 0, cmd, arg;
                            if (page > 0) { cmd = D(at); arg = D(at + 1); at += 2; }
                            else if (ver == 0) { n = D(at) & 0x3F; k.Ins = D(at + 1) >> 4 | (D(at) & 0x80) >> 3 | (D(at) & 0x40) >> 1; cmd = D(at + 1) & 15; arg = D(at + 2); at += 3; }
                            else { n = D(at); k.Ins = D(at + 1) & 0x3F; cmd = D(at + 2); arg = D(at + 3); at += 4; }
                            // Notes stay as in the file: 1 = C-1, the period 856.
                            if (n == 0x80) k.Note = 255; else if ((n & 0x7F) > 0) k.Note = Math.Max(1, (n & 0x7F) + transpose);
                            if (wide > 0)
                            {
                                int second = B(wide + (long)page * tr * rows + (long)r * tr + c);
                                if (cmd == 0x0C && hex) arg = Math.Min(64, ((arg & 0x7F) + 1) / 2);
                                else if (cmd == 0x29) { cmd = second > 0 ? 0x129 : 0; arg = second > 0 ? Math.Min(255, arg * 256 / second) : 0; }
                            }
                            if (page == 0) { k.Cmd = cmd; k.Arg = arg; } else e[r, c] = (cmd, arg);
                        }
                }
            }
            if (cut) rep.Add("The file is cut short; what is missing plays as silence");

            // ── Tracks ───────────────────────────────────────────────────────
            m.Pan = Enumerable.Range(0, m.Channels).Select(c => (c + 1) / 2 % 2 == 0 ? -1.0 : 1.0).ToArray(); m.Off = new bool[m.Channels];
            m.ChannelVolume = new int[m.Channels];
            long vols = ver < 2 ? song + 770 : L(song + 516), pans = ver < 2 ? 0 : L(song + 524); int nVol = ver < 2 ? 16 : W(song + 520);
            for (int c = 0; c < m.Channels; c++)
            {
                m.ChannelVolume[c] = c < nVol && vols > 0 && vols + c < b.Length ? Math.Min(64, B(vols + c)) : 64;
                if (pans > 0 && (ver > 2 || mix && (L(song + 528) & 2) != 0) && pans + c < b.Length) m.Pan[c] = c < nVol ? Math.Clamp(S(pans + c), -16, 16) / 16.0 : 0;
            }
            if (ver >= 2 && B(song + 536) is 1 or 2) rep.Add("The mixer's echo is not converted; an echo machine in ReBuzz can take its place");

            // ── Instruments ──────────────────────────────────────────────────
            long exts = exp > 0 ? L(exp + 4) : 0, infos = exp > 0 ? L(exp + 20) : 0; int nInfo = exp > 0 ? W(exp + 24) : 0, infoSize = exp > 0 ? W(exp + 26) : 0;
            for (int i = 0; i < nIns; i++)
            {
                long h = song + 8 * i, x = exts > 0 && i < nExt ? exts + (long)i * ext : 0, o = smps > 0 ? L(smps + 4 * i) : 0; int E(int at) => x > 0 && at < ext ? B(x + at) : 0;
                var z = new MedInstrument { Name = infos > 0 && i < nInfo ? Text(infos + (long)i * infoSize, Math.Min(infoSize, 40)) : "", Transpose = S(h + 7), Hold = E(0), Decay = E(1), DefaultNote = ver >= 3 ? E(4) > 0 ? E(4) : 54 : 0 };
                m.MedInstruments.Add(z);
                int vol = Math.Min(64, B(h + 6)), fine = (sbyte)E(3); if (fine is < -8 or > 7) fine = 0;
                bool off = ext >= 6 && (E(5) & 4) != 0;
                Sample New(string part) => new() { Name = z.Name.Length > 0 ? z.Name + part : part.Trim(), Volume = vol, Finetune = fine };
                if (o <= 0 || o + 6 > b.Length) { if (B(h + 4) > 0) z.Type = MedType.Midi; else z.Samples.Add(New("")); continue; }
                long length = L(o); int type = (short)W(o + 4);
                if (B(h + 4) > 0 && length == 0) { z.Type = MedType.Midi; continue; }

                // The loop: words in the song's header, or frames in the newer files.
                long ls = 2 * W(h), ll = 2 * W(h + 2); bool loop = ll > 2, ping = false;
                if (ext >= 6) { loop = (E(5) & 1) != 0; ping = loop && mix && (E(5) & 8) != 0; }
                if (ver >= 3 && ext >= 18) { ls = L(x + 10); ll = L(x + 14); }
                void Loop(Sample s, long from, long count)
                {
                    if (!loop || from >= s.Data.Length) return;
                    s.LoopStart = (int)from; s.LoopLength = (int)Math.Min(count, s.Data.Length - from);
                    if (ping && s.LoopLength > 1)
                    {
                        int e = s.LoopStart + s.LoopLength;
                        s.Data = s.Data.Take(e).Concat(s.Data.Skip(s.LoopStart).Take(s.LoopLength).Reverse()).ToArray(); s.LoopLength *= 2;
                    }
                }

                if (type is -1 or -2)
                {
                    z.Type = type == -1 ? MedType.Synth : MedType.Hybrid; int n = W(o + 20);
                    if (n == 0xFFFF) { z.Type = MedType.Empty; z.Samples.Add(New("")); continue; }
                    if (n is 0 or > 64) throw new ModuleException($"Instrument {i + 1} is damaged.");
                    int[] List(long at, int count) => Enumerable.Range(0, Math.Min(128, count)).Select(k => B(at + k)).ToArray();
                    z.VolList = List(o + 22, W(o + 14)); z.WaveList = List(o + 150, W(o + 16)); z.VolSpeed = B(o + 18); z.WaveSpeed = B(o + 19);
                    var data = new List<short>(); var shapes = new int[2 * n]; var s = New("");
                    // A hybrid's sample comes last, so that it can play to its end.
                    for (int k = z.Type == MedType.Hybrid ? 1 : 0; k < n; k++)
                    {
                        long p = o + L(o + 278 + 4 * k); int l = Math.Min(2 * W(p), 65536); if (l < 2 || p + 2 >= b.Length) l = 0;
                        shapes[2 * k] = data.Count; for (int j = 0; j < Math.Max(l, 2); j++) data.Add(l == 0 ? (short)0 : (short)(S(p + 2 + j) << 8)); shapes[2 * k + 1] = data.Count;
                    }
                    if (z.Type == MedType.Synth) { s.Data = data.ToArray(); s.LoopLength = shapes[1]; }
                    else
                    {
                        long p = o + L(o + 278); long l = Math.Min(L(p), Math.Max(0, b.Length - p - 6)); if (W(p + 4) != 0) { l = 0; rep.Add($"Instrument {i + 1}: a hybrid sound with an unknown kind of sample"); }
                        shapes[0] = data.Count; for (long j = 0; j < Math.Max(2, l); j++) data.Add(l == 0 ? (short)0 : (short)(S(p + 6 + j) << 8));
                        s.Data = data.ToArray(); Loop(s, shapes[0] + ls, ll);
                    }
                    if (off) Array.Clear(s.Data);
                    z.Shapes = shapes; z.Samples.Add(s); continue;
                }
                int kind = type & 15; bool wideData = (type & 0x10) != 0, stereo = (type & 0x20) != 0, delta = (type & 0x40) != 0;
                if (kind == 8 && wideData) kind = 0;
                if (type < 0 || kind > 7 || (type & 0x80) != 0) { z.Samples.Add(New("")); rep.Add($"Instrument {i + 1} is of a kind that can't be converted ({((type & 0x80) != 0 ? "a packed sample" : $"type {type}")})"); continue; }
                int bytes = wideData ? 2 : 1; long room = b.Length - o - 6, frames = Math.Min(length, room / (stereo ? 2 : 1)) / bytes; if (length * (stereo ? 2 : 1) > room) rep.Add("Samples cut short, as the file ends too early");
                short Point(long at) => wideData ? (short)W(at) : (short)(S(at) << 8);
                var all = new short[frames];
                if (delta)
                {
                    int l0 = 0, r0 = 0;
                    for (long j = 0; j < frames; j++) { l0 = (short)(l0 + Point(o + 6 + j * bytes)); if (stereo) r0 = (short)(r0 + Point(o + 6 + (frames + j) * bytes)); all[j] = (short)(stereo ? (l0 + r0) / 2 : l0); }
                }
                else for (long j = 0; j < frames; j++) all[j] = stereo ? (short)((Point(o + 6 + j * bytes) + Point(o + 6 + length + j * bytes)) / 2) : Point(o + 6 + j * bytes);
                if (stereo) rep.Add("Stereo samples were mixed to mono");
                if (off) Array.Clear(all);
                if (kind is >= 1 and <= 6)
                {
                    // One recording for each octave, the highest first and each twice as long as the one before.
                    z.Type = MedType.Octaves; int n = new[] { 5, 3, 2, 4, 6, 7 }[kind - 1]; long one = frames / ((1 << n) - 1), at = 0;
                    for (int k = 0; k < n; k++) { var s = New($" ({k + 1} of {n})"); s.Data = all.Skip((int)at).Take((int)(one << k)).ToArray(); Loop(s, ls << k, ll << k); z.Samples.Add(s); at += one << k; }
                }
                else { z.Type = kind == 7 ? MedType.ExtSample : MedType.Sample; var s = New(""); s.Data = all; Loop(s, ls, ll); z.Samples.Add(s); if (frames == 0) z.Type = MedType.Empty; }
            }
            m.Mixed = mix; m.MmdVersion = ver;
            return m;
        }

        // As a ProTracker tempo: a tick lasts 2.5 / tempo seconds.
        static double Tempo(int t, bool eight, bool mix, bool bpm, int perBeat)
        {
            const double Clock = 709379.0;      // the Amiga's timer, in Europe
            if (eight) return new[] { 179, 164, 152, 141, 131, 123, 116, 110, 104, 99 }[Math.Clamp(t, 1, 10) - 1];      // sizes of the buffer it mixes in
            if (bpm) return t < 7 ? 111.5 : Math.Clamp(t * perBeat / 4.0, 8, 2000);
            if (mix && t < 8) return 157.86;
            if (t is > 0 and <= 10) return 2.5 * Clock * 6 / 14500 / t;           // SoundTracker's speeds
            return 2.5 * Clock / Math.Floor(470000.0 / Math.Max(1, t));
        }
    }
}
