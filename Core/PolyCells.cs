// SPDX-License-Identifier: GPL-3.0-or-later
// Polyend Tracker songs for Pedal Tracker's Impulse Tracker mode.
//
// The Tracker sets the pitch, filter and volume of a voice directly; Pedal Tracker has commands that slide.
// So this follows every track through the song, works out where its pitch should be on each row, and writes
// the slides that take it there.  Filters are fixed for an instrument, so they are worked into the waves:
// a wave for every few notes, because the filter stays put while the sample's pitch moves.  Small loops
// (wavetable and granular instruments) become looped waves.  Rolls are rendered into waves of their own.
using System;
using System.Collections.Generic;
using System.Linq;

namespace PedalReTracker
{
    public static partial class Converter
    {
        // The Tracker's effects
        const int PfMicro = 2, PfRoll = 3, PfChance = 4, PfRndNote = 5, PfRndIns = 6, PfRndVol = 7, PfBreak = 13, PfTempo = 15, PfSwing = 17, PfVol = 18, PfGlide = 19, PfArp = 21, PfPos = 22,
                  PfSlice = 25, PfReverse = 26, PfLow = 27, PfHigh = 28, PfBand = 29, PfDelay = 30, PfPan = 31, PfReverb = 32, PfFineLfo = 33, PfMicrotune = 34, PfTune = 40, PfUp = 41, PfDown = 42, PfVolLfo = 23, PfCutLfo = 35, PfDrive = 38, PfBits = 39;
        static readonly string[] PolyFx = { "", "Off (!)", "", "", "", "", "", "", "CC A (a)", "CC B (b)", "CC C (c)", "CC D (d)", "CC E (e)", "", "MIDI chord (0)", "", "Random value (x)", "", "", "", "Gate length (q)", "Arpeggio (A)", "", "", "Panning LFO (h)",
            "", "", "", "", "", "", "", "", "", "", "", "Position LFO (k)", "CC F (f)", "", "" };
        static readonly double[] LfoSteps = { 128, 96, 64, 48, 32, 24, 16, 12, 8, 6, 4, 3, 2, 1.5, 1, .75, .5, .375, 1 / 3.0, .25, .1875, 1 / 6.0, .125, 1 / 12.0, .0625, 1 / 24.0, .03125, 1 / 48.0, .015625 };
        static readonly double[] VolLfoSteps = { 24, 16, 12, 8, 6, 4, 3, 2, 1.5, 1, .75, .5, .375, 1 / 3.0, .25, .1875, 1 / 6.0, .125, 1 / 12.0, .0625, 1 / 24.0, .03125, 1 / 48.0, .015625 };
        static readonly int[] RollSteps = { 0, 48, 24, 16, 12, 8, 6, 4, 3 };        // in 48ths of a step

        sealed class PolyRow { public int Si, R, Step; public double At, Length; }     // seconds; Step: of its pattern
        sealed class PolyRoll { public int Every, Kind, From, Length; public bool Ramp, Alone; }     // Kind: 1 quieter, 2 louder, 3 down, 4 up, 5 random; Alone: began without a note

        // What a track does on one row, after effects have been followed.
        sealed class PolyDo
        {
            public bool Hit, Off, Sounds; public int OffKind, Note, Ins, Vol, Last = -1; public double Fine, Glide, Pan, Side, Track = 1; public int Lfo = -1, Up, Delay, Late, Rev, Dly;     // Delay in ticks; Late: what is more than 15 of them, in ms
            public PolyRoll Roll; public int Filter = -1, Pos = -1, Slice = -1; public double Cut, Res; public bool Reverse, Whole;     // Whole: the wave holds all that moves
            public int VolLfo = -1, CutLfo = -1, Bits, Drive, LfoFrom;      // rates, -1 = none; LfoFrom: the step the LFOs were set at
        }

        sealed record PolyKey(int Ins, int Filter, double Cut, int Bucket, int Pos, int Slice, bool Reverse, int Release, int Held, bool Vibrato, int Roll, int Late, double Res, bool Pulse, string Moves);     // Moves: what changes while it sounds, row by row     // Held: let go after so many ticks, before the envelope has settled
        sealed class PolyWave { public int Index; public Sample S; public double Scale = 1, Loudest, Rate; public bool Played; public ItInstrument I; }

        static double PolyGain(int v) => v <= 0 ? 0 : v == 1 ? Math.Pow(10, -1.2) : Math.Pow(10, (v - 50) * 0.024);        // 50 is 0 dB, 100 is +24
        // Finetunes run in a straight line of frequency to the next semitone.
        static double PolyFine(double f) => 12 * Math.Log2(1 + Math.Abs(f) / 100 * (Math.Pow(2, Math.Sign(f) / 12.0) - 1));

