// SPDX-License-Identifier: GPL-3.0-or-later
// ProTracker .mod and its multi-channel relatives.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace PedalReTracker
{
    public static class ModReader
    {
        static int ChannelsOf(string id)
        {
            switch (id)
            {
                case "M.K.": case "M!K!": case "M&K!": case "N.T.": case "FLT4": case "4CHN": return 4;
                case "OCTA": case "CD81": case "FLT8": return 8;
                case "CD61": return 6;
                case "FA04": case "FA06": case "FA08": return id[3] - '0';
            }
            bool D(char c) => c >= '0' && c <= '9';
            if (id.EndsWith("CHN") && D(id[0]) && id[0] > '0') return id[0] - '0';
            if ((id.EndsWith("CH") || id.EndsWith("CN")) && D(id[0]) && D(id[1])) return (id[0] - '0') * 10 + id[1] - '0';
            if (id.StartsWith("TDZ") && id[3] >= '1' && id[3] <= '9') return id[3] - '0';
            return 0;
        }

        internal static string Text(byte[] b, int o, int n)
        {
            var s = Encoding.Latin1.GetString(b, o, n);
            int z = s.IndexOf('\0'); if (z >= 0) s = s.Substring(0, z);
            return new string(s.Select(c => c < 32 || (c >= 127 && c < 160) ? ' ' : c).ToArray()).Trim();
        }

        /// <summary>16 step sizes, then two steps to a byte.</summary>
        internal static short[] Unpack(byte[] b, int at, int n)
        {
            var d = new short[n]; sbyte acc = 0;
            for (int q = 0; q < n; q++) { acc = (sbyte)(acc + (sbyte)b[at + (b[at + 16 + q / 2] >> 4 * (q & 1) & 15)]); d[q] = (short)(acc << 8); }
            return d;
        }

        public static Module Read(byte[] b, Report rep)
        {
            if (b.Length < 1084) throw new ModuleException("The file is too short to be a ProTracker module.");
            if (Encoding.ASCII.GetString(b, 0, 4) == "PP20")
                throw new ModuleException("The file is packed with PowerPacker. Unpack it first.");
            string id = Encoding.Latin1.GetString(b, 1080, 4);
            int ch = ChannelsOf(id);
            if (ch == 0)
                throw new ModuleException("Not a module this version can read. It reads .mod, .s3m, .xm, .it and .med (OctaMED) files; a .mod needs 31 samples " +
                                          "(M.K., 4CHN, 6CHN, 8CHN and so on). Older 15-sample Soundtracker files have no marker and are not supported yet.");
            if (ch > 32) throw new ModuleException($"{ch} channels: 32 is the most.");

            var m = new Module { Title = Text(b, 0, 20), Format = $"ProTracker module ({id})", Channels = ch };
            m.FastTracker = id[0] >= '0' && id[0] <= '9' || id.StartsWith("TDZ");       // FastTracker, TakeTracker and their like
            m.Pan = Enumerable.Range(0, ch).Select(c => (c & 3) is 0 or 3 ? -1.0 : 1).ToArray();     // L R R L

            int len = b[950];
            if (len == 0 || len > 128) throw new ModuleException("The song length in the file is not valid.");
            m.Orders = b.Skip(952).Take(len).Select(x => (int)x).ToList();
            // 127 is what ProTracker writes there, 120 what older trackers did.
            m.Restart = b[951] < len && b[951] != 120 && b[951] != 127 ? b[951] : 0;

            int np = b.Skip(952).Take(128).Where(x => x < 128).DefaultIfEmpty((byte)0).Max() + 1;
            bool flt8 = id == "FLT8";       // each pattern is stored as two 4-channel ones
            if (flt8) { m.Orders = m.Orders.Select(x => x / 2).ToList(); np = (np + 1) / 2; }
            int start = id.StartsWith("FA0") ? 1088 : 1084;     // Digital Tracker has four more bytes
            int sampleBytes = Enumerable.Range(0, 31).Sum(i => (b[42 + 30 * i] << 8 | b[43 + 30 * i]) * 2);
            // Mod's Grave saved 8 channels under the 4-channel marker; only the file's size and a restart byte of 0 tell.
            if (id == "M.K." && b[951] == 0 && b.Length == start + np * 2048 + sampleBytes && sampleBytes > 0)
            {
                ch = m.Channels = 8; m.Format = "ProTracker module (M.K., 8 channels)"; m.FastTracker = true;
                m.Pan = Enumerable.Range(0, ch).Select(c => (c & 3) is 0 or 3 ? -1.0 : 1).ToArray();
            }
            int patBytes = 64 * 4 * ch;
            int need = m.Orders.Max() + 1;
            // Junk after the song length can claim more patterns than there are.
            if (start + np * patBytes + sampleBytes > b.Length && need < np && start + need * patBytes + sampleBytes <= b.Length) np = need;
            if (start + (long)need * patBytes > b.Length) throw new ModuleException("The file ends in the middle of its patterns.");
            np = Math.Min(np, (b.Length - start) / patBytes);

            int odd = 0, notes = 0, mad = 0; string oddAt = null;
            for (int p = 0; p < np; p++)
            {
                var cells = new Cell[64, ch];
                for (int r = 0; r < 64; r++)
                    for (int c = 0; c < ch; c++)
                    {
                        int o = start + p * patBytes + (flt8 ? (c < 4 ? 0 : 1024) + (r * 4 + (c & 3)) * 4 : (r * ch + c) * 4);
                        int per = (b[o] & 15) << 8 | b[o + 1];
                        var k = new Cell { Ins = (b[o] & 0xF0) | b[o + 2] >> 4, Cmd = b[o + 2] & 15, Arg = b[o + 3] };
                        if (per > 0)
                        {
                            notes++; if (per < 50) mad++;
                            double n = 12 + 12 * Math.Log2(856.0 / per);        // from C-0
                            int note = (int)Math.Round(n);
                            if (Math.Abs(n - note) > 0.3) { odd++; oddAt ??= $"pattern {p} row {r} channel {c + 1}"; }
                            k.Note = Math.Clamp(note, 0, 118) + 1;
                        }
                        cells[r, c] = k;
                    }
                m.Patterns.Add(cells);
            }
            if (mad * 4 > notes) throw new ModuleException("It has a ProTracker marker, but its notes are stored in some other way (a packed module, or one from Unic Tracker). A recent OpenMPT may be able to open it and save it as a .mod.");
            for (int i = 0; i < odd; i++) rep.Add("A pitch between two notes was moved to the nearest note", oddAt);

            int at = start + np * patBytes;
            for (int i = 0; i < 31; i++)
            {
                int h = 20 + 30 * i; int W(int o) => b[h + o] << 8 | b[h + o + 1];
                int n = W(22) * 2, ls = W(26) * 2, ll = W(28) * 2;
                // ModPlug Tracker's packed samples: a mark, 16 step sizes, then two steps to a byte.
                bool packed = n > 0 && at + 21 <= b.Length && Encoding.ASCII.GetString(b, at, 5) == "ADPCM";
                int have = packed ? Math.Min(n, (b.Length - at - 21) * 2) : Math.Clamp(b.Length - at, 0, n);
                if (have < n) rep.Add("Samples were cut short because the file ends early", $"sample {i + 1}");
                var s = new Sample { Name = Text(b, h, 22), Volume = Math.Min(64, (int)b[h + 25]), Finetune = (b[h + 24] & 15) is var f && f > 7 ? f - 16 : f };
                if (id == "M&K!") s.Finetune = (sbyte)b[h + 24] / -2.0;     // His Master's Noise: signed, upside down and half the size
                s.Data = new short[have];
                if (packed) s.Data = Unpack(b, at + 5, have);
                else for (int q = 0; q < have; q++) s.Data[q] = (short)((sbyte)b[at + q] << 8);
                if (ll > 2 && have > 0)
                {
                    if (ls >= have) { ls = 0; ll = Math.Min(ll, have); }
                    s.LoopStart = ls; s.LoopLength = Math.Min(ll, have - ls);
                    s.PlayWholeFirst = ls == 0 && s.LoopLength < have;
                }
                at += packed ? 21 + (n + 1) / 2 : have;
                m.Samples.Add(s);
            }
            return m;
        }
    }
}
