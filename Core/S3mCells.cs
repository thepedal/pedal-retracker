// SPDX-License-Identifier: GPL-3.0-or-later
// Scream Tracker 3 cells for Pedal Tracker's Scream Tracker 3 mode.
//
// Two things make this more than copying.  A Pedal Tracker sits at one pan
// position, so a channel that pans during the song moves to another machine, at
// its next note.  And in Scream Tracker an argument of 00 means "the last one",
// where any command counts, also those that are not in the song any more (jumps,
// pan) or were left behind in another machine.  So the memory Scream Tracker
// would have and the one Pedal Tracker will have are both followed, and a 00 is
// written out wherever they differ.
using System;
using System.Collections.Generic;
using System.Linq;

namespace PedalReTracker
{
    /// <summary>Which machine plays each channel, row by row.</summary>
    sealed class Placement
    {
        public sealed class Group { public string Name; public double Pan; public int[] Channels; public int Rev, Dly; public double L = 1, R = 1; }        // Rev, Dly: a Polyend project's sends; L, R: how loud its panned notes are there
        public List<Group> Groups = new();
        // One machine for up to 16 channels: the tracks pan themselves.  Each channel's pan, row by row; otherwise null.
        public List<double[,]> At; public bool Follow; public int Separation = 100;     // Follow: the module's pan commands stay
        public List<int[,]> Where = new();                  // [section][row, channel] = group, -1 = nowhere
        public double Peak; public string Data; public Func<int[], string> DataFor;             // .xm: the song's loudest point; the instruments' settings
        public List<(int section, int row, int channel, int group)> Cuts = new();   // a channel leaves a machine: stop its note there
    }

    public static partial class Converter
    {
        sealed class Memory { public int Last, Porta, VibSpeed, VibDepth, Offset; }

        static bool SharesMemory(int c) => c is >= 0x04 and <= 0x06 or >= 0x09 and <= 0x0C or >= 0x11 and <= 0x13;

        static List<Cell[,]> PrepareS3m(Module m, FlatSong f, Options o, Report rep, out SortedSet<int> used, out Placement place)
        {
            int ch = m.Channels; place = PlaceS3m(m, f, o, rep);
            var res = new List<Cell[,]>(); used = new();
            var ins = new int[ch]; var last = Enumerable.Repeat(-1, ch).ToArray();
            var real = Enumerable.Range(0, ch).Select(_ => new Memory()).ToArray(); var ours = new Dictionary<(int, int), Memory>();

            for (int si = 0; si < f.Sections.Count; si++)
            {
                var s = f.Sections[si]; var a = new Cell[s.Rows.Count, ch]; res.Add(a);
                for (int r = 0; r < s.Rows.Count; r++)
                {
                    var pr = s.Rows[r];
                    for (int c = 0; c < ch; c++)
                    {
                        var k = m.Patterns[s.Pattern][pr.Row, c]; string at = $"pattern {s.Pattern} row {pr.Row} channel {c + 1}";
                        if (pr.Repeat) { k.Note = k.Ins = 0; k.HasVol = false; if (k.Cmd == 0x0F) k.Cmd = k.Arg = 0; }
                        if (k.Ins > m.Samples.Count) { k.Ins = m.Samples.Count + 1; rep.Add("Sample numbers the file does not have; they play as silence", at); }
                        // An empty sample changes nothing unless it comes with a note of its own.
                        if (k.Ins > 0 && (k.Ins > m.Samples.Count || m.Samples[k.Ins - 1].Data.Length == 0) && (k.Note is 0 or 255 || k.Cmd is 0x07 or 0x0C)) k.Ins = 0;
                        if (k.Ins > 0) { ins[c] = k.Ins; used.Add(k.Ins); }
                        else if (k.Note is > 0 and < 255 && ins[c] == 0) { k.Note = 0; rep.Add("Notes with no sample chosen yet were left out", at); }

                        int g = place.Where[si][r, c];
                        if (g < 0) { a[r, c] = default; continue; }
                        if (g != last[c]) { if (last[c] >= 0) place.Cuts.Add((si, r, c, last[c])); last[c] = g; }
                        if (!ours.TryGetValue((c, g), out var my)) ours[(c, g)] = my = new Memory();
                        bool own = k.HasPan && !(k.Cmd == 0x18 || k.Cmd == 0x13 && k.Arg >> 4 == 8);      // a pan in the volume column has no command
                        Command(m, ref k, real[c], my, pr, c, at, rep, place.At != null && place.Separation == 100);
                        k.HasPan &= own || place.Separation < 100;
                        a[r, c] = k;
                    }
                }
            }
            return res;
        }