        static List<Cell[,]> PreparePoly(Module m, FlatSong f, Options o, Report rep, out SortedSet<int> used, out Placement place)
        {
            var q = m.Poly; int ch = m.Channels; var rows = new List<PolyRow>(); double now = 0;
            for (int si = 0; si < f.Sections.Count; si++) for (int r = 0; r < f.Sections[si].Rows.Count; r++)
            {
                var pr = f.Sections[si].Rows[r]; double len = pr.Speed * 2.5 / pr.Tempo; rows.Add(new PolyRow { Si = si, R = r, Step = pr.Row, At = now, Length = len }); now += len;
            }
            int all = rows.Count; double tickMs = now / all / PolyReader.PolyTicks * 1000;
            var plan = new PolyDo[ch][]; for (int c = 0; c < ch; c++) plan[c] = PolyFollow(m, f, rows, c, rep);
            for (int c = 0; c < Math.Min(ch, q.TrackGain.Length); c++) foreach (var d in plan[c]) d.Track = q.TrackGain[c];
            // Panned, the Tracker's louder side stays as loud as in the middle and the other gets quieter.  Impulse Tracker's panning also raises the louder one.
            double sep = Math.Clamp(o.Separation, 0, 100) / 100.0;
            foreach (var d in plan.SelectMany(z => z)) { d.Side = d.Pan * sep; double by = Math.Abs(d.Side); d.Pan = d.Side / (2 - by); d.Track *= 1 - by / 2; }
            if (o.Effects) foreach (var d in plan.SelectMany(z => z)) { if (q.ReverbGain == 0) d.Rev = 0; if (q.DelayGain == 0) d.Dly = 0; }
            // A machine for each setting of the sends; a song that sweeps them gets rounder ones.
            if (o.Effects || o.Layout == Layout.Pan) foreach (int by in new[] { 1, 2, 5, 10, 20, 50, 100 })
            {
                int Near(int v) => v == 0 ? 0 : Math.Max(1, Math.Min(100, (int)Math.Round((double)v / by) * by));
                var hits = plan.SelectMany(z => z).Where(d => d.Hit); if (hits.Select(d => (Near(d.Rev), Near(d.Dly))).Distinct().Count() > 24) continue;
                if (by > 1) { foreach (var d in hits) { d.Rev = Near(d.Rev); d.Dly = Near(d.Dly); } rep.Add($"The song has very many send settings; they are rounded to steps of {by}, for fewer machines"); }
                break;
            }
            foreach (var (n, x) in q.Instruments) PolyInstrumentNotes(n, x, rep);

            // ── Waves ────────────────────────────────────────────────────────
            // The filter's waves are shared by neighbouring notes, as many as it takes to fit into ReBuzz's 200.
            var keyOf = new PolyKey[ch][]; int width = 0; bool exact = true; var rolls = new Dictionary<(int, int, int, int, int, int), int>(); var shown = new Dictionary<PolyKey, (int c, int i)>();      // a roll sounds the same each time its pattern comes round
            // Notes at the sample's own pitch or octaves above it, which the Tracker reads point by point, and the instruments where that can be heard.
            var point = plan.Select(z => new bool[all]).ToArray(); for (int c = 0; c < ch; c++) for (int i = 0; i < all; i++) if (plan[c][i].Hit) point[c][i] = Point(plan[c], i);
            var clear = q.Instruments.Where(x => PolyRough(x.Value.Data) > PolyFineness).Select(x => x.Key).ToHashSet(); var apart = clear;      // apart: those whose notes of that kind have a wave of their own
            bool Point(PolyDo[] t, int i)
            {
                var d = t[i]; var x = q.Instruments[d.Ins]; if (x.Mode == 6 || x.Fine != 0 || x.FilterOn || d.Filter >= 0 || d.Roll != null || d.Note + x.Tune is not (60 or 72 or 84 or 96) || d.Note + x.Tune > 60 && x.Mode is not (0 or 4 or 5) || d.Glide > 0 && d.Last >= 0 && d.Last != d.Note) return false;
                for (int j = i; j < all && (j == i || !t[j].Hit && !t[j].Off); j++) if (t[j].Fine != 0 || t[j].Up != 0 || PitchLfo(t[j]) >= 0) return false;
                return true;
            }
            int whole = 2, wide = 1, asked = 0; int Count(bool still) => keyOf.SelectMany(k => k).Where(k => k != null && !(still && k.Moves != null)).Distinct().Count();      // whole: 2 notes with anything that moves have waves of their own, 1 but for slow vibrato, 0 none; wide: how many neighbours share those
            foreach (var (w, e, m0) in new[] { (0, true, 2), (1, true, 2), (2, true, 2), (1, false, 2), (1, true, 1), (2, false, 2), (2, true, 1), (1, false, 1), (2, false, 1),
                                               (1, true, -1), (2, true, -1), (1, false, -1), (2, false, -1), (3, false, -1), (4, false, -1), (6, false, -1), (12, false, -1), (120, false, 0) })
            {
                apart = w == 0 ? clear : new HashSet<int>(); width = Math.Max(1, w); exact = e; whole = Math.Abs(m0); wide = m0 < 0 ? 1 : width; Keys(); if (whole > 0) Merge();
                if (m0 >= 0) { if (Count(false) <= 200) break; continue; }
                // Too many: the ones that move most alike share waves.
                asked = Count(false) - Count(true); int room = 200 - Count(true); if (room >= Math.Min(asked, 70) && Share(room)) break;
            }
            if (asked == 0 && apart.Count == 0)
            {
                // What is left of the 200 goes where most notes gain from it.
                int free = 200 - Count(false); var plain = Enumerable.Range(0, ch).SelectMany(c => Enumerable.Range(0, all).Where(i => keyOf[c][i] is { Bucket: 0, Filter: < 0, Roll: 0 } k && clear.Contains(k.Ins)).Select(i => (plan[c][i].Ins, plan[c][i].Note, Point: point[c][i]))).GroupBy(z => z.Ins);
                foreach (var g in plain.Select(g => (Ins: g.Key, Cost: g.Where(z => z.Point).Select(z => z.Note).Distinct().Count() - (g.All(z => z.Point) ? 1 : 0), Gain: Math.Min(g.Count(z => z.Point), g.Count(z => !z.Point)))).Where(g => g.Cost > 0 && g.Gain > 0).OrderByDescending(g => g.Gain))
                    if (g.Cost <= free) { free -= g.Cost; apart.Add(g.Ins); }
                if (apart.Count > 0) { Keys(); if (whole > 0) Merge(); }
            }
            if (asked > 0) rep.Add($"ReBuzz has 200 waves: the {asked} different notes with a moving filter or volume share {Count(false) - Count(true)}; some move a little differently");
            double Rough(double cut, int by) => by == 1 ? cut : Math.Clamp(Math.Round(cut * 100 / Math.Min(6, by)) * Math.Min(6, by) / 100, 0, 1);
            void Keys()
            {
                rolls.Clear(); shown.Clear();
                for (int c = 0; c < ch; c++) { keyOf[c] = new PolyKey[all]; for (int i = 0; i < all; i++) if (plan[c][i].Hit) { var k = keyOf[c][i] = Key(c, i); if (!shown.ContainsKey(k)) shown[k] = (c, i); } }
            }
            // A note that is the beginning of a longer one shares its wave.
            void Merge()
            {
                var to = new Dictionary<PolyKey, PolyKey>();
                foreach (var g in keyOf.SelectMany(k => k).Where(k => k?.Moves != null).Distinct().GroupBy(k => k with { Moves = "" }))
                {
                    var kept = new List<PolyKey>(); foreach (var k in g.OrderByDescending(k => k.Moves.Length)) { var b = kept.FirstOrDefault(z => z.Moves.StartsWith(k.Moves, StringComparison.Ordinal)); if (b == null) kept.Add(k); else to[k] = b; }
                }
                foreach (var k in keyOf) for (int i = 0; i < all; i++) if (k[i] != null && to.TryGetValue(k[i], out var b)) k[i] = b;
            }
            // Leaves that many of the moving notes' waves, and gives the others the one that sounds nearest.
            bool Share(int room)
            {
                var all1 = keyOf.SelectMany(k => k).Where(k => k?.Moves != null).GroupBy(k => k).Select(g => (Key: g.Key, Heard: g.Count() * (double)Math.Min(64, g.Key.Moves.Count(z => z == ';')))).OrderByDescending(g => g.Heard).ToList();
                var kinds = all1.GroupBy(g => g.Key with { Moves = "", Cut = 0, Bucket = 0 }).ToList(); if (kinds.Count > room) return false;
                var part = all1.Take(1200).Select(g => new PolyMotion(g.Key, q.Instruments[g.Key.Ins])).ToList(); int n = part.Count; var far = new float[n, n];
                var kind = part.Select(p => p.Key with { Moves = "", Cut = 0, Bucket = 0 }).ToList(); var ids = new Dictionary<PolyKey, int>(); var id = kind.Select(k => ids.TryGetValue(k, out int v) ? v : ids[k] = ids.Count).ToArray();
                for (int a = 0; a < n; a++) for (int b = 0; b < n; b++) far[a, b] = id[a] == id[b] ? (float)part[a].From(part[b]) : 1000;      // [who wants it, whose it is]
                var cost = Enumerable.Repeat(1000f, n).ToArray(); var chosen = new List<int>(); var taken1 = new bool[n];
                while (chosen.Count < Math.Min(room, n))
                {
                    int best = -1; double most = -1;
                    for (int b = 0; b < n; b++) if (!taken1[b]) { double won = 0; for (int a = 0; a < n; a++) if (far[a, b] < cost[a]) won += (cost[a] - far[a, b]) * all1[a].Heard; if (won > most) { most = won; best = b; } }
                    taken1[best] = true; chosen.Add(best); for (int a = 0; a < n; a++) cost[a] = Math.Min(cost[a], far[a, best]);
                }
                var to = new Dictionary<PolyKey, PolyKey>();
                foreach (var g in all1)
                {
                    var me = new PolyMotion(g.Key, q.Instruments[g.Key.Ins]); var mine = g.Key with { Moves = "", Cut = 0, Bucket = 0 }; var near = chosen.Where(b => kind[b] == mine).ToList(); if (near.Count == 0) return false;
                    to[g.Key] = part[near.MinBy(b => me.From(part[b]))].Key;
                }
                foreach (var k in keyOf) for (int i = 0; i < all; i++) if (k[i]?.Moves != null) k[i] = to[k[i]];
                return true;
            }
            double Sung() => whole > 1 ? 12 : 1;      // the longest pitch LFO, in steps, that goes into the waves of moving notes; longer ones are slides
            double StepsOf(int rate) => LfoSteps[Math.Min(28, rate)];
            int PitchLfo(PolyDo d) => d.Lfo >= 0 ? d.Lfo : q.Instruments[d.Ins].Env[5] is { On: true, Loop: true } e5 ? e5.LfoSpeed : -1;
            // What moves while a note sounds, or null.
            string Moves(int c, int i, int end, int release)
            {
                var d = plan[c][i]; var x = q.Instruments[d.Ins]; int note = Math.Clamp(d.Note + x.Tune, 0, 119); int last = end; bool glides = d.Glide > 0 && d.Last >= 0 && d.Last != d.Note;
                if (end < all && release > 1) for (double t = release / 1000.0; last < all && !plan[c][last].Hit && t > 0; last++) t -= rows[last].Length;
                var probe = new PolyKey(d.Ins, -1, 0, 0, d.Pos, d.Slice, d.Reverse, 1, 0, false, 0, 0, 0, false, null); var (src, _, ln, _) = PolySource(x, probe, d.Note, true);
                if (ln == 0) { double t = src.Length / (44100 * Math.Pow(2, (note - 60) / 12.0)) * 1.06 + 0.02 + (glides ? d.Glide / 1000 : 0); int n = i; while (n < last && t > 0) t -= rows[n++].Length; last = Math.Max(i + 1, n); }
                var b = new System.Text.StringBuilder(); string first = null; bool moves = false; int pl = PitchLfo(d); double ps = pl >= 0 ? StepsOf(pl) : 0;
                moves |= d.VolLfo >= 0 || d.Bits < 14 || d.Bits != x.Bits || d.Drive != x.Overdrive || glides || whole > 1 && ps > 1 && ps <= 12;
                for (int j = i; j < last; j++)
                {
                    var z = plan[c][j]; int filter = z.Filter >= 0 ? z.Filter : x.FilterOn ? x.Filter : -1; bool sway = filter >= 0 && x.FilterOn && x.Env[2].On && (x.Env[2].Loop || x.Env[2].Amount != 0) || z.CutLfo >= 0 && x.FilterOn;
                    string t = $"{filter}:{(filter < 0 ? 0 : Rough(z.Filter >= 0 ? z.Cut : x.Cutoff, wide)):0.###}:{z.CutLfo}:{z.Bits}:{z.Drive}:{z.VolLfo}:{(PitchLfo(z) is >= 0 and var u && StepsOf(u) <= Sung() ? u : -1)}"; first ??= t; moves |= t != first || sway; b.Append(t).Append(';');
                }
                if (!moves) return null;
                // Where in their cycles the LFOs are when the note begins: they run with the song.
                string Phase(int rate) { double s = StepsOf(rate), p = (i + d.LfoFrom) / s % 1; int n = 24 / Math.Min(4, wide); return $"{Math.Round(p * n) % n}"; }
                int cl = d.CutLfo >= 0 ? d.CutLfo : x.Env[2].On && x.Env[2].Loop && x.FilterOn ? x.Env[2].LfoSpeed : -1; bool gone = x.Env[2].On && !x.Env[2].Loop && x.Env[2].Amount != 0 && x.FilterOn;
                return $"{(cl >= 0 ? Phase(cl) : "")}/{(ps > 0 && ps <= Sung() ? Phase(pl) : "")}/{(d.VolLfo >= 0 && end < all && plan[c][end].Off ? Math.Round((rows[end].At - rows[i].At) * 1000) : gone && end < all ? end - i : 0)}/{(glides ? $"{d.Last - d.Note}:{d.Glide}" : "")}/{Math.Round(Math.Log(rows[i].Length) * 6)}|{b}";
            }
            PolyKey Key(int c, int i)
            {
                var d = plan[c][i]; var x = q.Instruments[d.Ins]; int end = i + 1; while (end < all && !plan[c][end].Hit && !plan[c][end].Off) end++;
                bool pulse = d.VolLfo >= 0; int release = end < all && plan[c][end].Off && plan[c][end].OffKind != PolyStep.Cut ? !x.Env[0].On || pulse ? 1 : plan[c][end].OffKind == PolyStep.Fade ? 300 : Math.Max(1, x.Env[0].Release) : 300;
                double settled = x.Env[0].Delay + x.Env[0].Attack + x.Env[0].Hold + (x.Env[0].Sustain < 1 ? x.Env[0].Decay : 0) + d.Late, lasts = end < all && release > 1 && x.Env[0].On && !x.Env[0].Loop && !pulse && d.Roll == null ? (rows[end].At - rows[i].At) * 1000 - d.Delay * rows[i].Length / PolyReader.PolyTicks * 1000 : 1e9;
                int held = exact && lasts < settled ? Math.Max(1, (int)Math.Round(lasts / tickMs)) : 0;
                int filter = d.Filter >= 0 ? d.Filter : x.FilterOn ? x.Filter : -1; string moves = whole > 0 && d.Roll == null ? Moves(c, i, end, release) : null; int pl = PitchLfo(d);
                if (moves != null && d.Bits < 14 && x.Env[0].On && !x.Env[0].Loop) { pulse = true; held = 0; }      // the bit depth comes after the envelope
                return new PolyKey(d.Ins, filter, filter < 0 ? 0 : Rough(d.Filter >= 0 ? d.Cut : x.Cutoff, moves != null ? wide : width), d.Roll != null ? 0 : moves != null ? 2000 + Math.Clamp(d.Note + x.Tune, 0, 119) / wide : d.Late > 0 ? 1000 + Math.Clamp(d.Note + x.Tune, 0, 119) : filter < 0 ? point[c][i] && apart.Contains(d.Ins) ? 3000 + d.Note + x.Tune : 0 : Math.Clamp(d.Note + x.Tune, 0, 119) / width, d.Pos, d.Slice, d.Reverse, release, held, moves == null && d.Roll == null && d.Lfo < 0 && pl >= 0 && StepsOf(pl) <= 1, d.Roll != null ? RollOf() : 0, d.Late, filter < 0 || moves != null || d.Filter < 0 ? 0 : d.Res, pulse, moves);
                int RollOf()
                {
                    var id = (f.Sections[rows[i].Si].Pattern, f.Sections[rows[i].Si].Rows[rows[i].R].Row, c, (int)Math.Round(((end < all ? rows[end].At : now) - rows[i].At) * 1000), end < all && plan[c][end].Off ? plan[c][end].OffKind : 0, (int)Math.Round(rows[i].Length * 1000));
                    if (!rolls.TryGetValue(id, out int n)) rolls[id] = n = rolls.Count + 1; return n;
                }
            }
            if (width > 2) rep.Add($"The filters are worked into the waves; to fit into ReBuzz's 200, up to {width} neighbouring notes share one");

            var waves = new Dictionary<PolyKey, PolyWave>(); var taken = new HashSet<int>(); var keys = keyOf.SelectMany(k => k).Where(k => k != null).ToList();
            foreach (var k in keys.GroupBy(k => k).OrderBy(g => g.Key.Roll > 0).ThenByDescending(g => g.Count()).Select(g => g.Key))
                if (k.Roll == 0 && taken.Add(k.Ins + 1)) waves[k] = new PolyWave { Index = k.Ins + 1 };       // the instrument's own number for its most used wave
            foreach (var k in keys.Distinct().OrderBy(k => k.Roll).ThenBy(k => k.Ins).ThenBy(k => k.Bucket))
            {
                if (waves.ContainsKey(k)) continue;
                int i = Enumerable.Range(49, 152).Concat(Enumerable.Range(1, 48)).FirstOrDefault(z => !taken.Contains(z)); if (i == 0) { i = k.Ins + 1; rep.Add("The song needs more waves than ReBuzz has; some notes are silent"); }
                taken.Add(i); waves[k] = new PolyWave { Index = i };
            }
            var highest = new Dictionary<PolyKey, int>(); for (int c = 0; c < ch; c++) for (int i = 0; i < all; i++) if (keyOf[c][i] is { } k1) highest[k1] = Math.Max(highest.GetValueOrDefault(k1), Math.Clamp(plan[c][i].Note + q.Instruments[plan[c][i].Ins].Tune, 0, 119));
            // Filtered for the note it plays most.
            var often = Enumerable.Range(0, ch).SelectMany(c => Enumerable.Range(0, all).Where(i => keyOf[c][i] != null).Select(i => (key: keyOf[c][i], note: Math.Clamp(plan[c][i].Note + q.Instruments[plan[c][i].Ins].Tune, 0, 119)))).GroupBy(z => z.key).ToDictionary(g => g.Key, g => g.GroupBy(z => z.note).OrderByDescending(n => n.Count()).ThenBy(n => n.Key).First().Key);
            var straight = Enumerable.Range(0, ch).SelectMany(c => Enumerable.Range(0, all).Where(i => keyOf[c][i] != null).Select(i => (key: keyOf[c][i], yes: point[c][i]))).GroupBy(z => z.key).Where(g => g.Count(z => z.yes) * 2 > g.Count()).Select(g => g.Key).ToHashSet();
            for (int c = 0; c < ch; c++) for (int i = 0; i < all; i++) if (keyOf[c][i] is { } k && waves[k].S == null)
            {
                var x = q.Instruments[k.Ins]; var w = waves[k]; double root = 44100; bool played = k.Roll > 0 || k.Moves != null || straight.Contains(k);      // played: point by point what the Tracker puts out
                w.I = PolyEnvelope(x, k, tickMs);
                if (k.Roll > 0) (w.S, w.Scale) = PolyRollWave(x, k, plan[c], i, rows);
                else if (k.Moves != null) { var (sc, si0) = shown[k]; (w.S, w.Scale) = PolyWhole(x, k, plan[sc], si0, rows, Math.Pow(2, Math.Max(0, highest[k] - Math.Clamp(plan[sc][si0].Note + x.Tune, 0, 119)) / 12.0), Sung()); often[k] = Math.Clamp(plan[sc][si0].Note + x.Tune, 0, 119); root = 44100 / Math.Pow(2, (often[k] - 60) / 12.0) * Math.Pow(2, PolyFine(x.Fine) / 12); }
                else
                {
                    (w.S, w.Scale, double pace, bool ready) = PolyWaveOf(x, k, often[k], straight.Contains(k)); root = (x.Mode == 6 ? 440 * Math.Pow(2, 0.25) * PolyWindow(x).size : root) / pace; played |= ready;
                    if (k.Vibrato)
                    {
                        var e = x.Env[5]; double steps = LfoSteps[Math.Min(28, e.LfoSpeed)]; int rate = Math.Clamp((int)Math.Round(8 / steps), 1, 128);
                        w.S.VibType = e.LfoShape switch { 2 => 0, 3 => 2, 4 => 3, _ => 1 }; w.S.VibSweep = 255; w.S.VibDepth = Math.Min(64, (int)Math.Round(64 * e.LfoAmount));
                        w.S.VibRate = e.LfoShape == 1 ? 256 - rate : rate;      // Pedal Tracker's ramp falls; running backwards it rises
                    }
                    root *= Math.Pow(2, PolyFine(x.Fine) / 12);
                }
                if (k.Late > 0)
                {
                    int quiet = (int)Math.Round(k.Late / 1000.0 * root * (k.Roll > 0 ? 1 : Math.Pow(2, (often[k] - 60) / 12.0)));
                    w.S.Data = new short[quiet].Concat(w.S.Data).ToArray(); w.S.LoopStart += quiet; rep.Add("Micro-moves of more than half a step: the wait is in a wave of its own");
                }
                if (w.S.LoopLength == 0) w.S.Data = w.S.Data.Concat(new short[32]).ToArray();      // the Tracker just stops; Pedal Tracker would let a last point that isn't 0 fade, which adds a thump to a hat
                w.Played = played; w.Rate = root;
                w.S.Name = x.Name + (k.Roll > 0 ? " (roll)" : k.Moves != null ? " (moving)" : "");
            }
            // ReBuzz reads between the points at its own rate, and that dulls the highs.  With twice the points little of it is left.  In a song with much audio only the waves that need it most get them.
            long points = waves.Values.Sum(w => (long)w.S.Data.Length);
            foreach (var (w, rough) in waves.Values.Where(w => w.Played).Select(w => (w, PolyRough(w.S.Data))).Where(z => z.Item2 > 0.004).OrderByDescending(z => z.Item2 / (1 + z.w.S.Data.Length / 50000.0)))
            {
                int n = w.S.Data.Length; if (points + n > 8000000 && rough < 0.01 + n / 5e6) continue; points += n;
                var (twice, more) = PolyStore(PolyTwice(w.S.Data, w.S.LoopStart, w.S.LoopLength)); w.S.Data = twice.Data; w.Scale *= more; w.S.LoopStart *= 2; w.S.LoopLength *= 2; w.Rate *= 2;
            }
            foreach (var w in waves.Values) w.S.Rate = (int)Math.Round(w.Rate);
            int wholes = keyOf.SelectMany(k => k).Where(k => k?.Moves != null).Distinct().Count(); if (wholes > 0) rep.Add($"Notes with filter sweeps, glides, LFOs or bit depth are rendered into waves of their own ({wholes})");
            for (int c = 0; c < ch; c++) for (int i = 0; i < all; i++) if (keyOf[c][i]?.Moves != null) plan[c][i].Whole = true;
            if (rolls.Count > 0) rep.Add($"Rolls are rendered into waves of their own ({rolls.Count}); random ones play the same notes every time");
            for (int c = 0; c < ch; c++) { PolyWave w = null; for (int i = 0; i < all; i++) { if (keyOf[c][i] != null) w = waves[keyOf[c][i]]; if (w != null && plan[c][i].Sounds) w.Loudest = Math.Max(w.Loudest, Gain(plan[c][i])); } }
            double Gain(PolyDo d) => d.Track * (d.Roll != null ? 1 : PolyGain(d.Vol) * PolyAmount(q.Instruments[d.Ins], d.VolLfo >= 0));
            double top = Math.Max(1e-6, waves.Values.Max(w => w.Loudest * w.Scale));
            foreach (var w in waves.Values) { w.S.GlobalVolume = 1; w.I.GlobalVolume = Math.Clamp((int)Math.Round(8192 * w.Loudest * w.Scale / top), 1, 8192); w.S.Volume = 64; }

            // ── Machines: with their own reverb and delay each, or as asked ──
            var res = f.Sections.Select(s => new Cell[s.Rows.Count, ch]).ToList(); var p = place = new Placement { At = f.Sections.Select(s => new double[s.Rows.Count, ch]).ToList(), Follow = true, Separation = o.Separation };
            var sends = plan.SelectMany(z => z).Where(d => d.Hit).Select(d => (d.Rev, d.Dly)).Distinct().OrderBy(s => s).ToList();
            var busy = Enumerable.Range(0, ch).Where(c => plan[c].Any(d => d.Hit)).ToArray();
            bool wet = sends.Any(s => s != (0, 0)), split = o.Layout == Layout.Pan || wet && o.Effects;
            if (wet && !o.Effects)
                rep.Add(o.Layout == Layout.Pan ? "Reverb and delay are not in the song: each machine is named after the reverb and delay sends of its notes" : "Reverb and delay are left out, as asked");
            string Sends((int Rev, int Dly) s) => s == (0, 0) ? "Dry" : (s.Rev > 0 ? $"Rev{s.Rev}" : "") + (s.Rev > 0 && s.Dly > 0 ? "_" : "") + (s.Dly > 0 ? $"Dly{s.Dly}" : "");
            foreach (int only in o.Layout == Layout.Channel ? busy : new[] { -1 }) foreach (var s in split ? sends : sends.Take(1))
            {
                var with = busy.Where(c => (only < 0 || c == only) && (!split || plan[c].Any(d => d.Hit && (d.Rev, d.Dly) == s))).ToArray(); if (with.Length == 0) continue;
                p.Groups.Add(new Placement.Group { Name = only < 0 ? split ? Sends(s) : "Tracker" : $"Track{only + 1:00}" + (split && s != (0, 0) ? "_" + Sends(s) : ""), Channels = with, Rev = split ? s.Rev : 0, Dly = split ? s.Dly : 0 });
                // The Tracker's effects hear a note before it is panned; ours after.  How loud each side is there, on average.
                var hits = with.SelectMany(c => plan[c]).Where(d => d.Hit && (!split || (d.Rev, d.Dly) == s)).ToList();
                p.Groups[^1].L = Math.Sqrt(hits.Average(d => Math.Pow(1 - Math.Max(0, d.Side), 2))); p.Groups[^1].R = Math.Sqrt(hits.Average(d => Math.Pow(1 + Math.Min(0, d.Side), 2)));
            }
            if (p.Groups.Count == 0) p.Groups.Add(new Placement.Group { Name = "Tracker", Channels = busy });
            foreach (var s in f.Sections) { var w = new int[s.Rows.Count, ch]; for (int r = 0; r < s.Rows.Count; r++) for (int c = 0; c < ch; c++) w[r, c] = -1; p.Where.Add(w); }
            bool pans = plan.Any(z => z.Any(d => d.Pan != 0));

            // ── Cells ────────────────────────────────────────────────────────
            var left = new double[all]; double worst = 0;
            for (int c = 0; c < ch; c++)
            {
                int group = -1, vol = 0; PolyWave w = null; PolyDo hit = null; PolyKey keyed = null; int baseNote = 60; double cur = 0, sounds = 0, start = 0, slide = 0, phase = 0, pan = 0;
                for (int i = 0; i < all; i++)
                {
                    var d = plan[c][i]; var row = rows[i]; ref var k = ref res[row.Si][row.R, c]; bool two = false; int used0 = 0;
                    void Say(ref Cell z, int cmd, int arg) { if (used0++ == 0) { z.Cmd = cmd; z.Arg = arg; } else { z.Cmd2 = cmd; z.Arg2 = arg; two = true; } }
                    if (d.Hit)
                    {
                        int g = Math.Max(0, p.Groups.FindIndex(z => z.Channels.Contains(c) && (!split || (z.Rev, z.Dly) == (d.Rev, d.Dly))));
                        if (group >= 0 && g != group) p.Cuts.Add((row.Si, row.R, c, group));
                        group = g; keyed = keyOf[c][i]; w = waves[keyed]; hit = d; var x = q.Instruments[d.Ins];
                        int note = d.Roll != null ? 60 : Math.Clamp(d.Note + x.Tune, 0, 119); start = row.At; cur = 0; slide = 0; phase = 0;
                        if (d.Glide > 0 && d.Last >= 0 && d.Roll == null && !d.Whole) { cur = (Math.Clamp(d.Last + x.Tune, 0, 119) - note) * 64; note = Math.Clamp(d.Last + x.Tune, 0, 119); }
                        baseNote = note; k.Note = note + 1;
                        k.Ins = w.Index; vol = 64;
                        sounds = w.S.LoopLength > 0 ? 1e9 : w.S.Data.Length / (w.S.Rate * Math.Pow(2, (note - 60) / 12.0)) + 0.1;
                        if (pans) { k.HasPan = true; k.Pan = d.Pan; } pan = d.Pan;
                        if (d.Delay > 0) Say(ref k, IT_S, 0xD0 | d.Delay);
                    }
                    if (d.Off && hit != null) { if (d.OffKind == PolyStep.Cut) { Say(ref k, IT_NOTE, 0); sounds = 0; } else { k.Note = 255; sounds = Math.Min(sounds, 0.3); } hit = null; }
                    if (w == null) continue;
                    p.Where[row.Si][row.R, c] = group; if (hit != null && d.Pan != pan) { k.HasPan = true; k.Pan = pan = d.Pan; } p.At[row.Si][row.R, c] = pan;
                    if (hit != null && sounds > 0)
                    {
                        int v = d.Roll != null && w.Loudest <= 0 ? 0 : (int)Math.Round(64 * Gain(d) / Math.Max(1e-9, w.Loudest)); if (v != vol) { k.HasVol = true; k.Vol = v; vol = v; }
                        // Finetune LFO: a vibrato, or slides from row to row for a slow one.  The vibrato's speed has whole steps, so the rows share the rounding.
                        int rate = PitchLfo(d); double period = rate >= 0 ? StepsOf(rate) : 0; var e5 = q.Instruments[hit.Ins].Env[5]; bool own = hit.Roll != null || hit.Whole && period <= Sung() || keyed.Vibrato && d.Lfo < 0, wobble = rate >= 0 && !own && period <= 2 && e5.LfoAmount > 0, drift = rate >= 0 && !own && period > 2;
                        double Lfo(double part) => drift ? PolyFine(100 * PolySwing(e5, period, i + part, d.LfoFrom)) : 0;
                        if (wobble)
                        {
                            double amount = e5.LfoAmount; phase += 2 / period; int s = Math.Clamp((int)Math.Round(phase), 1, 15); phase = Math.Clamp(phase - s, -1, 1);
                            int deep = (int)Math.Round(64 * amount); if (deep > 0) { if (deep <= 15) Say(ref k, IT_U, Math.Min(254, s << 4 | deep)); else Say(ref k, IT_H, s << 4 | Math.Min(15, (int)Math.Round(deep / 4.0))); }
                        }
                        double half = row.At + row.Length / 2 - start, end = row.At + row.Length - start, baseFine = PolyFine(q.Instruments[hit.Ins].Fine);
                        double Pitch(double t, double part) => 64 * (PolyFine(d.Fine) - baseFine + Lfo(part) + slide + d.Up / 16.0 * part + Glide(t));
                        double Glide(double t)
                        {
                            if (hit.Glide <= 0 || hit.Last < 0 || hit.Roll != null || hit.Whole || t >= hit.Glide / 1000) return 0;
                            double a = Math.Pow(2, (hit.Last - hit.Note) / 12.0); return 12 * Math.Log2(a + (1 - a) * Math.Max(0, t) / (hit.Glide / 1000));
                        }
                        if (d.Hit)
                        {
                            // Far from its key, a note starts on the next one: slides at the start of a row reach about a semitone.
                            double first = Pitch(Math.Min(half, 0.002), 0) - cur; int n = Math.Abs(first) > 40 ? (int)Math.Round(first / 64) : 0; n = Math.Clamp(n, -baseNote, 119 - baseNote); k.Note = baseNote + n + 1; cur += 64 * n;
                        }
                        double want = Pitch(end, 1) - cur, bit = 4 * (PolyReader.PolyTicks - 1);
                        if (Math.Abs(want) >= bit / 2)
                        {
                            int a = Math.Clamp((int)Math.Round(Math.Abs(want) / bit), 1, 0xDF);
                            if (!two) { Say(ref k, want > 0 ? IT_F : IT_E, a); cur += Math.Sign(want) * a * bit; want = Pitch(end, 1) - cur; }
                        }
                        else want = Pitch(half, 0.5) - cur;
                        for (int n = 0; n < 2 && !two; n++)
                        {
                            double size = Math.Abs(want); int fine = (int)Math.Round(size); if (fine == 0) break;
                            // Steps of 1/64 semitone up to 15, steps of 4/64 up to 56; the second column takes the rest.
                            int big = (int)Math.Min(14, size / 4); int step = fine <= 15 ? fine : used0 == 0 && fine - 4 * big <= 15 ? 4 * big : 4 * (int)Math.Min(14, Math.Round(size / 4));
                            Say(ref k, want > 0 ? IT_F : IT_E, fine <= 15 ? 0xE0 | step : 0xF0 | step / 4); cur += Math.Sign(want) * step; want -= Math.Sign(want) * step;
                        }
                        worst = Math.Max(worst, Math.Abs(want) < bit ? Math.Abs(want) : 0);
                        slide += d.Up / 16.0;
                    }
                    double level = sounds > 0 ? Gain(plan[c][i].Sounds ? d : hit ?? d) * w.Scale / top * Top(w.S) : 0; if (hit == null && sounds <= 0) level = 0;
                    left[i] += level * (1 + Math.Abs(pan)); sounds -= row.Length;
                }
            }
            place.Peak = Math.Max(0.25, left.Max());
            m.Samples = Enumerable.Range(1, waves.Values.Max(w => w.Index)).Select(_ => new Sample()).ToList(); used = new SortedSet<int>(); var what = new SortedDictionary<int, (Sample, ItInstrument, int)>();
            foreach (var (k, w) in waves) { m.Samples[w.Index - 1] = w.S; used.Add(w.Index); what[w.Index] = (w.S, w.I, k.Ins + 1); }
            place.Data = ItData(what);
            return res;
        }

