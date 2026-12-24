// SPDX-License-Identifier: GPL-3.0-or-later
// Plays the module silently and writes down every row that is heard.  Jumps,
// breaks, pattern loops and pattern delays disappear: what is left is a list of
// sections (one per visit to a position), each a plain run of rows.
using System;
using System.Collections.Generic;

namespace PedalReTracker
{
    public sealed class PlayedRow
    {
        public int Row;                 // in the module's pattern
        public bool Repeat;             // an extra row made by a pattern delay
        public int Speed; public double Tempo, Global;    // in force on this row
        public bool Say;                // the speed differs from the row before, and no command in the pattern says so
        public int SpeedChannel = -1;   // the channel whose speed command won, if there is one here
    }

    public sealed class Section
    {
        public int Order, Pattern, Start;
        public List<PlayedRow> Rows = new();
    }

    public sealed class FlatSong
    {
        public List<Section> Sections = new();
        public int Length, LoopStart, Tpb;      // Tpb: rows to the beat, 0 = work it out
        public HashSet<int> Reached = new();
        public bool Loops = true;
        public double Seconds;
        public bool SpeedVaries, TempoVaries, GlobalVaries;
    }

    public static partial class Flattener
    {
        const int MaxRows = 100_000;

        // What a command does to the song as a whole.
        enum Act { None, Jump, Break, LoopMark, Loop, Delay, Speed, Tempo, Global, GlobalSlide, Stop }

        static (Act, int) ModAct(Module m, int cmd, int a)
        {
            int x = a >> 4, y = a & 15;
            switch (cmd)
            {
                case 0xB: return (Act.Jump, a);
                case 0xD: return (Act.Break, x * 10 + y);
                case 0xF: return a == 0 ? (Act.Stop, 0) : (a < 32 || m.VBlank ? Act.Speed : Act.Tempo, a);
                case 0xE when x == 6: return y == 0 ? (Act.LoopMark, 0) : (Act.Loop, y);
                case 0xE when x == 14: return (Act.Delay, y);
                case 0x10 when m.Kind == Kind.Xm: return (Act.Global, Math.Min(a, 64));
                case 0x11 when m.Kind == Kind.Xm: return (Act.GlobalSlide, a);
            }
            return (Act.None, 0);
        }

        static (Act, int) S3mAct(int cmd, int a)
        {
            int x = a >> 4, y = a & 15;
            switch (cmd)
            {
                case 0x01: return a > 0 ? (Act.Speed, a) : (Act.None, 0);
                case 0x02: return (Act.Jump, a);
                case 0x03: return (Act.Break, x * 10 + y);
                case 0x14: return a > 32 ? (Act.Tempo, a) : (Act.None, 0);
                case 0x16: return a <= 64 ? (Act.Global, a) : (Act.None, 0);
                case 0x13 when x == 0xB: return y == 0 ? (Act.LoopMark, 0) : (Act.Loop, y);
                case 0x13 when x == 0xE: return (Act.Delay, y);
            }
            return (Act.None, 0);
        }

        /// <summary>
        /// Before the CIA timer came into use, F20 and up was a slower speed, not a tempo.  Nothing in the
        /// file says so, but such a song played the modern way comes out absurdly long.
        /// </summary>
        public static FlatSong RunGuessing(Module m, Report rep, bool? vblank)
        {
            if (m.Kind != Kind.Mod) return Run(m, rep);
            m.VBlank = vblank ?? false;
            var own = new Report(); var f = Run(m, own);
            if (vblank == null && f.TempoVaries && f.Seconds > 600)
            {
                m.VBlank = true; var own2 = new Report(); var g = Run(m, own2);
                if (g.Seconds < f.Seconds) { f = g; own = own2; own.Add("Read as an early Amiga song, where F20 and up is a speed, because it would last over 10 minutes otherwise (--timing cia turns this off)"); }
                else m.VBlank = false;
            }
            rep.AddAll(own);
            return f;
        }

