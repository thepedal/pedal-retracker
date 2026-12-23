// SPDX-License-Identifier: GPL-3.0-or-later
// Which rows an Impulse Tracker song plays, and how long each lasts.
using System;
using System.Collections.Generic;
using System.Linq;

namespace PedalReTracker
{
    public static partial class Flattener
    {
        static FlatSong RunIt(Module m)
        {
            var f = new FlatSong(); int ch = m.Channels, row = 0, speed = m.Speed; double tempo = m.Tempo, global = m.GlobalVolume * 2;      // 0-128
            var loopRow = new int[ch]; var loopLeft = new int[ch]; var memS = new int[ch]; var memT = new int[ch]; var memW = new int[ch];
            var visited = new Dictionary<(int, int, string), int>(); Section sec = null; int said = speed;

            int Real(int o)
            {
                for (int tries = 0; tries <= 2 * m.Orders.Count; tries++)
                {
                    if (o >= m.Orders.Count || m.Orders[o] == Module.End) o = 0;
                    else if (m.Orders[o] == Module.Skip) o++;
                    else return o;
                }
                throw new ModuleException("The song has no positions to play.");
            }

            int ord = Real(0);
            while (true)
            {
                var here = (ord, row, string.Join(",", loopLeft));
                if (visited.TryGetValue(here, out int seen)) { f.LoopStart = seen; break; }
                int pn = m.Orders[ord];
                if (pn >= m.Patterns.Count) m.Patterns.AddRange(new Cell[pn + 1 - m.Patterns.Count][,]);
                var pat = m.Patterns[pn] ??= new Cell[64, ch]; int rows = pat.GetLength(0);
                if (row >= rows) { row = 0; here = (ord, 0, here.Item3); if (visited.TryGetValue(here, out seen)) { f.LoopStart = seen; break; } }
                f.Reached.Add(ord);
                if (sec == null) f.Sections.Add(sec = new Section { Order = ord, Pattern = pn, Start = f.Length });
                visited[here] = f.Length;

                int jump = -1, brk = -1, loopTo = -1, delay = -1, extra = 0, speedCh = -1;
                List<int> slides = null; double tempoSlide = 0; int fine = 0;
                for (int c = 0; c < ch; c++)
                {
                    var k = pat[row, c]; int a = k.Arg;
                    if (k.Cmd == 0x13) { if (a > 0) memS[c] = a; else a = memS[c]; }
                    int x = a >> 4, y = a & 15;
                    switch (k.Cmd)
                    {
                        case 0x01: if (a > 0) { speed = a; speedCh = c; } break;
                        case 0x02: jump = a; loopTo = -1; break;         // beats a loop in a channel before it
                        case 0x03: if (loopTo < 0) brk = a; break;          // hexadecimal here
                        case 0x14:
                            if (a > 0) memT[c] = a; else a = memT[c];
                            if (a >= 0x20) tempo = a; else tempoSlide += a >= 0x10 ? a & 15 : -a;
                            break;
                        case 0x16: if (a <= 128) global = a; break;
                        case 0x17:
                            if (a > 0) memW[c] = a; else a = memW[c]; x = a >> 4; y = a & 15;
                            if (y == 15 && x > 0) fine += x; else if (x == 15 && y > 0) fine -= y; else if (x == 0 || y == 0) (slides ??= new()).Add(x - y);
                            break;
                        case 0x13 when x == 0x6: extra += y; break;
                        case 0x13 when x == 0xE: if (delay < 0) delay = y; break;      // the first one counts
                        case 0x13 when x == 0xB:
                            if (y == 0) { loopRow[c] = row; break; }
                            if (loopLeft[c] == 0) loopLeft[c] = y;
                            else if (--loopLeft[c] == 0) { loopRow[c] = row + 1; break; }
                            loopTo = loopRow[c]; jump = brk = -1;       // a loop wins over jumps on its row
                            break;
                    }
                }
                global = Math.Clamp(global + fine, 0, 128);
                for (int i = 0; i <= Math.Max(0, delay); i++)
                {
                    double from = global;
                    if (slides != null) for (int t = 1; t < speed; t++) foreach (int d in slides) global = Math.Clamp(global + d, 0, 128);
                    int ticks = speed + extra; double beats = 1 / tempo;       // a row whose tempo slides gets the one that lasts as long
                    for (int t = 1; t < ticks; t++) { if (tempoSlide != 0) tempo = Math.Clamp(tempo + tempoSlide, 32, 255); beats += 1 / tempo; }
                    var pr = new PlayedRow
                    {
                        Row = row, Repeat = i > 0, Speed = ticks, Tempo = (int)Math.Round(ticks / beats), Global = (from + global) / 4, SpeedChannel = i == 0 && extra == 0 ? speedCh : -1,
                    };
                    pr.Say = ticks != said && pr.SpeedChannel < 0; said = ticks;
                    sec.Rows.Add(pr); f.Length++; f.Seconds += pr.Speed * 2.5 / pr.Tempo;
                }
                if (f.Length > MaxRows) throw new ModuleException("The song never ends: its pattern loops keep restarting each other.");

                // Neither the loops nor their starts are forgotten when the pattern changes.
                if (loopTo >= 0) { row = loopTo; if (row < rows) continue; }
                else row++;
                if (jump < 0 && brk < 0 && row < rows) continue;
                ord = Real(jump >= 0 ? jump : ord + 1); row = Math.Max(0, brk); sec = null;
            }
            return f;
        }
    }
}