        // ── Following a track ────────────────────────────────────────────────
        // An effect stays in its slot until the slot gets another one, or a note comes without one.  Slot 1 beats slot 2.
        static PolyDo[] PolyFollow(Module m, FlatSong f, List<PolyRow> rows, int c, Report rep)
        {
            var q = m.Poly; var res = new PolyDo[rows.Count]; var fx = new int[2]; var val = new int[2]; var sent = new (int fx, int val)[2]; var rnd = new Random(1 + c);
            int note = -1, ins = -1, step = -1, last = -1, pass = 0, up = 0; bool fired = true, on = false; PolyRoll roll = null; double res0 = 0; int from = 0;
            int Slot(int t) => fx[0] == t ? val[0] : fx[1] == t ? val[1] : -1;
            for (int i = 0; i < rows.Count; i++)
            {
                var sec = f.Sections[rows[i].Si]; int r = sec.Rows[rows[i].R].Row; var pat = q.Patterns[sec.Pattern]; if (rows[i].R == 0 && i > 0) pass = f.Sections[rows[i].Si - 1].Pattern == sec.Pattern ? pass + 1 : 0;
                var s = c < pat.GetLength(1) ? pat[r, c] : new PolyStep { Note = -1, Vol = -1, Micro = -1 }; var d = res[i] = new PolyDo(); string at = $"pattern {sec.Pattern} step {r + 1} track {c + 1}"; up = 0;

                bool play = true, asked = false;
                for (int j = 1; j >= 0; j--) if (s.Fx(j) == PfChance && !asked)
                {
                    asked = true; int v = s.Val(j);
                    if (v <= 100) { fired = rnd.Next(100) < v; if (v is > 0 and < 100) rep.Add("Chance is decided once, so the song plays the same every time", at); play = fired; }
                    else if (v == 101) play = fired; else if (v == 102) play = !fired;
                    else { int z = v - 103, n, k; bool skip = z >= 36; if (skip) z -= 36; n = 1 + z / 6; k = 1 + z % 6; play = fired = pass % (n + k) < n != skip; }
                }
                if (play)
                {
                    for (int j = 0; j < 2; j++) if (s.Fx(j) is var t && t > 0 && (t >= PolyFx.Length ? t > PfDown : PolyFx[t] != "")) rep.Add($"Effects that are left out: {(t < PolyFx.Length ? PolyFx[t] : t is 43 or 44 ? "envelope effects" : t == 45 ? "Grain length" : "unknown ones")}", at);
                    if (s.Note >= 0 && (s.Ins >= 48 || !q.Instruments.ContainsKey(s.Ins)))
                    {
                        if (s.Ins >= 48) rep.Add(s.Ins < 64 ? "Notes for MIDI instruments are left out" : "Notes for the built-in synths are left out", at);
                        d.Off = on; d.OffKind = PolyStep.Off; on = false; roll = null;
                    }
                    else if (s.Note >= 0)
                    {
                        note = s.Note; ins = s.Ins; step = s.Vol; roll = null;
                        for (int j = 1; j >= 0; j--)
                        {
                            int t = s.Fx(j), v = s.Val(j); fx[j] = t; val[j] = v; sent[j] = (t, v);
                            if (t == PfRoll) { fx[j] = 0; Roll(j, v, false, sec.Pattern, r); }
                            else if (t == PfRndNote) { note = Math.Clamp(note + rnd.Next(-v, v + 1), 0, 127); rep.Add("Random notes, instruments and volumes are chosen once", at); }
                            else if (t == PfRndIns) { int z = Math.Clamp(ins + rnd.Next(-v, v + 1), 0, 47); if (q.Instruments.ContainsKey(z)) ins = z; rep.Add("Random notes, instruments and volumes are chosen once", at); }
                            else if (t == PfRndVol) { int by = s.Fx(1 - j) == PfVol ? s.Val(1 - j) : step >= 0 ? step : q.Instruments[ins].Volume, lo = Math.Max(0, by - v), hi = Math.Min(100, by + v); fx[j] = PfVol; val[j] = hi > lo ? rnd.Next(lo, hi) : lo; rep.Add("Random notes, instruments and volumes are chosen once", at); }
                            else if (t == PfUp) up = v; else if (t == PfDown) up = -v;
                            else if (t == PfMicro) Wait(v);
                        }
                        if (s.Micro >= 0) Wait(s.Micro);
                        if (q.Instruments[ins].Data.Length == 0) { d.Off = on; d.OffKind = PolyStep.Cut; on = false; }
                        else { d.Hit = on = true; d.Last = last; from = r; } last = Key(note);
                    }
                    else if (s.Note != PolyStep.Empty) { if (on) { d.Off = true; d.OffKind = s.Note; } on = false; roll = null; }
                    else
                    {
                        if (s.Vol >= 0) step = s.Vol; else if (s.Vol == -2) step = -1;
                        bool one = false;       // an effect for the song in the second slot keeps the first from being sent
                        for (int j = 1; j >= 0; j--)
                        {
                            int t = s.Fx(j), v = s.Val(j);
                            if (t is 1 or PfMicro or PfChance or PfBreak or PfTempo or PfSwing) { fx[j] = 0; one = true; if (t == 1) roll = null; }
                            else if (t == 0 || t == PfArp || one) { }
                            else if (t == PfRoll) { if (RollSteps[v % 9] > 0 && on) { fx[1 - j] = sent[1 - j].fx == PfRoll ? 0 : sent[1 - j].fx; val[1 - j] = sent[1 - j].val; fx[j] = 0; Roll(j, v, true, sec.Pattern, r); d.Hit = roll != null; d.Last = last; } }
                            else
                            {
                                if (t is PfFineLfo or PfCutLfo) from = r;
                                fx[j] = t; val[j] = v; if (t == PfUp) up = v; else if (t == PfDown) up = -v;
                                if (on && (t is PfReverb or PfDelay or PfTune or PfReverse || t == PfPos && q.Instruments[ins].Mode >= 6)) rep.Add("Tune, reverse and send effects, and positions of wavetables, on a step without a note wait for the next note", at);
                            }
                        }
                    }
                }
                if (ins < 0) continue;
                var x = q.Instruments[ins]; d.Note = d.Roll != null ? note : Key(note); d.Ins = ins;
                if (Slot(PfTune) is >= 0 and var tu) { int by = Math.Min(48, tu) - 24 - (x.Tune - x.Resample); d.Note = Math.Clamp(d.Note + by, 0, 127); if (d.Last >= 0) d.Last = Math.Clamp(d.Last + by, 0, 127); } d.Sounds = on; d.Roll = roll; d.Up = up;
                d.Vol = Slot(PfVol) is >= 0 and var vo ? Math.Min(100, vo) : step >= 0 ? Math.Min(100, step) : x.Volume;
                d.Fine = Slot(PfMicrotune) is >= 0 and var mt ? Math.Clamp((int)(-100 + mt * 200 / 198.0 + (mt < 99 ? -1e-9 : 1e-9)), -100, 100) : x.Fine;
                d.Lfo = Slot(PfFineLfo); d.Pan = ((Slot(PfPan) is >= 0 and var pa ? Math.Min(100, pa) : x.Pan) - 50) / 50.0;
                d.Rev = Slot(PfReverb) is >= 0 and var rv ? Math.Min(100, rv) : x.Reverb; d.Dly = Slot(PfDelay) is >= 0 and var dl ? Math.Min(100, dl) : x.Delay;
                d.Glide = Slot(PfGlide) is >= 0 and var gl ? gl > 50 ? 1000 + (Math.Min(100, gl) - 50) * 280 : gl * 20 : x.Glide;
                d.Pos = x.Mode is 4 or 5 ? -1 : Slot(PfPos); d.Slice = x.Mode is not (4 or 5) || x.Slices.Length == 0 ? -1 : Slot(PfSlice) is >= 0 and var sl ? sl % x.Slices.Length : x.Mode == 5 && d.Roll == null ? Math.Clamp(note - 24, 0, x.Slices.Length - 1) : -1; d.Reverse = Slot(PfReverse) == 1;
                if (d.Hit && x.FilterOn) res0 = x.Resonance; d.Res = res0; d.LfoFrom = from;      // an instrument without a filter gets the resonance of the last one that had it
                d.VolLfo = Slot(PfVolLfo) is >= 0 and var vl ? Math.Min(23, vl) : x.Env[0].On && x.Env[0].Loop ? Math.Min(23, x.Env[0].LfoSpeed) : -1; d.CutLfo = Slot(PfCutLfo);
                d.Bits = Slot(PfBits) is >= 0 and var bt ? Math.Clamp(bt, 4, 16) : x.Bits; d.Drive = Slot(PfDrive) is >= 0 and var dr ? Math.Min(100, dr) : x.Overdrive;
                foreach (var (t, kind) in new[] { (PfLow, 0), (PfHigh, 1), (PfBand, 2) }) if (Slot(t) is >= 0 and var cu) { d.Filter = kind; d.Cut = Math.Min(100, cu) / 100.0; }

                int Key(int n) => q.Instruments[ins].Mode == 5 ? 60 : n;      // a beat slice is chosen by its note and plays at its own pitch
                void Wait(int v)
                {
                    double steps = ((Math.Min(100, v) + 1) * 47 / 100 + 1) / 48.0; d.Delay = Math.Min(15, (int)Math.Round(steps * PolyReader.PolyTicks));
                    if (d.Delay == 15) d.Late = (int)Math.Round(Math.Max(0, steps - 15.5 / PolyReader.PolyTicks) * rows[i].Length * 1000); if (d.Late > 0) d.Late = (int)Math.Round((steps - 15.0 / PolyReader.PolyTicks) * rows[i].Length * 1000);
                }
                void Roll(int j, int v, bool alone, int pattern, int at0)
                {
                    int every = RollSteps[v % 9]; if (every == 0) return; int kind = v / 9, len = 1, other = fx[1 - j] == 0 ? s.Fx(1 - j) : fx[1 - j];
                    for (int z = at0 + 1; z < pat.GetLength(0) && pat[z, c].Note == PolyStep.Empty; z++) len++;
                    int from = alone ? (Slot(PfVol) is >= 0 and var v0 ? v0 : step >= 0 ? step : q.Instruments[ins].Volume) : s.Fx(1 - j) == PfVol ? s.Val(1 - j) : step >= 0 ? step : q.Instruments[ins].Volume;
                    // A volume in the first slot beats the ramp, which a roll writes into its own.
                    roll = new PolyRoll { Every = every, Kind = kind, From = Math.Min(100, from), Length = len, Alone = alone, Ramp = kind is 1 or 2 && !(j == 1 && other == PfVol) };
                }
            }
            return res;
        }