        static void Command(Module m, ref Cell k, Memory real, Memory my, PlayedRow pr, int c, string at, Report rep, bool pan)
        {
            int cmd = k.Cmd, a = k.Arg;
            if (a > 0) real.Last = a;
            if (cmd == 0) { k.Arg = 0; return; }
            if (SharesMemory(cmd)) a = real.Last;       // 00 = the last one, of any command
            int x = a >> 4, y = a & 15; string drop = null; bool gone = false;
            switch (cmd)
            {
                case 0x01: gone = a == 0 || c != pr.SpeedChannel; break;
                case 0x18: gone = !pan || a > 0x80 && a != 0xA4; break;
                case 0x02: case 0x03: case 0x14: case 0x16: gone = true; break;
                case 0x13:
                    switch (x)
                    {
                        case 0x8: gone = !pan; break;
                        case 0x0: case 0xB: case 0xE: gone = true; break;
                        case 0x1: gone = true; if (y != 0) drop = "Glissando (S1x) is not supported in Pedal Tracker's Scream Tracker 3 mode"; break;
                        case 0x2: case 0x3: case 0x4: case 0xC: case 0xD: break;
                        default: gone = true; drop = $"S{x:X}x is not supported by Pedal Tracker"; break;
                    }
                    break;
                case 0x0D: case 0x0E: case 0x10: case 0x17: case 0x19: case 0x1A:
                    gone = true; drop = $"{(char)(64 + cmd)}xx is not a Scream Tracker 3 command and was left out"; break;
            }
            if (drop != null) rep.Add(drop, at);
            if (gone) { k.Cmd = k.Arg = 0; return; }

            // Pattern columns stop at FE.
            if (a == 255)
            {
                if (cmd == 0x04) a = 0xEF;              // a fine slide up by 15: 14 is the nearest
                else a = 254;
                if (cmd is not (0x07 or 0x0F)) rep.Add("Arguments of FF became the nearest a pattern can hold", at);
            }
            switch (cmd)
            {
                case 0x07: if (a > 0) real.Porta = a; else if (my.Porta != real.Porta) a = real.Porta; if (a > 0) my.Porta = a; break;
                case 0x0F: if (a > 0) real.Offset = a; else if (my.Offset != real.Offset) a = real.Offset; if (a > 0) my.Offset = a; break;
                case 0x08:
                case 0x15:
                    if (x > 0) real.VibSpeed = x; else if (my.VibSpeed != real.VibSpeed) x = real.VibSpeed;
                    if (y > 0) real.VibDepth = y; else if (my.VibDepth != real.VibDepth) y = real.VibDepth;
                    if (x > 0) my.VibSpeed = x; if (y > 0) my.VibDepth = y;
                    a = x << 4 | y; if (a == 255) a = 254;
                    break;
                default:
                    if (!SharesMemory(cmd)) break;
                    if (k.Arg == 0 && my.Last == a) a = 0;          // the module's own 00 will do
                    else if (a > 0) my.Last = a;
                    break;
            }
            k.Arg = a;

            // Fast volume slides (Scream Tracker 3.00, or a switch in the song) also run on the first tick:
            // a fine slide in the second column does that.
            if (m.FastSlides && cmd == 0x04)
            {
                int v = a > 0 ? a : my.Last; x = v >> 4; y = v & 15;
                if (x == 0 && y is > 0 and < 15 || y == 0 && x is > 0 and < 15)
                {
                    k.Cmd2 = 0x04; k.Arg2 = y > 0 ? 0xF0 | y : x << 4 | 0xF;
                    k.Arg = v; my.Last = k.Arg2;
                }
            }
        }

