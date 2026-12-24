// SPDX-License-Identifier: GPL-3.0-or-later
// A module row lasts speed * 2.5 / tempo seconds; a ReBuzz row 60 / (BPM * TPB).
// So BPM * TPB = 24 * tempo / speed.  One TPB is used for the song and BPM follows
// the module, because TPB also decides where ReBuzz draws the beats.  Rows that
// don't fit into BPM 16-500 that way, or only badly, get a TPB of their own.
using System;
using System.Collections.Generic;
using System.Linq;

namespace PedalReTracker
{
    public sealed class TempoMap
    {
        const int MinBpm = 16, MaxBpm = 500, MaxTpb = 32;
        const double Poor = 0.01;
        readonly Dictionary<(int, double), (int bpm, int tpb)> _map = new();
        public double WorstError { get; private set; }  // of a row's length
        public double Drift { get; private set; }       // seconds over the song

        public (int bpm, int tpb) this[PlayedRow r] => _map[(r.Speed, r.Tempo)];

        public static TempoMap For(FlatSong f)
        {
            var use = f.Sections.SelectMany(s => s.Rows).GroupBy(r => (r.Speed, r.Tempo)).ToDictionary(g => g.Key, g => g.Count());
            int main = use.GroupBy(u => u.Key.Speed).OrderByDescending(g => g.Sum(u => u.Value)).First().Key;
            int natural = f.Tpb > 0 ? f.Tpb : Math.Clamp((int)Math.Round(24.0 / main), 1, MaxTpb);     // speed 6 -> 4, 3 -> 8: BPM is then the module's tempo

            // Leave the natural TPB only for a clear gain: 0.3 % a row, on average over the song.
            double Cost(int tpb) => use.Sum(u => u.Value * Math.Min(Poor, Math.Abs(Error(u.Key.Speed, u.Key.Tempo, tpb)))) / f.Length
                                    + (tpb == natural ? 0 : 0.003 + 0.0001 * Math.Abs(tpb - natural));
            int home = Enumerable.Range(1, MaxTpb).MinBy(Cost);

            var t = new TempoMap();
            foreach (var u in use)
            {
                var (s, tm) = u.Key; int tpb = home;
                if (Math.Abs(Error(s, tm, tpb)) > Poor) tpb = Enumerable.Range(1, MaxTpb).MinBy(x => (Math.Round(Math.Abs(Error(s, tm, x)), 3), Math.Abs(x - home)));
                double e = Error(s, tm, tpb);
                t._map[u.Key] = (Bpm(s, tm, tpb), tpb);
                t.WorstError = Math.Max(t.WorstError, Math.Abs(e));
                t.Drift += u.Value * s * 2.5 / tm * e;
            }
            return t;
        }

        static double Error(int speed, double tempo, int tpb) => 24.0 * tempo / speed / (Bpm(speed, tempo, tpb) * tpb) - 1;
        static int Bpm(int speed, double tempo, int tpb) => Math.Clamp((int)Math.Round(24.0 * tempo / speed / tpb), MinBpm, MaxBpm);
    }
}
