// SPDX-License-Identifier: GPL-3.0-or-later
// Which rows an OctaMED song plays, and how long each lasts.
using System;
using System.Collections.Generic;
using System.Linq;

namespace PedalReTracker
{
    public static partial class Flattener
    {
        /// <summary>All commands of a cell: the first page's, then those of the others.</summary>
        internal static IEnumerable<(int cmd, int arg)> MedCommands(Module m, int pattern, int row, int c)
        {
            var k = m.Patterns[pattern][row, c];
            if (k.HasCmd) yield return (k.Cmd, k.Arg);
            if (m.Pages.TryGetValue(pattern, out var pages)) foreach (var p in pages) if (p[row, c] is var x && (x.Item1 != 0 || x.Item2 != 0)) yield return x;
        }

        static FlatSong RunMed(Module m)
        {
            var f = new FlatSong(); int ch = m.Channels, row = 0, ord = 0, speed = m.Speed, loopRow = 0, loopLeft = 0; double tempo = m.Tempo;
            var visited = new Dictionary<(int, int, int, int), int>(); Section sec = null;
            while (true)
            {
                if (ord >= m.Orders.Count) ord = 0;
                int pn = m.Orders[ord];
                if (pn >= m.Patterns.Count) m.Patterns.AddRange(new Cell[pn + 1 - m.Patterns.Count][,]);
                var pat = m.Patterns[pn] ??= new Cell[64, ch]; int rows = pat.GetLength(0);
                if (row >= rows) row = rows - 1;
                var here = (ord, row, loopRow, loopLeft);
                if (visited.TryGetValue(here, out int seen)) { f.LoopStart = seen; break; }
                f.Reached.Add(ord); visited[here] = f.Length;
                if (sec == null) f.Sections.Add(sec = new Section { Order = ord, Pattern = pn, Start = f.Length });

                // Page by page, as OctaMED goes through them.
                int to = -1, line = -1, loopTo = -1, delay = -1, speedCh = -1; bool stop = false, next = false; int pages = m.Pages.TryGetValue(pn, out var more) ? more.Count : 0;
                for (int page = 0; page <= pages; page++)
                    for (int c = 0; c < ch; c++)
                    {
                        var (cmd, a) = page == 0 ? (pat[row, c].Cmd, pat[row, c].Arg) : more[page - 1][row, c];
                        switch (cmd)
                        {
                            case 0x09: speed = MedSpeed(a); speedCh = c; break;
                            case 0x0B: if (a <= SectionLength(m, ord)) { to = m.SectionStart[ord] + a; next = false; } break;
                            case 0x0F when a == 0: next = true; break;       // beside a jump: one further
                            case 0x0F when a <= 0xF0: tempo = m.MedTempo(a); break;
                            case 0x0F when a == 0xFE: stop = true; break;
                            case 0x16:
                                if (a == 0) { loopRow = row; break; }
                                if (loopLeft == 0) loopLeft = a; else if (--loopLeft == 0) break;
                                loopTo = loopRow; break;
                            case 0x1D: line = a; next = true; break;
                            case 0x1E: if (delay < 0) delay = a; break;     // the first one counts
                        }
                    }
                if (stop) { f.Loops = false; if (sec.Rows.Count == 0) f.Sections.Remove(sec); break; }        // the line itself isn't played
                for (int i = 0; i <= Math.Max(0, delay); i++)
                {
                    sec.Rows.Add(new PlayedRow { Row = row, Repeat = i > 0, Speed = speed, Tempo = tempo, Global = m.GlobalVolume, SpeedChannel = i == 0 ? speedCh : -1 });
                    f.Length++; f.Seconds += speed * 2.5 / tempo;
                }
                if (f.Length > MaxRows) throw new ModuleException("The song never ends: its loops keep restarting each other.");
                if (to < 0 && !next) { row = loopTo >= 0 ? loopTo : row + 1; if (row < rows) continue; }
                ord = (to >= 0 ? to : ord) + (to < 0 || next ? 1 : 0); row = Math.Max(0, line); sec = null;
            }
            if (f.Length == 0) throw new ModuleException("The song stops before its first line.");
            return f;
        }

        static int SectionLength(Module m, int ord)
        {
            int e = ord; while (e < m.Orders.Count && m.SectionStart[e] == m.SectionStart[ord]) e++;
            return e - m.SectionStart[ord];
        }

        internal static int MedSpeed(int a) => (a & 31) == 0 ? 32 : a & 31;
    }
}