        // ── Pan ──────────────────────────────────────────────────────────────
        static Placement PlaceS3m(Module m, FlatSong f, Options o, Report rep)
        {
            const int None = -1, Mid = 15;
            int ch = m.Channels; var p = new Placement();
            int Key(double pan) { int q = (int)Math.Round((pan + 1) * 15); return q is >= 14 and <= 16 ? Mid : q; }     // S87 and S88 both mean centre
            var want = m.Pan.Select(Key).ToArray(); var now = Enumerable.Repeat(None, ch).ToArray(); var notes = new int[ch];
            var keys = new List<int[,]>(); var exact = (double[])m.Pan.Clone(); var at = new List<double[,]>(); if (o.Layout == Layout.Track) rep = new Report();      // nothing to approximate

            foreach (var s in f.Sections)
            {
                var w = new int[s.Rows.Count, ch]; keys.Add(w); var e = new double[s.Rows.Count, ch]; at.Add(e);
                for (int r = 0; r < s.Rows.Count; r++)
                    for (int c = 0; c < ch; c++)
                    {
                        var k = m.Patterns[s.Pattern][s.Rows[r].Row, c];
                        bool note = !s.Rows[r].Repeat && k.Note is > 0 and < 255;
                        if (note) notes[c]++;
                        if (k.HasPan) exact[c] = k.Pan;
                        e[r, c] = exact[c];
                        if (k.HasPan)
                        {
                            int q = Key(k.Pan);
                            if (o.Layout == Layout.Channel) { if (q != want[c]) rep.Add("Panning during the song is left out with --layout channel", $"pattern {s.Pattern} row {s.Rows[r].Row} channel {c + 1}"); }
                            else want[c] = q;
                        }
                        bool move = note && (now[c] == None || (k.Ins > 0 && k.Cmd is not (0x07 or 0x0C)));
                        if (move) now[c] = want[c];
                        else if (now[c] != None && want[c] != now[c] && k.HasPan) rep.Add("Panning while a note sounds takes effect at the channel's next note", $"pattern {s.Pattern} row {s.Rows[r].Row} channel {c + 1}");
                        w[r, c] = now[c];
                    }
            }
            if (o.Layout == Layout.Track) return Tracks(m, f, o, p, at, notes);
            Backfill(keys, ch);

            var seen = new SortedSet<int>(); foreach (var w in keys) foreach (int q in w) if (q != None) seen.Add(q);
            int Coarse(int q) => q;
            Func<int, int> map = Coarse;
            if (seen.Count > 6)
            {
                int[] five = { 0, 7, Mid, 23, 30 };
                map = q => five.MinBy(z => Math.Abs(z - q));
                rep.Add("Panning is rounded to five positions, to keep the number of machines down");
            }

            return Group(m, o, p, keys, notes, map, q => q == Mid ? 0 : q / 15.0 - 1);
        }

        // One machine for every 16 channels that play.
        static Placement Tracks(Module m, FlatSong f, Options o, Placement p, List<double[,]> at, int[] notes)
        {
            p.At = at; p.Separation = o.Separation;
            var use = Enumerable.Range(0, m.Channels).Where(c => notes[c] > 0).ToArray();
            int size = o.Layout == Layout.Channel ? 1 : MaxTracks;
            for (int i = 0; i < use.Length; i += size) p.Groups.Add(new Placement.Group { Name = size == 1 ? $"Ch{use[i] + 1:00}_{Side(m.Pan[use[i]])}" : "Tracker" + (i > 0 ? $"_{i / size + 1}" : ""), Channels = use.Skip(i).Take(size).ToArray() });
            foreach (var s in f.Sections)
            {
                var w = new int[s.Rows.Count, m.Channels];
                for (int r = 0; r < s.Rows.Count; r++) for (int c = 0; c < m.Channels; c++) w[r, c] = Array.IndexOf(use, c) is var k && k >= 0 ? k / size : -1;
                p.Where.Add(w);
            }
            return p;
        }

        // The machines, one for each pan position, and who plays where.
        static Placement Group(Module m, Options o, Placement p, List<int[,]> keys, int[] notes, Func<int, int> map, Func<int, double> panOf)
        {
            const int None = -1; int ch = m.Channels;
            var seen = new SortedSet<int>(); foreach (var w in keys) foreach (int q in w) if (q != None) seen.Add(q);
            if (o.Layout == Layout.Channel)
            {
                for (int c = 0; c < ch; c++) if (notes[c] > 0) p.Groups.Add(new Placement.Group { Name = $"Ch{c + 1:00}_{Side(m.Pan[c])}", Pan = m.Pan[c], Channels = new[] { c } });
                foreach (var w in keys)
                {
                    var t = new int[w.GetLength(0), ch];
                    for (int r = 0; r < t.GetLength(0); r++) for (int c = 0; c < ch; c++) t[r, c] = p.Groups.FindIndex(g => g.Channels[0] == c);
                    p.Where.Add(t);
                }
                return p;
            }

            var at = new Dictionary<(int, int), int>();     // (pan, channel) -> group
            var places = seen.Select(map).Distinct().OrderBy(q => q).ToList();
            foreach (int q in places)
            {
                var here = Enumerable.Range(0, ch).Where(c => notes[c] > 0 && keys.Any(w => Enumerable.Range(0, w.GetLength(0)).Any(r => w[r, c] != None && map(w[r, c]) == q))).ToArray();
                double pan = panOf(q);
                bool only = places.Count(z => Math.Sign(panOf(z)) == Math.Sign(pan)) == 1;
                string name = pan == 0 ? "Centre" : (pan < 0 ? "Left" : "Right") + (only ? "" : $"_{Math.Abs(pan) * 100:0}");
                for (int i = 0; i < here.Length; i += MaxTracks)
                {
                    var part = here.Skip(i).Take(MaxTracks).ToArray();
                    foreach (int c in part) at[(q, c)] = p.Groups.Count;
                    p.Groups.Add(new Placement.Group { Name = name + (i > 0 ? $"_{i / MaxTracks + 1}" : ""), Pan = pan, Channels = part });
                }
            }
            foreach (var w in keys)
            {
                var t = new int[w.GetLength(0), ch];
                for (int r = 0; r < t.GetLength(0); r++) for (int c = 0; c < ch; c++) t[r, c] = w[r, c] != None && at.TryGetValue((map(w[r, c]), c), out int g) ? g : -1;
                p.Where.Add(t);
            }
            return p;
        }

