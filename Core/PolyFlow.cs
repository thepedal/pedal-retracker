// SPDX-License-Identifier: GPL-3.0-or-later
// Which steps a Polyend Tracker song plays, and how long each lasts.
using System;
using System.Linq;

namespace PedalReTracker
{
    public static partial class Flattener
    {
        // Effects that act on the song: 13 break, 15 tempo, 17 swing.  A step lasts 15 / tempo seconds.
        static FlatSong RunPoly(Module m)
        {
            var f = new FlatSong { Tpb = 4 }; double swing = 50; bool late = false; int pattern = 0;
            for (int o = 0; o < m.Orders.Count; o++)
            {
                double tempo = m.Poly.Tempo;      // a tempo effect lasts to the end of its pattern; swing stays
                pattern = m.Orders[o]; var a = m.Poly.Patterns[pattern]; int tracks = a.GetLength(1); f.Reached.Add(o);
                var s = new Section { Order = o, Pattern = pattern, Start = f.Length }; f.Sections.Add(s);
                for (int r = 0; r < a.GetLength(0); r++)
                {
                    bool stop = false, brk = false;
                    for (int t = 0; t < tracks; t++) for (int j = 1; j >= 0; j--)
                    {
                        int fx = a[r, t].Fx(j), v = a[r, t].Val(j);
                        if (fx == 13) brk = true;
                        else if (fx == 15) { if (v <= 4) stop = true; else tempo = v * 2; }
                        else if (fx == 17) swing = Math.Clamp(v, 25, 75);
                    }
                    double t0 = tempo * 100 / (late ? 150 - swing : swing + 50); late = !late;
                    s.Rows.Add(new PlayedRow { Row = r, Speed = PolyReader.PolyTicks, Tempo = t0 * PolyReader.PolyTicks / 6, Global = 64 });
                    f.Length++; f.Seconds += 15 / t0;
                    if (stop) { f.Loops = false; return f; }
                    if (brk) break;
                }
            }
            return f;
        }
    }
}