        static void PolyInstrumentNotes(int n, PolyInstrument x, Report rep)
        {
            string at = $"instrument {n + 1}";
            if (x.Env.Length < 6) return;
            if (x.Env[1].On && (x.Env[1].Loop || x.Env[1].Amount != 0) || x.Env[3].On && x.Mode == 6 || x.Env[4].On && x.Mode == 7) rep.Add("Envelopes and LFOs for pan, wavetable and grain position are left out", at);
            if (x.Env[5].On && !x.Env[5].Loop) rep.Add("Finetune envelopes are left out", at);
        }

        static double PolyAmount(PolyInstrument x, bool pulse) => pulse ? Math.Clamp(x.Env[0].LfoAmount, 0, 1) : x.Env[0].On && !x.Env[0].Loop && x.Env[0].Amount is > 0 and <= 1 ? x.Env[0].Amount : 1;

        static ItInstrument PolyEnvelope(PolyInstrument x, PolyKey k, double tickMs)
        {
            var i = new ItInstrument(); var e = x.Env[0]; var p = new List<int>(); int t = 0; int T(double ms) => Math.Max(1, (int)Math.Round(ms / tickMs)); int end = 64;
            if (k.Roll == 0 && k.Late > 0) { p.AddRange(new[] { 0, e.On && !e.Loop && !k.Pulse ? 0 : 64 }); t = T(k.Late); }
            if (e.On && !e.Loop && !k.Pulse && k.Roll == 0)
            {
                if (e.Delay > 0) { if (p.Count == 0) p.AddRange(new[] { 0, 0 }); t += T(e.Delay); }
                if (e.Attack > 0) { p.AddRange(new[] { t, 0 }); t += T(e.Attack); }
                p.AddRange(new[] { t, 64 }); if (e.Hold > 0) p.AddRange(new[] { t += T(e.Hold), 64 });
                if (e.Sustain < 1) { end = (int)Math.Round(64 * e.Sustain); p.AddRange(new[] { t += T(e.Decay), end }); }
            }
            else { p.Clear(); p.AddRange(new[] { 0, 64 }); }
            if (k.Held > 0 && k.Held < t)
            {
                // Let go on the way: from where it is then.
                int n = 0; while (n + 2 < p.Count && p[n + 2] <= k.Held) n += 2; int level = p[n + 1] + (int)Math.Round((p[n + 3] - p[n + 1]) * (double)(k.Held - p[n]) / Math.Max(1, p[n + 2] - p[n]));
                p.RemoveRange(n + 2, p.Count - n - 2); if (k.Held > p[n]) p.AddRange(new[] { k.Held, level }); t = k.Held;
            }
            i.Volume.SusStart = i.Volume.SusEnd = p.Count / 2 - 1; p.AddRange(new[] { Math.Min(9999, t + T(k.Release)), 0 }); i.Volume.Points = p.ToArray();
            return i;
        }

