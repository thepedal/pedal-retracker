// SPDX-License-Identifier: GPL-3.0-or-later
// Scream Tracker 3 .s3m files.
using System;
using System.Linq;
using System.Text;

namespace PedalReTracker
{
    public static class S3mReader
    {
        public static bool Is(byte[] b) => b.Length > 96 && Encoding.ASCII.GetString(b, 44, 4) == "SCRM";

        public static Module Read(byte[] b, Report rep)
        {
            int W(int o) => o + 1 < b.Length ? b[o] | b[o + 1] << 8 : 0;
            uint L(int o) => (uint)(W(o) | W(o + 2) << 16);
            int nOrd = W(32), nIns = W(34), nPat = W(36), flags = W(38), cwt = W(40), ffi = W(42);
            int at = 96 + nOrd, pans = at + 2 * nIns + 2 * nPat;
            if (nOrd == 0 || nOrd > 256 || nIns > 255 || nPat > 256 || pans > b.Length) throw new ModuleException("The file's header is damaged.");

            var m = new Module { Kind = Kind.S3m, Title = ModReader.Text(b, 0, 28), Format = "Scream Tracker 3 module", Speed = b[49] is 0 or 255 ? 6 : b[49], Tempo = b[50] < 33 ? 125 : b[50], GlobalVolume = Math.Min(64, (int)b[48]) };
            m.FastSlides = (flags & 64) != 0 || cwt == 0x1300;
            if ((flags & 16) != 0) rep.Add("The module keeps to the Amiga's pitch limits; Pedal Tracker's Scream Tracker 3 mode does not");

            // Channels: 0-7 left, 8-15 right, then AdLib; 128 and up are switched off.
            var set = Enumerable.Range(0, 32).Select(c => (int)b[64 + c]).ToArray();
            int ch = 32; while (ch > 1 && set[ch - 1] >= 128) ch--;
            m.Channels = ch; m.Off = set.Take(ch).Select(s => s >= 128).ToArray();
            bool stereo = (b[51] & 128) != 0, table = b[53] == 252 && pans + 32 <= b.Length;
            m.Pan = Enumerable.Range(0, ch).Select(c => !stereo ? 0 : table && (b[pans + c] & 32) != 0 ? Pan15(b[pans + c] & 15) : set[c] < 8 ? Pan15(3) : set[c] < 16 ? Pan15(12) : 0).ToArray();

            for (int i = 0; i < nOrd; i++) m.Orders.Add(b[96 + i] switch { 254 => Module.Skip, 255 => Module.End, var o => o });
            if (m.Orders.All(o => o < 0)) throw new ModuleException("The song has no positions to play.");

            bool surround = false, cut = false;
            for (int p = 0; p < nPat; p++)
            {
                var cells = new Cell[64, ch]; m.Patterns.Add(cells);
                int o = W(at + 2 * nIns + 2 * p) * 16; if (o == 0) continue;
                o += 2;
                for (int r = 0; r < 64;)
                {
                    if (o >= b.Length) { cut = true; break; }
                    int w = b[o++]; if (w == 0) { r++; continue; }
                    int need = ((w & 32) != 0 ? 2 : 0) + ((w & 64) != 0 ? 1 : 0) + ((w & 128) != 0 ? 2 : 0);
                    if (o + need > b.Length) { cut = true; break; }
                    var k = new Cell();
                    if ((w & 32) != 0)
                    {
                        int n = b[o]; k.Note = n == 254 ? 255 : n < 254 && (n & 15) < 12 && n >> 4 < 10 ? (n >> 4) * 12 + (n & 15) + 1 : 0;
                        k.Ins = b[o + 1]; o += 2;
                    }
                    if ((w & 64) != 0)
                    {
                        int v = b[o++];
                        if (v <= 64) { k.HasVol = true; k.Vol = v; }
                        else if (v >= 128 && v <= 192) { k.HasPan = true; k.Pan = (v - 128) / 32.0 - 1; }
                    }
                    if ((w & 128) != 0)
                    {
                        k.Cmd = b[o] <= 26 ? b[o] : 0; k.Arg = b[o + 1]; o += 2;
                        if (k.Cmd == 0x18) { surround |= k.Arg == 0xA4; if (k.Arg <= 128) { k.HasPan = true; k.Pan = k.Arg / 64.0 - 1; } else if (k.Arg == 0xA4) { k.HasPan = true; k.Pan = 0; } }
                        if (k.Cmd == 0x13 && k.Arg >> 4 == 8) { k.HasPan = true; k.Pan = Pan15(k.Arg & 15); }
                    }
                    if ((w & 31) < ch && !m.Off[w & 31]) cells[r, w & 31] = k;
                }
            }
            if (cut) rep.Add("Patterns were cut short because the file ends early");
            if (surround) rep.Add("Surround (XA4) plays in the centre");

            int adlib = 0;
            for (int i = 0; i < nIns; i++)
            {
                int h = W(at + 2 * i) * 16; var s = new Sample(); m.Samples.Add(s);
                if (h == 0 || h + 80 > b.Length) continue;
                s.Name = ModReader.Text(b, h + 48, 28); if (s.Name.Length == 0) s.Name = ModReader.Text(b, h + 1, 12);
                if (b[h] >= 2) { adlib++; continue; }
                if (b[h] != 1) continue;
                int data = (b[h + 13] << 16 | W(h + 14)) * 16, f = b[h + 31]; long n = L(h + 16);
                bool two = (f & 2) != 0, wide = (f & 4) != 0, signed = ffi == 1; int size = wide ? 2 : 1;
                s.Volume = Math.Min(64, (int)b[h + 28]); s.Rate = L(h + 32) is var c2 && c2 > 0 && c2 < 1_000_000 ? (int)c2 : 8363;
                if (b[h + 30] == 4 && data + 16 <= b.Length)
                {
                    long have = Math.Min(n, (b.Length - data - 16) * 2L); s.Data = ModReader.Unpack(b, data, (int)have);
                }
                else if (b[h + 30] != 0) { rep.Add("Samples packed in a way this version can't read are silent", $"sample {i + 1}"); continue; }
                else
                {
                    long have = Math.Clamp((b.Length - (long)data) / size / (two ? 2 : 1), 0, n);
                    if (have < n) rep.Add("Samples were cut short because the file ends early", $"sample {i + 1}");
                    int At(long q) => wide ? (short)(signed ? W((int)(data + q * 2)) : W((int)(data + q * 2)) - 32768) : (sbyte)(signed ? b[data + q] : b[data + q] - 128) << 8;
                    s.Data = new short[have];
                    for (int q = 0; q < have; q++) s.Data[q] = (short)(two ? (At(q) + At(q + n)) / 2 : At(q));
                    if (two) rep.Add("Stereo samples were mixed to mono", $"sample {i + 1}");
                }
                if ((f & 1) != 0)
                {
                    long ls = L(h + 20), le = Math.Min(L(h + 24), s.Data.Length);
                    if (le > ls + 1) { s.LoopStart = (int)ls; s.LoopLength = (int)(le - ls); }
                }
            }
            if (adlib > 0) rep.Add($"AdLib instruments make no sound here ({adlib} in the file)");
            return m;
        }

        static double Pan15(int x) => x / 7.5 - 1;
    }
}
