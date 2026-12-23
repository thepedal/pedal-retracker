// SPDX-License-Identifier: GPL-3.0-or-later
// Impulse Tracker .it files.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace PedalReTracker
{
    /// <summary>An Impulse Tracker envelope: tick, value (0-64), ...  Loops are point numbers, -1 = none.</summary>
    public sealed class ItEnvelope
    {
        public int[] Points = Array.Empty<int>();       // empty = off
        public int LoopStart = -1, LoopEnd = -1, SusStart = -1, SusEnd = -1;
        public bool Carry;
        public bool On => Points.Length > 0;
        /// <summary>For a volume envelope: about how many ticks a note lasts, held or let go.</summary>
        public double Time(bool letGo) => !On || LoopEnd >= 0 || (SusStart >= 0 && !letGo) ? 1e9 : Points[^2] + (Points[^1] > 0 ? 100 : 0);
    }

    public sealed class ItInstrument
    {
        public string Name = "";
        public int[] Notes = Enumerable.Range(0, 120).ToArray(), Samples = new int[120];        // what each key plays
        public ItEnvelope Volume = new(), Pan = new(), Pitch = new();
        public bool PitchIsFilter;
        public int NewNote, DupCheck, DupAction, Fadeout, GlobalVolume = 128, DefPan = -1, PanSep, PanCentre = 60, RandomVolume, RandomPan, Cutoff = -1, Resonance = -1;
    }

    public static class ItReader
    {
        public const int Cut = 254, Fade = 253;         // notes, beside 255 = off
        public static bool Is(byte[] b) => b.Length > 192 && Encoding.ASCII.GetString(b, 0, 4) == "IMPM";

        public static Module Read(byte[] b, Report rep)
        {
            int B(long o) => o >= 0 && o < b.Length ? b[o] : 0;
            int W(long o) => B(o) | B(o + 1) << 8;
            long L(long o) => (uint)(W(o) | W(o + 2) << 16);
            int nOrd = W(32), nIns = W(34), nSmp = W(36), nPat = W(38), cwt = W(40), cmwt = W(42), flags = W(44), special = W(46);
            long at = 192 + nOrd;
            if (nOrd > 256 || nIns > 255 || nSmp > 4000 || nPat > 1000 || at + 4L * (nIns + nSmp + nPat) > b.Length) throw new ModuleException("The file's header is damaged.");
            var m = new Module
            {
                Kind = Kind.It, Title = ModReader.Text(b, 4, 26), Format = "Impulse Tracker module", Speed = B(50) == 0 ? 6 : B(50), Tempo = Math.Max(31, B(51)), GlobalVolume = Math.Min(128, B(48)) / 2.0,
                Linear = (flags & 8) != 0, OldEffects = (flags & 16) != 0, CompatG = (flags & 32) != 0, UseInstruments = (flags & 4) != 0,
            };
            for (int i = 0; i < nOrd; i++) m.Orders.Add(B(192 + i) switch { 254 => Module.Skip, 255 => Module.End, var o => o });
            if (m.Orders.All(o => o < 0)) throw new ModuleException("The song has no positions to play.");
            // Zxx: 00-7F goes through one of 16 macros (SFx picks one), 80-FF are fixed ones.
            // Kept: those that set the filter.  1 = cutoff, 2 = resonance; fixed ones 0-127 = that cutoff, 1000 up = that resonance.
            m.Macro = new int[16]; m.Macro[0] = 1; m.FixedMacro = Enumerable.Range(0, 128).Select(i => i < 16 ? 1000 + 8 * i : -1).ToArray();
            if ((special & 8) != 0 || (flags & 0x80) != 0)
            {
                long o = at + 4L * (nIns + nSmp + nPat); if ((special & 2) != 0) o += 2 + 8 * W(o);
                string Text(int i) { var t = new StringBuilder(); for (int k = 0; k < 32 && B(o + 32 * i + k) is var ch && ch != 0; k++) if (ch != ' ') t.Append((char)ch); return t.ToString(); }
                if (o + 4896 <= b.Length)
                {
                    for (int i = 0; i < 16; i++) m.Macro[i] = Text(9 + i) switch { "F0F000z" => 1, "F0F001z" => 2, _ => 0 };
                    for (int i = 0; i < 128; i++)
                    {
                        string t = Text(25 + i); m.FixedMacro[i] = -1;
                        if (t.Length >= 8 && t.StartsWith("F0F00") && t[5] is ('0' or '1') && int.TryParse(t.Substring(6, 2), System.Globalization.NumberStyles.HexNumber, null, out int v) && v < 128) m.FixedMacro[i] = (t[5] - '0') * 1000 + v;
                    }
                }
            }

            // ── Patterns ─────────────────────────────────────────────────────
            bool cut = false; int top = 0; var raw = new List<Cell[,]>();
            for (int p = 0; p < nPat; p++)
            {
                long o = L(at + 4L * (nIns + nSmp + p));
                if (o == 0) { raw.Add(new Cell[64, 64]); continue; }
                int rows = W(o + 2); if (rows is 0 or > 1024 || o + 8 > b.Length) { cut = true; raw.Add(new Cell[64, 64]); continue; }
                var a = new Cell[rows, 64]; raw.Add(a); long q = o + 8, end = Math.Min(b.Length, q + W(o));
                var mask = new int[64]; var last = new Cell[64]; for (int c = 0; c < 64; c++) last[c].Note = 0;
                int r = 0;
                while (r < rows)
                {
                    if (q >= end) { cut |= q >= b.Length; break; }
                    int v = B(q++); if (v == 0) { r++; continue; }
                    int c = (v - 1) & 63; if ((v & 128) != 0) mask[c] = B(q++);
                    int k = mask[c]; ref var z = ref last[c]; ref var x = ref a[r, c];
                    if ((k & 1) != 0) { int n = B(q++); z.Note = n < 120 ? n + 1 : n == 255 ? 255 : n == 254 ? Cut : n == 253 ? 0 : Fade; }     // 253 is its empty note
                    if ((k & 2) != 0) z.Ins = B(q++);
                    if ((k & 4) != 0) z.Vol = B(q++);
                    if ((k & 8) != 0) { z.Cmd = B(q++); z.Arg = B(q++); if (z.Cmd > 26) z.Cmd = 0; }
                    if ((k & 0x11) != 0) x.Note = z.Note;
                    if ((k & 0x22) != 0) x.Ins = z.Ins;
                    if ((k & 0x44) != 0) { x.HasVol = true; x.Vol = z.Vol; }
                    if ((k & 0x88) != 0) { x.Cmd = z.Cmd; x.Arg = z.Cmd == 0 ? 0 : z.Arg; }
                    if (!x.Empty) top = Math.Max(top, c + 1);
                }
            }
            // Channels that are never used stay out.  Muted ones are silent, but still steer the song.
            m.Channels = Math.Max(1, top); int ch = m.Channels;
            foreach (var a in raw)
            {
                var t = new Cell[a.GetLength(0), ch]; m.Patterns.Add(t);
                for (int r = 0; r < t.GetLength(0); r++) for (int c = 0; c < ch; c++) t[r, c] = a[r, c];
            }
            m.Off = Enumerable.Range(0, ch).Select(c => B(64 + c) >= 128).ToArray();
            bool stereo = (flags & 1) != 0;
            m.Pan = Enumerable.Range(0, ch).Select(c => (B(64 + c) & 127) is var p && !stereo || p > 64 ? 0 : p / 32.0 - 1).ToArray();
            m.ChannelVolume = Enumerable.Range(0, ch).Select(c => Math.Min(64, B(128 + c))).ToArray();
            if (cut) rep.Add("Parts of the module are missing because the file ends early or is damaged");

            // ── Instruments ──────────────────────────────────────────────────
            for (int i = 0; i < nIns; i++)
            {
                long o = L(at + 4L * i); var x = new ItInstrument(); m.ItInstruments.Add(x);
                if (o == 0 || o + 0x130 > b.Length) continue;
                x.Name = ModReader.Text(b, (int)o + 32, 26);
                for (int k = 0; k < 120; k++) { x.Notes[k] = Math.Min(119, B(o + 0x40 + 2 * k)); x.Samples[k] = B(o + 0x41 + 2 * k); }
                if (cmwt < 0x200)
                {
                    int f = B(o + 0x11); x.Fadeout = W(o + 0x18) * 2; x.NewNote = B(o + 0x1A) & 3; x.DupCheck = B(o + 0x1B) != 0 ? 1 : 0;
                    var pts = new List<int>();
                    for (int k = 0; k < 25 && B(o + 0x1F8 + 2 * k) != 255; k++) { pts.Add(B(o + 0x1F8 + 2 * k)); pts.Add(Math.Min(64, B(o + 0x1F9 + 2 * k))); }
                    if ((f & 1) != 0 && pts.Count > 0)
                    {
                        x.Volume.Points = pts.ToArray();
                        if ((f & 2) != 0) (x.Volume.LoopStart, x.Volume.LoopEnd) = (B(o + 0x12), B(o + 0x13));
                        if ((f & 4) != 0) (x.Volume.SusStart, x.Volume.SusEnd) = (B(o + 0x14), B(o + 0x15));
                    }
                    continue;
                }
                x.NewNote = B(o + 0x11) & 3; x.DupCheck = B(o + 0x12) & 3; x.DupAction = B(o + 0x13) & 3; x.Fadeout = W(o + 0x14);
                x.PanSep = (sbyte)B(o + 0x16); x.PanCentre = B(o + 0x17); x.GlobalVolume = Math.Min(128, B(o + 0x18)); x.DefPan = B(o + 0x19) < 128 ? Math.Min(64, B(o + 0x19)) : -1;
                x.RandomVolume = Math.Min(100, B(o + 0x1A)); x.RandomPan = Math.Min(64, B(o + 0x1B));
                if (B(o + 0x3A) >= 128) x.Cutoff = B(o + 0x3A) & 127; if (B(o + 0x3B) >= 128) x.Resonance = B(o + 0x3B) & 127;
                ItEnvelope Env(long e, int zero, out int f)
                {
                    var v = new ItEnvelope(); f = B(e); int n = Math.Min(25, B(e + 1));
                    if ((f & 1) == 0 || n == 0) return v;
                    v.Points = Enumerable.Range(0, n).SelectMany(k => new[] { W(e + 7 + 3 * k), Math.Clamp((sbyte)B(e + 6 + 3 * k) + zero, 0, 64) }).ToArray();
                    if ((f & 2) != 0) (v.LoopStart, v.LoopEnd) = (B(e + 2), B(e + 3));
                    if ((f & 4) != 0) (v.SusStart, v.SusEnd) = (B(e + 4), B(e + 5));
                    v.Carry = (f & 8) != 0; return v;
                }
                x.Volume = Env(o + 0x130, 0, out _); x.Pan = Env(o + 0x182, 32, out _); x.Pitch = Env(o + 0x1D4, 32, out int pf); x.PitchIsFilter = (pf & 0x80) != 0;
            }

            // ── Samples ──────────────────────────────────────────────────────
            int two = 0;
            for (int i = 0; i < nSmp; i++)
            {
                long o = L(at + 4L * (nIns + i)); var s = new Sample { Volume = 0, Rate = 8363, Root = 81, DefPan = -1 }; m.Samples.Add(s);
                if (o == 0 || o + 80 > b.Length) continue;
                int f = B(o + 0x12), cvt = B(o + 0x2E); long n = L(o + 0x30), data = L(o + 0x48);
                s.Name = ModReader.Text(b, (int)o + 0x14, 26); if (s.Name.Length == 0) s.Name = ModReader.Text(b, (int)o + 4, 12);
                s.GlobalVolume = Math.Min(64, B(o + 0x11)); s.Volume = Math.Min(64, B(o + 0x13)); if (B(o + 0x2F) >= 128) s.DefPan = Math.Min(64, B(o + 0x2F) & 127);
                s.VibRate = B(o + 0x4C); s.VibDepth = B(o + 0x4D); s.VibSweep = B(o + 0x4E); s.VibType = B(o + 0x4F) & 3;
                long c5 = L(o + 0x3C); s.Rate = c5 is > 0 and < 2_000_000 ? (int)c5 : 8363;
                if ((f & 1) == 0 || n == 0) continue;
                bool wide = (f & 2) != 0, stereoS = (f & 4) != 0, packed = (f & 8) != 0, adpcm = cvt == 255 && !wide; int w = wide ? 2 : 1;
                n = Math.Min(n, 100_000_000); bool shortData = false; long q = data;
                short[] Side()
                {
                    if (packed) return Unpack(b, ref q, (int)Math.Min(n, Math.Max(0, b.Length - q) * 64L), wide, (cvt & 4) != 0, ref shortData);
                    if (adpcm) { long h = Math.Min(n, Math.Max(0, (b.Length - q - 16) * 2)); shortData |= h < n; return h > 0 ? ModReader.Unpack(b, (int)q, (int)h) : Array.Empty<short>(); }
                    long have = Math.Clamp((b.Length - q) / w, 0, n); shortData |= have < n; var d = new short[have]; int acc = 0;
                    for (long k = 0; k < have; k++)
                    {
                        int v = wide ? ((cvt & 2) != 0 ? B(q + 2 * k) << 8 | B(q + 2 * k + 1) : W(q + 2 * k)) : B(q + k);
                        if ((cvt & 4) != 0) v = acc += v; else if ((cvt & 1) == 0) v += wide ? 32768 : 128;
                        d[k] = wide ? (short)v : (short)((sbyte)v << 8);
                    }
                    q += have * w; return d;
                }
                s.Data = Side();
                if (stereoS) { two++; var r = Side(); for (int k = 0; k < s.Data.Length; k++) s.Data[k] = (short)((s.Data[k] + (k < r.Length ? r[k] : 0)) / 2); }
                if (shortData) rep.Add("Samples were cut short because the file ends early or is damaged", $"sample {i + 1}");
                long len = s.Data.Length, ls = L(o + 0x34), le = Math.Min(len, L(o + 0x38)), ss = L(o + 0x40), se = Math.Min(len, L(o + 0x44));
                bool loop = (f & 16) != 0 && le > ls, sus = (f & 32) != 0 && se > ss;
                if (sus) { s.SusStart = (int)ss; s.SusEnd = (int)se; s.SusPing = (f & 128) != 0; }
                if (loop) { s.LoopStart = (int)ls; s.LoopLength = (int)(le - ls); }
                if (loop && (f & 64) != 0)          // back and forth: written out, there and back, the first point once
                {
                    s.Data = s.Data.Take((int)le).Concat(s.Data.Skip((int)ls).Take((int)(le - ls)).Reverse().Take((int)(le - ls) - 1)).ToArray(); s.LoopLength = Math.Max(1, 2 * s.LoopLength - 1);
                    if (s.SusEnd > le) rep.Add("A sustain loop that reaches past a back-and-forth loop plays part of that loop", $"sample {i + 1}");
                }
            }
            m.SampleNames = m.Samples.Select(s => s.Name).ToList();
            if (two > 0) rep.Add($"Stereo samples were mixed to mono ({two})");
            return m;
        }

        // Impulse Tracker 2.14's sample compression, and 2.15's, which takes the differences twice.
        // Blocks of 32 KB, each with a bit width that changes on the way.
        static short[] Unpack(byte[] b, ref long at, int count, bool wide, bool twice, ref bool cut)
        {
            var d = new short[count]; int done = 0, full = wide ? 17 : 9, perBlock = wide ? 0x4000 : 0x8000;
            while (done < count)
            {
                if (at + 2 > b.Length) { cut = true; break; }
                int size = b[at] | b[at + 1] << 8; long p = at + 2, end = Math.Min(b.Length, p + size); at = p + size;
                uint buf = 0; int bits = 0, width = full, d1 = 0, d2 = 0, stop = Math.Min(count, done + perBlock); bool dry = false;
                int Take(int n)
                {
                    int v = 0;
                    for (int got = 0; got < n;)
                    {
                        if (bits == 0) { if (p >= end) { dry = true; return 0; } buf = b[p++]; bits = 8; }
                        int k = Math.Min(n - got, bits); v |= (int)(buf & ((1u << k) - 1)) << got; buf >>= k; bits -= k; got += k;
                    }
                    return v;
                }
                while (done < stop && !dry)
                {
                    int v = Take(width); if (dry) break;
                    if (width < 7)
                    {
                        if (v == 1 << (width - 1)) { int w = Take(wide ? 4 : 3) + 1; width = w < width ? w : w + 1; continue; }
                    }
                    else if (width < full)
                    {
                        int border = ((wide ? 0xFFFF : 0xFF) >> (full - width)) - (wide ? 8 : 4);
                        if (v > border && v <= border + (wide ? 16 : 8)) { v -= border; width = v < width ? v : v + 1; continue; }
                    }
                    else if ((v & 1 << (full - 1)) != 0) { width = (v + 1) & 0xFF; if (width == 0 || width > full) { dry = true; break; } continue; }
                    int s = width < (wide ? 16 : 8) ? v << (32 - width) >> (32 - width) : wide ? (short)v : (sbyte)v;
                    d1 += s; d2 += d1; int y = twice ? d2 : d1;
                    d[done++] = wide ? (short)y : (short)((sbyte)y << 8);
                }
                if (dry) { cut = true; done = stop; }
            }
            return d;
        }
    }
}