        // ── Samples ──────────────────────────────────────────────────────────
        static (int start, int size) PolyWindow(PolyInstrument x)
        {
            int n = x.WindowSize is 32 or 64 or 128 or 256 or 512 or 1024 or 2048 ? x.WindowSize : 2048; if (n > x.Data.Length) return (0, x.Data.Length);
            return ((int)Math.Min((long)x.Window * n, x.Data.Length - x.Data.Length % n - n), n);
        }

        // What an instrument plays: the part of its sample, then the loop.  next: what the Tracker reads towards from the loop's last point.  That is what follows in the sample, not the loop's first point, so a jump there stays sharp.
        static (double[] d, int loop, int length, double next) PolySource(PolyInstrument x, PolyKey k, int note, bool raw = false)
        {
            bool plain = raw;
            int n = x.Data.Length; int At(int p) => (int)Math.Min(n, (double)p / 65535 * n); double[] Part(int a, int b) { a = Math.Clamp(a, 0, n - 1); b = Math.Clamp(b, a + 1, n); return raw ? Array.ConvertAll(x.Data[a..b], v => (double)v) : x.Data[a..b].Select(v => PolyDrive(v, x.Bits, x.Overdrive)).ToArray(); }
            double One(int i) => plain ? x.Data[Math.Clamp(i, 0, n - 1)] : PolyDrive(x.Data[Math.Clamp(i, 0, n - 1)], x.Bits, x.Overdrive);
            int mode = x.Mode, pos = k.Pos >= 0 ? (int)(Math.Min(100, k.Pos) * 655.35) : -1; double[] d; int l0 = 0, len = 0;
            if (mode == 6) { var (a, size) = PolyWindow(x); if (k.Pos >= 0) a = size * Math.Clamp(Math.Min(100, k.Pos) * (n / size) / 100, 0, Math.Max(0, n / size - 1)); d = Part(a, a + size); return (d, 0, size, One(a + size)); }
            if (mode == 7)
            {
                // The firmware's own arithmetic: a grain in 65535ths of the sample, with its loop one unit inside.
                int unit = (int)Math.Clamp((long)x.GrainLength * 65535 / Math.Max(1, n), 4, 65535), h = unit / 2, g = pos >= 0 ? pos : x.GrainPos, hi = h + (h - Math.Min(g, h)), lo = h + (h - Math.Min(65535 - g, h));
                int s = Math.Max(0, g - lo), e = Math.Min(65535, g + hi); int S(int p) => (int)((float)p * ((float)n / 65535));
                raw = true; d = Part(S(s), S(e)); l0 = Math.Clamp(S(s + 1) - S(s), 0, d.Length - 1); len = Math.Clamp(S(e - 1) - S(s + 1), 1, d.Length - l0);
                if (x.GrainShape != 0) for (int i = 0; i < d.Length; i++) { double p = Math.Clamp((i - l0) / (double)len, 0, 1); d[i] *= x.GrainShape == 1 ? 1 - Math.Abs(2 * p - 1) : Math.Sin(Math.PI * p); }      // triangle and bell
                if (!plain) d = Array.ConvertAll(d, v => PolyDrive(v, x.Bits, x.Overdrive));
                int after = S(s) + l0 + (x.GrainLoop == 1 ? -1 : len); double nx = x.GrainShape != 0 ? 0 : One(after);
                if (x.GrainLoop == 1) { d = d.Skip(l0).Take(len).Reverse().ToArray(); return (d, 0, len, nx); }
                return Loop(d, l0, len, x.GrainLoop, nx);
            }
            if (mode is 4 or 5)
            {
                int s = k.Slice >= 0 ? k.Slice : mode == 5 ? Math.Clamp(note - 24, 0, Math.Max(0, x.Slices.Length - 1)) : x.Slice; int a = 0, b = n;
                if (x.Slices.Length > 0) { s = Math.Min(s, x.Slices.Length - 1); a = At(x.Slices[s]); if (!x.PlayThru && s + 1 < x.Slices.Length) b = At(x.Slices[s + 1]); }
                d = Part(a, b); if (k.Reverse) Array.Reverse(d); return (d, 0, 0, 0);
            }
            int start = pos >= 0 ? pos : x.Start, stop = x.End, p1 = x.Loop1, p2 = x.Loop2;
            if (mode == 0) { if (start >= stop) return (new double[1], 0, 0, 0); d = Part(At(start), At(stop)); if (k.Reverse) Array.Reverse(d); return (d, 0, 0, 0); }
            // A position after the loop's start takes the loop along, as far as there is room for it.
            if (pos >= 0 && start > p1)
            {
                int size = p2 - p1;
                if (stop <= p2) { start = Math.Max(0, p1 - 1); stop = Math.Min(65535, p2 + 1); }
                else if (start + 1 + size > stop) { p2 = stop - 1; p1 = p2 - size; start = Math.Max(0, p1 - 1); }
                else { p1 = start + 1; p2 = p1 + size; }
            }
            if (start >= stop || start > p1 || p1 > p2 || p2 > stop) return (new double[1], 0, 0, 0);      // the Tracker doesn't play these
            int from = At(start), last = Math.Max(from + 2, At(stop)), a1 = At(p1), a2 = Math.Max(a1 + 1, Math.Min(At(p2), last - 1));
            if (k.Reverse)
            {
                // From the end down to the loop's start; from there the loop goes the other way round.
                d = Part(a1 + 1, last); if (a2 - a1 > d.Length) a2 = a1 + d.Length; var up = d[..(a2 - a1)]; var down = d.Reverse().ToArray(); int n0 = down.Length;
                return mode == 1 ? (down, n0 - up.Length, up.Length, One(a1)) : mode == 2 ? (down.Concat(up).ToArray(), n0, up.Length, One(a2 + 1)) : (down.Concat(up).ToArray(), n0 - up.Length, 2 * up.Length, down[n0 - up.Length]);
            }
            d = Part(from, a2); return Loop(d, Math.Min(a1 - from, d.Length - 1), Math.Max(1, d.Length - Math.Min(a1 - from, d.Length - 1)), mode == 2 ? 1 : mode == 3 ? 2 : 0, One(mode == 2 ? a1 - 1 : a2));
        }

