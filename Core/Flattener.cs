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
        public int Row;             // in the module's pattern
        public bool Repeat;         // an extra row made by a pattern delay
        public int Speed, Tempo;    // in force on this row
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
        public int Length, LoopStart;
        public bool Loops = true;
        public double Seconds;
        public bool SpeedVaries, TempoVaries;
    }

    public static class Flattener
    {
        const int MaxRows = 100_000;

        /// <summary>
        /// Before the CIA timer came into use, F20 and up was a slower speed, not a tempo.  Nothing in the
        /// file says so, but such a song played the modern way comes out absurdly long.
        /// </summary>
        public static FlatSong RunGuessing(Module m, Report rep, bool? vblank)
        {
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
            var f = new FlatSong();
            int ch = m.Channels, ord = 0, row = 0, speed = m.Speed, tempo = m.Tempo;
            var loopRow = new int[ch]; var loopLeft = new int[ch];
            var visited = new Dictionary<(int, int, string), int>();   // the state of the pattern loops counts too
            var reached = new HashSet<int>();
            Section sec = null;

            while (true)
            {
                var here = (ord, row, string.Join(",", loopLeft));
                if (visited.TryGetValue(here, out int seen)) { f.LoopStart = seen; break; }
                int pn = m.Orders[ord];
                if (pn >= m.Patterns.Count) throw new ModuleException($"Position {ord} plays pattern {pn}, which is not in the file.");
                var pat = m.Patterns[pn];
                reached.Add(ord);
                if (sec == null) f.Sections.Add(sec = new Section { Order = ord, Pattern = pn, Start = f.Length });
                visited[here] = f.Length;

                int next = ord + 1, brk = 0, delay = 0, speedCh = -1;
                bool jump = false, loop = false, stop = false;
                for (int c = 0; c < ch; c++)
                {
                    var k = pat[row, c]; int x = k.Arg >> 4, y = k.Arg & 15;
                    switch (k.Cmd)
                    {
                        case 0xB: next = k.Arg; brk = 0; jump = true; break;
                        case 0xD: brk = x * 10 + y; if (brk > 63) brk = 0; jump = true; break;
                        case 0xF:
                            if (k.Arg == 0) stop = true;
                            else if (k.Arg < 32 || m.VBlank) { speed = k.Arg; speedCh = c; }
                            else tempo = k.Arg;
                            break;
                        case 0xE when x == 6:
                            if (y == 0) loopRow[c] = row;
                            else
                            {
                                if (loopLeft[c] == 0) loopLeft[c] = y; else if (--loopLeft[c] == 0) break;
                                brk = loopRow[c]; loop = true;
                            }
                            break;
                        case 0xE when x == 14: delay = y; break;
                    }
                }
                for (int i = 0; i <= delay; i++)
                {
                    sec.Rows.Add(new PlayedRow { Row = row, Repeat = i > 0, Speed = speed, Tempo = tempo, SpeedChannel = i == 0 ? speedCh : -1 });
                    f.Length++;
                    f.Seconds += speed * 2.5 / tempo;
                }
                if (f.Length > MaxRows) throw new ModuleException("The song never ends: its pattern loops keep restarting each other.");
                if (stop) { f.Loops = false; break; }

                if (loop)
                { row = brk; brk = 0; }
                else row++;
                if (jump || row > 63)
                {
                    // ProTracker: with a pattern delay on the same row, the next pattern starts a row late.
                    row = jump && delay > 0 ? brk + 1 : brk; ord = next; sec = null;
                    if (row > 63) { row = 0; ord++; }
                    if (ord >= m.Orders.Count) ord = m.Restart;
                }
            }

            var a = f.Sections[0].Rows[0];
            foreach (var s in f.Sections)
                foreach (var r in s.Rows) { f.SpeedVaries |= r.Speed != a.Speed; f.TempoVaries |= r.Tempo != a.Tempo; }
            var miss = new List<int>();
            for (int i = 0; i < m.Orders.Count; i++) if (!reached.Contains(i)) miss.Add(i);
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