        public static FlatSong Run(Module m, Report rep)
        {
            if (m.Kind == Kind.It) return Finish(m, RunIt(m), rep);
            if (m.Kind == Kind.Poly) return Finish(m, RunPoly(m), rep);
            if (m.Kind == Kind.Med) return Finish(m, RunMed(m), rep);
            var f = new FlatSong(); bool xm = m.Kind == Kind.Xm, mod = m.Kind != Kind.S3m;      // mod: ProTracker's rules, most of which FastTracker 2 shares
            int ch = m.Channels, ord = 0, row = 0, speed = m.Speed, brk = 0; double tempo = m.Tempo, global = m.GlobalVolume;
            // ProTracker loops each channel on its own; Scream Tracker has one loop for all of them.
            var loopRow = new int[mod ? ch : 1]; var loopLeft = new int[loopRow.Length]; var mem = new int[ch];
            var visited = new Dictionary<(int, int, string), int>();   // the state of the pattern loops counts too
            Section sec = null;

            int Real(int o)
            {
                for (int tries = 0; tries <= 2 * m.Orders.Count; tries++)
                {
                    if (o >= m.Orders.Count || m.Orders[o] == Module.End) o = o == m.Restart ? 0 : m.Restart;
                    else if (m.Orders[o] == Module.Skip) o++;
                    else return o;
                }
                throw new ModuleException("The song has no positions to play.");
            }

            ord = Real(0);
            while (true)
            {
                var here = (ord, row, string.Join(",", loopLeft) + (xm && brk > 0 ? "+" + brk : ""));
                if (visited.TryGetValue(here, out int seen)) { f.LoopStart = seen; break; }
                int pn = m.Orders[ord];
                if (pn >= m.Patterns.Count)
                {
                    if (mod && !xm) throw new ModuleException($"Position {ord} plays pattern {pn}, which is not in the file.");
                    m.Patterns.AddRange(new Cell[pn + 1 - m.Patterns.Count][,]);        // the PC trackers play an empty one
                }
                var pat = m.Patterns[pn] ??= new Cell[64, ch];
                int rows = pat.GetLength(0); if (row >= rows) row = 0;
                f.Reached.Add(ord);
                if (sec == null) f.Sections.Add(sec = new Section { Order = ord, Pattern = pn, Start = f.Length });
                visited[here] = f.Length;

                int next = ord + 1, delay = 0, speedCh = -1; if (!xm) brk = 0;
                List<int> slides = null;
                bool jump = false, loop = false, stop = false;
                for (int c = 0; c < ch; c++)
                {
                    var k = pat[row, c]; int a = k.Arg, l = mod ? c : 0;
                    if (!mod) { if (a > 0) mem[c] = a; else if (k.Cmd == 0x13) a = mem[c]; }
                    var (act, v) = mod ? ModAct(m, k.Cmd, a) : S3mAct(k.Cmd, a);
                    switch (act)
                    {
                        case Act.Jump: next = v; if (mod) brk = 0; jump = true; break;
                        case Act.Break: brk = v > 63 ? 0 : v; jump = true; break;
                        case Act.Stop: stop = true; break;
                        case Act.Speed: speed = v; speedCh = c; break;
                        case Act.Tempo: tempo = v; break;
                        case Act.Global: global = v; break;
                        case Act.GlobalSlide: if (v > 0) mem[c] = v; (slides ??= new()).Add(mem[c]); break;
                        case Act.LoopMark: loopRow[l] = row; break;
                        case Act.Loop:
                            if (loopLeft[l] == 0) loopLeft[l] = v;
                            else if (--loopLeft[l] == 0) { if (!mod) loopRow[l] = row + 1; break; }
                            brk = loopRow[l]; loop = true;
                            break;
                        // ProTracker keeps the last delay of a row, Scream Tracker the first.
                        case Act.Delay: if (mod || delay == 0) delay = v; break;
                    }
                }
                for (int i = 0; i <= delay; i++)
                {
                    // A slide of the global volume in two steps: its middle here, its end on the next row.
                    double from = global;
                    if (slides != null) for (int t = 1; t < speed; t++) foreach (int a in slides) global = Math.Clamp(global + (a > 15 ? a >> 4 : -a), 0, 64);
                    sec.Rows.Add(new PlayedRow { Row = row, Repeat = i > 0, Speed = speed, Tempo = tempo, Global = slides == null ? global : (from + global) / 2, SpeedChannel = i == 0 ? speedCh : -1 });
                    f.Length++;
                    f.Seconds += speed * 2.5 / tempo;
                }
                if (f.Length > MaxRows) throw new ModuleException("The song never ends: its pattern loops keep restarting each other.");
                if (stop) { f.Loops = false; break; }

                if (loop)
                {
                    if (!mod) { brk = loopRow[0]; jump = false; }       // Scream Tracker: the loop wins over a jump on the same row
                    row = brk;
                    if (!xm) brk = 0;       // FastTracker 2 forgets to: the next pattern then starts at that row too
                }
                else row++;
                if (jump || row >= rows)
                {
                    // ProTracker: with a pattern delay on the same row, the next pattern starts a row late.
                    row = mod && jump && delay > 0 ? brk + 1 : brk; ord = next; sec = null;
                    brk = 0;
                    if (row > 63 && !xm) { row = 0; ord++; }
                    ord = Real(ord);
                    if (!mod) { loopRow[0] = 0; loopLeft[0] = 0; }
                }
            }

            return Finish(m, f, rep);
        }

        static FlatSong Finish(Module m, FlatSong f, Report rep)
        {
            var a0 = f.Sections[0].Rows[0];
            foreach (var s in f.Sections)
                foreach (var r in s.Rows) { f.SpeedVaries |= r.Speed != a0.Speed; f.TempoVaries |= r.Tempo != a0.Tempo; f.GlobalVaries |= r.Global != a0.Global; }
            var miss = new List<int>();
            for (int i = 0; i < m.Orders.Count; i++) if (m.Orders[i] >= 0 && !f.Reached.Contains(i)) miss.Add(i);
            if (miss.Count > 0)
                rep.Add($"Positions never reached when played from the start, so not converted: {Ranges(miss)}");
            return f;
        }

        static string Ranges(List<int> v)
        {
            var o = new List<string>();
            for (int i = 0; i < v.Count;)
            {
                int j = i; while (j + 1 < v.Count && v[j + 1] == v[j] + 1) j++;
                o.Add(i == j ? $"{v[i]}" : $"{v[i]}-{v[j]}"); i = j + 1;
            }
            return string.Join(", ", o);
        }
    }
}