        // kind: 0 forward, 1 backward, 2 there and back, which has no jump
        static (double[], int, int, double) Loop(double[] d, int at, int len, int kind, double next)
        {
            if (kind == 0) return (d[..(at + len)], at, len, next);
            int turn = kind == 1 || len < 2 ? 0 : 1;      // there and back, it turns before the loop's first sample
            var back = d.Skip(at + turn).Take(len - turn).Reverse(); var all = d.Take(at + len).Concat(back).ToArray(); return kind == 1 ? (all, at + len, len, next) : (all, at + turn, 2 * (len - turn), all[at + turn]);
        }

        // Overdrive and bit depth come before the filter.
        static double PolyDrive(double u, int bits, int drive)
        {
            if (bits < 16) u = (short)((short)Math.Clamp(u, -32768, 32767) & ~((1 << (16 - bits)) - 1));
            if (drive == 0) return u;
            double a = Math.Abs(u) * (drive * 8 + 128) / 256.0 / 32767, y = a > 0.5 ? 1 : a > 0.25 ? 1 - (2 - 4 * a) * (2 - 4 * a) / 4 : 3 * a; return Math.Sign(u) * y * 32767;
        }

        // An LFO of the Tracker, from -amount to amount.  It runs with the song, shifted by the step of the pattern the note came on.
        static double PolyShape(int shape, double p) { p -= Math.Floor(p); return shape switch { 0 => 1 - p, 1 => p, 2 => 1 - Math.Abs(2 * p - 1), _ => p < 0.5 ? 1 : 0 }; }
        static double PolySwing(PolyEnv e, double period, double step, int from) => e.LfoAmount * (2 * PolyShape(e.LfoShape, (step + from) / period) - 1);

        // The filter with a cutoff that moves: Set, then Run for each sample.
        sealed class PolySvf
        {
            double fm, damp, was, low, band; int type = -1;
            public void Set(int kind, double cut, double res) { if (kind < 0) was = low = band = 0; type = kind; fm = 2 * Math.Sin(Math.PI * Math.Min(14900, 20 * Math.Pow(2, (int)(Math.Clamp(cut, 0, 1) * 477) / 50.0)) / 88200); damp = 1 / Math.Clamp(res + 0.7, 0.7, 5); }
            public double Run(double v)
            {
                if (type < 0) return v;
                low += fm * band; double high = (v + was) / 2 - low - damp * band; was = v; band += fm * high; double l = low, b = band, h = high;
                low += fm * band; high = v - low - damp * band; band += fm * high; return (type == 0 ? low + l : type == 1 ? high + h : band + b) / 2;
            }
        }