        static void Backfill(List<int[,]> keys, int ch)
        {
            const int None = -1;
            // Rows before a channel's first note belong where that note will be.
            for (int c = 0; c < ch; c++)
            {
                int first = keys.SelectMany(w => Enumerable.Range(0, w.GetLength(0)).Select(r => w[r, c])).FirstOrDefault(q => q != None, None);
                foreach (var w in keys) for (int r = 0; r < w.GetLength(0) && first != None; r++) if (w[r, c] == None) w[r, c] = first;
            }
        }

        internal static char Side(double pan) => pan < -0.05 ? 'L' : pan > 0.05 ? 'R' : 'C';

        // ── Level ────────────────────────────────────────────────────────────
        // The loudest the song can get, row by row: every sample that may still be
        // sounding, at its peak and its volume.  Much closer than all channels at full.
        static double PeakS3m(Module m, FlatSong f, Placement p, double sep)
        {
            var top = m.Samples.Select(s => s.Data.Length == 0 ? 0 : s.Data.Max(v => Math.Abs((int)v)) / 32768.0).ToArray();
            int ch = m.Channels; var amp = new double[ch]; var left = new double[ch]; var ins = new int[ch]; double peak = 0;
            for (int si = 0; si < f.Sections.Count; si++)
                for (int r = 0; r < f.Sections[si].Rows.Count; r++)
                {
                    var pr = f.Sections[si].Rows[r]; double secs = pr.Speed * 2.5 / pr.Tempo, l = 0, rt = 0;
                    for (int c = 0; c < ch; c++)
                    {
                        int g = p.Where[si][r, c]; if (g < 0) continue;
                        var k = m.Patterns[f.Sections[si].Pattern][pr.Row, c]; double was = left[c] > 0 ? amp[c] : 0;
                        if (!pr.Repeat)
                        {
                            if (k.Ins > 0 && k.Ins <= m.Samples.Count) { ins[c] = k.Ins; amp[c] = m.Samples[k.Ins - 1].Volume / 64.0 * top[k.Ins - 1]; }
                            if (ins[c] > 0 && (k.HasVol || k.Cmd is 0x04 or 0x0B or 0x0C or 0x11 or 0x12)) amp[c] = (k.HasVol && k.Cmd == 0 ? k.Vol / 64.0 : 1) * top[ins[c] - 1];
                            if (k.Note == 255) left[c] = 0;
                            else if (k.Note > 0 && ins[c] > 0)
                            {
                                var s = m.Samples[ins[c] - 1]; double rate = s.Rate * Math.Pow(2, (k.Note - 49) / 12.0);
                                left[c] = s.LoopLength > 0 ? 1e9 : s.Data.Length / Math.Max(1, rate);
                            }
                        }
                        double v = Math.Max(was, left[c] > 0 ? amp[c] : 0), pan = p.Groups[g].Pan * sep; left[c] -= secs;
                        if (p.At != null) { pan = p.At[si][r, c] * sep; l += v * (1 - pan); rt += v * (1 + pan); continue; }
                        l += v * Math.Sqrt(2) * Math.Cos((1 + pan) * Math.PI / 4); rt += v * Math.Sqrt(2) * Math.Sin((1 + pan) * Math.PI / 4);
                    }
                    peak = Math.Max(peak, Math.Max(l, rt) * pr.Global / 64.0);
                }
            return Math.Max(peak, 0.25);
        }
    }
}
