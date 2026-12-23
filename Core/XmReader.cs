// SPDX-License-Identifier: GPL-3.0-or-later
// FastTracker 2 .xm files, versions 1.02 to 1.04.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace PedalReTracker
{
    /// <summary>Up to 16 samples, spread over the keyboard, and what they share.</summary>
    public sealed class Instrument
    {
        public string Name = "";
        public byte[] Keymap = new byte[96];
        public List<Sample> Samples = new();
        public int[] Envelope = Array.Empty<int>();             // tick, value, ...; empty = none
        public int Sustain = -1, LoopStart = -1, LoopEnd = -1, Fadeout;
        public int VibType, VibSweep, VibDepth, VibRate;
        public int[] PanPoints = Array.Empty<int>(); public int PanSustain = -1, PanLoopStart = -1, PanLoopEnd = -1;
        public bool PanEnvelope; public double PanShift;    // on; its average over a second, -1 left to 1 right
    }

    public static class XmReader
    {
        const string Magic = "Extended Module: ";
        public static bool Is(byte[] b) => b.Length > 80 && Encoding.ASCII.GetString(b, 0, 17) == Magic;

        public static Module Read(byte[] b, Report rep)
        {
            int B(long o) => o >= 0 && o < b.Length ? b[o] : 0;
            int W(long o) => B(o) | B(o + 1) << 8;
            long L(long o) => (uint)(W(o) | W(o + 2) << 16);
            int version = W(58), songLen = W(64), nPat = W(70), nIns = W(72);
            if (version < 0x102 || version > 0x104) throw new ModuleException($"This .xm file has version {version >> 8}.{version & 255:x2}; 1.02 to 1.04 can be read.");
            var m = new Module { Kind = Kind.Xm, Title = ModReader.Text(b, 17, 20), Format = "FastTracker 2 module", Channels = W(68), Restart = W(66), Linear = (W(74) & 1) != 0 };
            if (m.Channels is 0 or > 128 || nPat > 256 || nIns > 256 || songLen > 256) throw new ModuleException("The file's header is damaged.");
            m.Speed = Math.Clamp(W(76), 1, 31); m.Tempo = Math.Clamp(W(78), 32, 255); if (W(76) == 0) m.Speed = 6;
            for (int i = 0; i < Math.Max(1, songLen); i++) { int o = B(80 + i); m.Orders.Add(o >= 254 && o >= nPat ? Module.Skip : o); }
            if (m.Restart >= m.Orders.Count) m.Restart = 0;
            m.Pan = new double[m.Channels];

            long p = 60 + L(60); bool cut = false; int stereo = 0;
            var data = new List<(Sample s, long size, int type, bool packed)>();
            if (version == 0x104) { Patterns(); Instruments(true); }
            else { Instruments(false); Patterns(); Data(); }
            if (cut) rep.Add("Parts of the module are missing because the file ends early or is damaged");
            if (stereo > 0) rep.Add($"Stereo samples were mixed to mono ({stereo})");
            return m;

            void Patterns()
            {
                for (int i = 0; i < nPat; i++)
                {
                    if (p + 9 > b.Length) { cut = true; m.Patterns.Add(null); continue; }
                    long head = L(p); int rows = version == 0x102 ? B(p + 5) + 1 : W(p + 5), size = W(p + (version == 0x102 ? 6 : 7));
                    if (rows is 0 or > 1024) rows = 64;
                    long q = p + (head is < 8 or > 1000 ? 9 : head), end = Math.Min(q + size, b.Length);
                    if (q + size > b.Length) cut = true;
                    var a = new Cell[rows, m.Channels]; m.Patterns.Add(a);
                    for (int r = 0; r < rows && q < end; r++)
                        for (int c = 0; c < m.Channels && q < end; c++)
                        {
                            int f = B(q); if ((f & 128) != 0) q++; else f = 31;
                            int Next(int bit) => (f & bit) != 0 && q < end ? B(q++) : 0;
                            int note = Next(1), ins = Next(2), vol = Next(4), cmd = Next(8), arg = Next(16);
                            a[r, c] = new Cell { Note = note == 97 ? 255 : note < 97 ? note : 0, Ins = ins <= 200 ? ins : 0, HasVol = vol >= 0x10, Vol = vol, Cmd = cmd < 36 ? cmd : 0, Arg = cmd < 36 ? arg : 0 };
                        }
                    p = Math.Max(end, q);
                }
            }

            void Instruments(bool withData)
            {
                for (int i = 0; i < nIns; i++)
                {
                    var x = new Instrument(); m.Instruments.Add(x);
                    if (p + 29 > b.Length) { cut |= p < b.Length; continue; }
                    long size = L(p); int n = W(p + 27); if (size is < 29 or > 100_000) size = n > 0 ? 263 : 29;
                    x.Name = ModReader.Text(b, (int)p + 4, 22);
                    if (n > 32) { cut = true; n = 0; }
                    if (n > 0 && size >= 241)
                    {
                        for (int k = 0; k < 96; k++) x.Keymap[k] = (byte)B(p + 33 + k);
                        int flags = B(p + 233), points = Math.Min(12, B(p + 225));
                        if ((flags & 1) != 0 && points > 0)
                        {
                            x.Envelope = Enumerable.Range(0, points * 2).Select(k => W(p + 129 + k * 2)).ToArray();
                            if ((flags & 2) != 0) x.Sustain = B(p + 227);
                            if ((flags & 4) != 0) { x.LoopStart = B(p + 228); x.LoopEnd = B(p + 229); }
                        }
                        int pf = B(p + 234), pn = Math.Min(12, B(p + 226));
                        if ((pf & 1) != 0 && pn > 0)
                        {
                            x.PanEnvelope = true;
                            x.PanPoints = Enumerable.Range(0, pn * 2).Select(k => W(p + 177 + k * 2)).ToArray();
                            if ((pf & 2) != 0) x.PanSustain = B(p + 230);
                            if ((pf & 4) != 0) { x.PanLoopStart = B(p + 231); x.PanLoopEnd = B(p + 232); }
                            x.PanShift = Average(x.PanPoints, x.PanSustain, x.PanLoopStart, x.PanLoopEnd) / 32 - 1;
                        }
                        x.VibType = B(p + 235); x.VibSweep = B(p + 236); x.VibDepth = B(p + 237); x.VibRate = B(p + 238); x.Fadeout = W(p + 239);
                    }
                    p += size;
                    for (int k = 0; k < n; k++, p += 40)
                    {
                        if (p + 40 > b.Length) { cut = true; break; }
                        var s = new Sample { Volume = Math.Min(64, B(p + 12)), Pan = B(p + 15), Name = ModReader.Text(b, (int)p + 18, 22), LoopStart = (int)Math.Min(int.MaxValue, L(p + 4)), LoopLength = (int)Math.Min(int.MaxValue, L(p + 8)) };
                        if (s.Name.Length == 0) s.Name = x.Name;
                        s.Relative = (sbyte)B(p + 16);
                        // C-4 is the wave's root, unless that makes the rate too coarse for a whole number.
                        double semi = s.Relative + (sbyte)B(p + 13) / 128.0; int oct = 0;
                        while (semi < -12 && oct < 5) { semi += 12; oct++; }
                        while (semi > 54) { semi -= 12; oct--; }
                        s.Rate = (int)Math.Round(8363 * Math.Pow(2, semi / 12)); s.Root = 65 + 16 * oct;
                        x.Samples.Add(s); data.Add((s, L(p), B(p + 14), B(p + 17) == 0xAD));
                    }
                    if (withData) Data();
                }
            }

            static double Average(int[] e, int sustain, int from, int to)
            {
                int n = e.Length / 2, t = e[0]; double sum = 0;
                for (int k = 0; k < 50; k++)
                {
                    int i = 0; while (i + 1 < n && e[i * 2 + 2] <= t) i++;
                    int dx = i + 1 < n ? e[i * 2 + 2] - e[i * 2] : 0;
                    sum += Math.Clamp(e[i * 2 + 1] + (dx > 0 ? (double)(e[i * 2 + 3] - e[i * 2 + 1]) * (t - e[i * 2]) / dx : 0), 0, 64);
                    if (sustain >= 0 && sustain < n && t >= e[sustain * 2]) continue;
                    if (from >= 0 && from <= to && to < n && t >= e[to * 2]) t = e[from * 2]; else t++;
                }
                return sum / 50;
            }

            void Data()
            {
                foreach (var (s, size, type, packed) in data)
                {
                    bool wide = (type & 16) != 0, two = (type & 32) != 0; int w = wide ? 2 : 1;
                    long stored = packed ? 16 + (size + 1) / 2 : size, have = Math.Clamp(b.Length - p, 0, stored);
                    if (have < stored) cut = true;
                    if (packed) s.Data = have > 16 ? ModReader.Unpack(b, (int)p, (int)Math.Min(size, (have - 16) * 2)) : s.Data;
                    else
                    {
                        // Stored as differences; stereo is one side after the other.
                        long n = size / w, got = have / w; var d = new short[got]; int v = 0;
                        for (long i = 0; i < got; i++)
                        {
                            if (two && i == n / 2) v = 0;
                            v += wide ? W(p + i * 2) : B(p + i); d[i] = wide ? (short)v : (short)((sbyte)v << 8);
                        }
                        if (two) { stereo++; n /= 2; s.Data = new short[Math.Min(n, got)]; for (long i = 0; i < s.Data.Length; i++) s.Data[i] = (short)((d[i] + (i + n < got ? d[i + n] : 0)) / 2); }
                        else s.Data = d;
                    }
                    p += stored;
                    long ls = s.LoopStart, ll = s.LoopLength; if (!packed) { ls /= w; ll /= w; if (two) { ls /= 2; ll /= 2; } }
                    if (ls >= s.Data.Length) ll = 0; else ll = Math.Min(ll, s.Data.Length - ls);
                    if ((type & 3) == 0 || ll <= 0) ls = ll = 0;
                    s.LoopStart = (int)ls; s.LoopLength = (int)ll;
                    if ((type & 2) != 0 && ll > 0)      // back and forth: written out, there and back
                    {
                        s.Data = s.Data.Take((int)(ls + ll)).Concat(s.Data.Skip((int)ls).Take((int)ll).Reverse()).ToArray();
                        s.LoopLength *= 2;
                    }
                }
                data.Clear();
            }
        }
    }
}