        // The filter on one row, with its LFO or envelope.  off: seconds since the note was let go, or below 0.
        static void PolyTone(PolySvf f, PolyInstrument x, PolyDo d, double res, double step, double since, double off)
        {
            int kind = d.Filter >= 0 ? d.Filter : x.FilterOn ? x.Filter : -1; double cut = d.Filter >= 0 ? d.Cut : x.Cutoff; var e = x.Env[2];
            if (x.FilterOn && kind >= 0)
            {
                int rate = d.CutLfo >= 0 ? d.CutLfo : e.On && e.Loop ? e.LfoSpeed : -1;
                if (rate >= 0) cut += PolySwing(e, LfoSteps[Math.Min(28, rate)], step, d.LfoFrom);
                else if (e.On)
                {
                    double Up(double ms) { ms -= e.Delay; if (ms < 0) return 0; if (ms < e.Attack) return ms / e.Attack; ms -= e.Attack + e.Hold; return ms < 0 ? 1 : ms < e.Decay ? 1 + (e.Sustain - 1) * ms / e.Decay : e.Sustain; }
                    cut += e.Amount * (off < 0 ? Up(since * 1000) : off * 1000 < e.Release ? Up((since - off) * 1000) * (1 - off * 1000 / e.Release) : 0);
                }
            }
            f.Set(kind, cut, res);
        }

        static double Envelope(PolyEnv e, double ms)
        {
            if (!e.On || e.Loop) return 1; ms -= e.Delay; if (ms < 0) return 0; if (ms < e.Attack) return ms / e.Attack; ms -= e.Attack + e.Hold; if (ms < 0) return 1;
            return ms < e.Decay ? 1 + (e.Sustain - 1) * ms / e.Decay : e.Sustain;
        }

        // What moves in a note, read back from its key, to tell how far two notes are apart: about in octaves of the filter.
        sealed class PolyMotion
        {
            public readonly PolyKey Key; readonly int[] kind; readonly double[] cut; readonly string[] rest; readonly double phase = -1, pitchPhase = -1, length, sway; readonly string head;
            public PolyMotion(PolyKey k, PolyInstrument x)
            {
                Key = k; int bar = k.Moves.IndexOf('|'); var h = k.Moves[..bar].Split('/'); double P(string t) => t == "" ? -1 : double.Parse(t) / 24; phase = P(h[0]); pitchPhase = P(h[1]); head = h[2] + "/" + h[3]; length = double.Parse(h[4]) / 6 / Math.Log(2);
                var r = k.Moves[(bar + 1)..].Split(';', StringSplitOptions.RemoveEmptyEntries); int n = Math.Min(64, r.Length); kind = new int[n]; cut = new double[n]; rest = new string[n]; sway = x.Env[2].LfoAmount;
                for (int i = 0; i < n; i++) { var t = r[i].Split(':', 3); kind[i] = int.Parse(t[0]); cut[i] = double.Parse(t[1]); rest[i] = t[2]; }
            }
            static double Turn(double a, double b) { if (a < 0 && b < 0) return 0; if (a < 0 || b < 0) return 0.5; double d = Math.Abs(a - b) % 1; return Math.Min(d, 1 - d); }
            public double From(PolyMotion o)      // playing the other's wave
            {
                int n = kind.Length, m = Math.Min(n, o.kind.Length); double far = 0; for (int i = 0; i < m; i++) far += kind[i] != o.kind[i] ? 3 : Math.Abs(cut[i] - o.cut[i]) * 9.5 + (rest[i] == o.rest[i] ? 0 : 1.5);
                int note = Key.Bucket - o.Key.Bucket; return (far + (n - m) * 3) / n + Math.Abs(note) / 6.0 + Math.Max(0, note) / 6.0 + Turn(phase, o.phase) * 38 * sway + Turn(pitchPhase, o.pitchPhase) * 0.5 + (head == o.head ? 0 : 2) + Math.Abs(length - o.length) * 2;
            }
        }

        // A note rendered as it sounds, at the Tracker's own rate: the sample, bit depth and overdrive, then the filter, row by row.
        static (Sample, double) PolyWhole(PolyInstrument x, PolyKey k, PolyDo[] plan, int at, List<PolyRow> rows, double more, double sung)
        {
            var d = plan[at]; int count = k.Moves.Count(q => q == ';'), note = Math.Clamp(d.Note + x.Tune, 0, 119), let = at + 1; while (let < plan.Length && !plan[let].Hit && !plan[let].Off) let++;
            var (s, ls, ln, next) = PolySource(x, k, d.Note, true); double step = Math.Pow(2, (note - 60) / 12.0) * (x.Mode == 6 ? 440 * Math.Pow(2, 0.25) * s.Length / 44100 : 1), pos = 0, fine0 = Math.Pow(2, PolyFine(x.Fine) / 12), sway = 1, swell = 1, glide = d.Glide > 0 && d.Last >= 0 ? d.Glide / 1000 : 0, below = Math.Pow(2, (Math.Clamp(d.Last + x.Tune, 0, 119) - note) / 12.0);
            double end = 0.03; for (int j = at; j < Math.Min(rows.Count, at + count); j++) end += rows[j].Length; end = Math.Min(end * 1.02 * more, 40); bool dead = d.VolLfo >= 0 && let < plan.Length && plan[let].Off; if (dead) end = Math.Min(end, rows[let].At - rows[at].At - 0.0015);      // stops dead there, as on the Tracker; a little early, before Pedal Tracker fades it
            var y = new List<double>((int)(end * 44100) + 1); var f = new PolySvf();
            int row = at; double t0 = rows[at].At, off = let < plan.Length && plan[let].Off ? rows[let].At - t0 : 1e9; var e5 = x.Env[5]; int vl = -1; double vol0 = at;
            for (int i = 0; i < end * 44100; i++)
            {
                if (i % 16 == 0)
                {
                    double t = i / 44100.0; while (row + 1 < rows.Count && row + 1 < at + count && rows[row + 1].At - t0 <= t) row++;
                    var z = plan[row]; double now = row + Math.Min(1.5, (t - rows[row].At + t0) / rows[row].Length); PolyTone(f, x, z, d.Res, now, t, t >= off ? t - off : -1);
                    int rate = z.Lfo >= 0 ? z.Lfo : e5.On && e5.Loop ? e5.LfoSpeed : -1;
                    sway = rate < 0 || LfoSteps[Math.Min(28, rate)] > sung ? 1 : Math.Pow(2, PolyFine(Math.Clamp(x.Fine + 100 * PolySwing(e5, LfoSteps[Math.Min(28, rate)], now, z.LfoFrom), -100, 100)) / 12) / fine0;
                    if (t < glide) sway *= below + (1 - below) * t / glide;
                    if (z.VolLfo != vl) { vl = z.VolLfo; if (row > at) vol0 = row; } swell = vl < 0 ? 1 : PolyShape(x.Env[0].LfoShape, (now - vol0) / VolLfoSteps[vl]);
                    if (vl < 0 && k.Pulse) swell = Envelope(x.Env[0], t * 1000);
                    if (ln == 0 && pos >= s.Length - 1) { if (k.Filter < 0 && d.Filter < 0 && !x.FilterOn || y.Count > 2000 && y.Skip(y.Count - 2000).All(v => Math.Abs(v) < 0.5)) break; }
                }
                double u = 0;
                if (ln > 0) while (pos >= ls + ln) pos -= ln;
                if (ln > 0 || pos < s.Length - 1) { int a = (int)pos; u = s[a] + ((a + 1 < s.Length ? s[a + 1] : ln > 0 ? next : s[a]) - s[a]) * (pos - a); }
                var w = plan[row]; y.Add(f.Run(PolyDrive(u * swell, w.Bits, w.Drive))); pos += step * sway;
            }
            if (dead && y.Count > 400)
            {
                // The Tracker stops at the end of a block of 128 samples, so how loud the click is changes from note to note; this is a middling one.
                double mean = Math.Sqrt(y.Skip(y.Count - 400).Average(v => v * v)); int cut = Enumerable.Range(y.Count - 128, 128).MinBy(i => Math.Abs(Math.Abs(y[i]) - mean)); y.RemoveRange(cut + 1, y.Count - cut - 1);
                y.AddRange(new double[600]);
            }
            return PolyStore(y.ToArray());
        }

        // The Tracker's state variable filter, run at a rate that puts its cutoff where the note needs it.
        static double[] PolyFilter(double[] d, double res, int type, double cut, double ratio)
        {
            const double Most = 14900;      // the Tracker's own limit; a little higher the filter runs away
            double hz = Math.Min(Most, 20 * Math.Pow(2, (int)(cut * 477) / 50.0) / ratio), fm = 2 * Math.Sin(Math.PI * hz / 88200), damp = 1 / Math.Clamp(res + 0.7, 0.7, 5), was = 0, low = 0, band = 0; var y = new double[d.Length];
            for (int i = 0; i < d.Length; i++)
            {
                double v = d[i]; low += fm * band; double high = (v + was) / 2 - low - damp * band; was = v; band += fm * high; double l = low, b = band, h = high;
                low += fm * band; high = v - low - damp * band; band += fm * high; y[i] = (type == 0 ? low + l : type == 1 ? high + h : band + b) / 2;
            }
            return y;
        }

        // Returns the wave, its volume, how much faster than its sample it was rendered, and whether it is what the Tracker plays, point by point.
        static (Sample, double, double, bool) PolyWaveOf(PolyInstrument x, PolyKey k, double note, bool straight)
        {
            var (d, at, len, next) = PolySource(x, k, (int)note); double pace = 1; bool ready = false; const int Settle = 6000;      // so long the filter gets before its loop begins, anywhere in a round
            double ratio = Math.Pow(2, (note - 60) / 12) * (x.Mode == 6 ? 440 * Math.Pow(2, 0.25) * d.Length / 44100 : 1);
            if (k.Filter >= 0)
            {
                double res = x.FilterOn ? x.Resonance : k.Res; bool fits = d.Length / ratio < 400000;
                double[] Slow()      // the filter worked into the sample as it is
                {
                    if (len == 0) return PolyFilter(d, res, k.Filter, k.Cut, ratio);
                    var on = new double[at + len + Settle]; for (int i = 0; i < on.Length; i++) on[i] = d[i < at + len ? i : at + (i - at) % len]; return PolyFilter(on, res, k.Filter, k.Cut, ratio);
                }
                // The Tracker reads the sample at the note's speed and filters that, with the tones that reading between its points adds.  Only a dull one can do without: long, slow and below the filter.
                var slow = fits && (ratio > 1 || k.Filter > 0 || len is > 0 and < 4096) ? null : Slow();
                if (fits && (slow == null || PolyRough(PolyStore(slow).Item1.Data) > PolyFineness))
                {
                    double[] fast; ready = true;
                    if (len > 0)
                    {
                        // The loop takes a whole number of points; a short one goes round several times.
                        int turns = Math.Clamp((int)Math.Ceiling(2048 * ratio / len), 1, 64), m = Math.Max(4, (int)Math.Round(turns * len / ratio)); pace = turns * len / (double)m; int lead = (int)(at / pace); fast = new double[lead + m + Settle];
                        for (int i = 0; i < fast.Length; i++)
                        {
                            double p = i < lead ? at - (lead - i) * pace : at + (i - lead) % m * pace % len; int a = Math.Min((int)p, at + len - 1); fast[i] = d[a] + ((a + 1 < at + len ? d[a + 1] : next) - d[a]) * (p - a);
                        }
                        at = fast.Length - m; len = m;
                    }
                    else { fast = new double[(int)((d.Length - 1) / ratio) + 1]; for (int i = 0; i < fast.Length; i++) { double p = i * ratio; int a = (int)p; fast[i] = d[a] + (d[Math.Min(a + 1, d.Length - 1)] - d[a]) * (p - a); } pace = ratio; }
                    d = PolyFilter(fast, res, k.Filter, k.Cut, ratio / pace);
                }
                else { d = slow; if (len > 0) at = d.Length - len; }
            }
            else if (k.Bucket > 3060 && len == 0 && note is 72 or 84 or 96) { int by = 1 << (int)(note - 60) / 12; d = d.Where((_, i) => i % by == 0).ToArray(); pace = by; }      // every second, fourth or eighth point
            else if (len > 0 && !straight && Math.Pow(next - d[at], 2) > 3e-4 * d.Skip(at).Sum(v => v * v))
            {
                // Pedal Tracker would read from the loop's last point to its first.  With more points on the same lines that is only a small part of the way.
                int by = (int)Math.Clamp(Math.Ceiling(2 / ratio), 2, Math.Clamp(200000 / d.Length, 2, 32)); var y = new double[d.Length * by];
                for (int i = 0; i < d.Length; i++) { double to = i + 1 < d.Length ? d[i + 1] : next; for (int j = 0; j < by; j++) y[i * by + j] = d[i] + (to - d[i]) * j / by; }
                d = y; at *= by; len *= by; pace = 1.0 / by;
            }
            var (s, scale) = PolyStore(d); s.LoopStart = at; s.LoopLength = len; return (s, scale, pace, ready);
        }

        // What reading between the points does to a wave, against its own level: the highs it takes away, the tones it adds.
        const double PolyFineness = 0.01;      // 40 dB down: above 2.5 kHz, for noise
        static double PolyRough(short[] d)
        {
            double e = 0, a = 1; for (int i = 1; i + 1 < d.Length; i++) { double z = d[i + 1] - 2.0 * d[i] + d[i - 1]; e += z * z; a += (double)d[i] * d[i]; }
            return Math.Sqrt(e / a) / 12;
        }

        // Twice the points: the old ones, and between them what a steep filter at the old rate's limit puts there.
        static double[] PolyTwice(short[] d, int at, int len)
        {
            const int Reach = 24; var h = new double[Reach]; double sum = 0;
            for (int k = 0; k < Reach; k++) { double t = k + 0.5, w = 0.42 + 0.5 * Math.Cos(Math.PI * t / Reach) + 0.08 * Math.Cos(2 * Math.PI * t / Reach); h[k] = Math.Sin(Math.PI * t) / (Math.PI * t) * w; sum += 2 * h[k]; }
            int n = d.Length; double V(int i) => i < 0 ? 0 : i < n ? d[i] : len > 0 ? d[at + (i - at) % len] : 0; var y = new double[2 * n];
            for (int i = 0; i < n; i++) { double z = 0; if (i >= Reach && i + Reach < n) for (int k = 0; k < Reach; k++) z += h[k] * (d[i - k] + d[i + 1 + k]); else for (int k = 0; k < Reach; k++) z += h[k] * (V(i - k) + V(i + 1 + k)); y[2 * i] = d[i]; y[2 * i + 1] = z / sum; }
            return y;
        }

        static (Sample, double) PolyStore(double[] d)
        {
            double top = d.Length > 0 ? d.Max(Math.Abs) : 0, scale = top > 32767 ? top / 32767 : 1;
            return (new Sample { Data = d.Select(v => (short)Math.Round(v / scale)).ToArray(), Root = 81 }, scale);
        }

        // ── Rolls ────────────────────────────────────────────────────────────
        // Every hit starts the sample again; the filter runs on.  Notes and volumes change from hit to hit.
        static (Sample, double) PolyRollWave(PolyInstrument x, PolyKey k, PolyDo[] plan, int at, List<PolyRow> rows)
        {
            var d = plan[at]; var w = d.Roll; int stop = at + 1; while (stop < plan.Length && !plan[stop].Hit && !plan[stop].Off) stop++;
            double t0 = rows[at].At, end = (stop < plan.Length ? rows[stop].At : rows[^1].At + rows[^1].Length) - t0, tail = stop < plan.Length && plan[stop].Off ? 0.35 : 0.02; if (end > 20) end = 20;
            var y = new double[(int)((end + tail) * 44100) + 1]; var rnd = new Random(k.Roll); int note = d.Note, count = 0; double fine = PolyFine(x.Fine), amount = PolyAmount(x, d.VolLfo >= 0);
            int over = at + 1; while (over < stop && rows[over].Si == rows[at].Si) over++; double hits = over < rows.Count ? rows[over].At - t0 : 1e9;      // a roll ends with its pattern
            // Micro-steps of 48 to a step, each step as long as its row.
            double When(int micro) { int i = at + micro / 48; return i < rows.Count ? rows[i].At - t0 + rows[i].Length * (micro % 48) / 48 : 1e9; }
            for (int n = 0; ; n++)
            {
                int micro = n == 0 ? 0 : n * w.Every + (w.Alone ? 0 : 1); double from = When(micro), to = Math.Min(end + tail, When((n + 1) * w.Every + (w.Alone ? 0 : 1))); if (from >= end || from >= hits - 1e-9) break; if (to > end || to >= hits - 1e-9) to = end + tail;
                if (w.Kind == 5) note = Math.Clamp(note + rnd.Next(-12, 13), 0, 127); else if (n > 0 || w.Alone) { if (w.Kind == 4) note = Math.Min(127, note + 1); if (w.Kind == 3) note = Math.Max(0, note - 1); }
                double part = Math.Min(1, (micro + (w.Alone ? 1 : 0)) / (48.0 * w.Length)); int v = !w.Ramp ? d.Vol : (int)(w.From * (w.Kind == 2 ? part : 1 - part)); count++;
                var (s, ls, ln, next) = PolySource(x, k, note); int key = Math.Clamp((x.Mode == 5 ? 60 : note) + x.Tune, 0, 119); double step = Math.Pow(2, (key - 60 + fine) / 12) * (x.Mode == 6 ? 440 * Math.Pow(2, 0.25) * s.Length / 44100 : 1), pos = 0, gain = PolyGain(v) * amount;
                int row = at + (micro + (w.Alone ? 1 : 0)) / 48; if (row >= rows.Count) row = rows.Count - 1; int step0 = rows[row].Step;
                double Step(double sec) { int j = row; while (j + 1 < rows.Count && rows[j + 1].At - t0 <= sec) j++; return j + Math.Min(1.5, (sec - rows[j].At + t0) / rows[j].Length); }
                double Sway(double sec)
                {
                    var e = x.Env[5]; int speed = d.Lfo >= 0 ? d.Lfo : e.On && e.Loop ? e.LfoSpeed : -1; if (speed < 0) return 1;
                    return Math.Pow(2, (PolyFine(Math.Clamp(x.Fine + 100 * PolySwing(e, LfoSteps[Math.Min(28, speed)], Step(sec), step0), -100, 100)) - fine) / 12);
                }
                double Swell(double sec) => d.VolLfo < 0 ? 1 : PolyShape(x.Env[0].LfoShape, (Step(sec) - Step(from)) / VolLfoSteps[d.VolLfo]); double swell = 1;
                double sway = 1;
                for (int i = (int)(from * 44100), first = i; i < (int)(to * 44100) && i < y.Length; i++, pos += step * sway)
                {
                    if ((i - first) % 16 == 0) { sway = Sway(i / 44100.0); swell = Swell(i / 44100.0); }
                    if (ln > 0) while (pos >= ls + ln) pos -= ln; else if (pos >= s.Length - 1) break;
                    int a = (int)pos; y[i] += (s[a] + ((a + 1 < s.Length ? s[a + 1] : ln > 0 ? next : s[a]) - s[a]) * (pos - a)) * gain * swell * (d.VolLfo >= 0 ? 1 : Envelope(x.Env[0], (i - first) / 44.1));
                }
            }
            var tone = new PolySvf(); int at1 = at;
            for (int i = 0; i < y.Length; i++)
            {
                if (i % 16 == 0) { double t = i / 44100.0; while (at1 + 1 < rows.Count && at1 + 1 <= stop && rows[at1 + 1].At - t0 <= t) at1++; int on = Math.Min(at1, plan.Length - 1); if (on > at && plan[on].Hit) on--; PolyTone(tone, x, plan[on], d.Res, at1 + Math.Min(1.5, (t - rows[at1].At + t0) / rows[at1].Length), t, -1); }
                y[i] = tone.Run(y[i]);
            }
            var (z, scale) = PolyStore(y); if (scale == 1) { double top = y.Max(Math.Abs); if (top > 0) { scale = top / 32767; z.Data = y.Select(v => (short)Math.Round(v / scale)).ToArray(); } }
            return (z, scale);

        }
    }
}
