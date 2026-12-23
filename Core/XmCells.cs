// SPDX-License-Identifier: GPL-3.0-or-later
// FastTracker 2 cells for Pedal Tracker's FastTracker 2 mode.
//
// Pan works as for Scream Tracker 3: a channel moves to the machine at its pan
// position with its next note.  FastTracker remembers arguments per command and
// channel, so after such a move the ones the new machine doesn't know are
// written out.  An instrument may hold several samples; each gets its own wave.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace PedalReTracker
{
    public static partial class Converter
    {
        // What FastTracker remembers: one entry per command, or per digit of it.
        enum M { Up, Down, Porta, VibSpeed, VibDepth, Vol, TremSpeed, TremDepth, Offset, FineUp, FineDown, FineVolUp, FineVolDown, ExtraUp, ExtraDown, RetrigVol, Retrig, Tremor, VibWave, TremWave, Gliss, Count }

        sealed class XmChannel
        {
            public int Ins, Key, Sounding;          // instrument, last note, its wave
            public double Vol, Left, Env = 1;       // for the level: volume, seconds of sound left, the envelope's top
            public int[] Real = new int[(int)M.Count];
            public int SlideMem, FineUpMem, FineDownMem;
        }
        sealed class XmMachine { public int Wave; public int[] Mem = new int[(int)M.Count]; }

        // A delayed note (EDx) and E90 start their note in any case.
        static bool XmPorta(in Cell k) => k.Cmd is 0x3 or 0x5 || k.HasVol && k.Vol >= 0xF0 && !(k.Cmd == 0xE && (k.Arg == 0x90 || k.Arg > 0xD0 && k.Arg < 0xE0));

        static List<Cell[,]> PrepareXm(Module m, FlatSong f, Options o, Report rep, out SortedSet<int> used, out Placement place)
        {
            int ch = m.Channels, count = m.Instruments.Count; place = PlaceXm(m, f, o, rep);
            var res = new List<Cell[,]>(); var ours = new Dictionary<(int, int), XmMachine>();
            var st = Enumerable.Range(0, ch).Select(_ => new XmChannel()).ToArray(); var last = Enumerable.Repeat(-1, ch).ToArray();

            // ── Waves: an instrument's first sample keeps its number, the others go after the last instrument.
            var mentioned = new HashSet<int>();
            foreach (var s in f.Sections) foreach (var r in s.Rows) for (int c = 0; c < ch; c++) mentioned.Add(m.Patterns[s.Pattern][r.Row, c].Ins);
            var free = new Queue<int>(Enumerable.Range(count + 1, Math.Max(0, 200 - count)).Concat(Enumerable.Range(1, Math.Min(200, count)).Where(i => !mentioned.Contains(i))));
            var wave = new Dictionary<(int ins, int sample), int>(); var own = new HashSet<int>(); var what = new SortedDictionary<int, (Sample s, Instrument x)>();
            int WaveOf(int ins, int note, string at)
            {
                var x = ins >= 1 && ins <= count ? m.Instruments[ins - 1] : null;
                int k = x == null || x.Samples.Count == 0 ? -1 : x.Keymap[Math.Clamp(note, 1, 96) - 1]; if (x != null && k >= x.Samples.Count) k = -1;
                var key = x == null ? (0, 0) : (ins, k);
                if (wave.TryGetValue(key, out int w)) return w;
                if (x == null) rep.Add("Instrument numbers the file does not have; they play as silence", at);
                if (x != null && ins <= 200 && own.Add(ins)) w = ins;
                else if (free.Count > 0) w = free.Dequeue();
                else { rep.Add("The song uses more samples than ReBuzz has waves; some notes play another sample of their instrument", at); return x != null && ins <= 200 ? ins : 200; }
                what[w] = (k >= 0 ? x.Samples[k] : new Sample { Name = x?.Name ?? "", Volume = 0 }, x);
                return wave[key] = w;
            }

            // ── Cells, and the level on the way ──────────────────────────────
            double sep = Math.Clamp(o.Separation, 0, 100) / 100.0, peak = 0;
            var side = place.Groups.Select(g => XmGains(g.Pan * sep)).ToArray();
            for (int si = 0; si < f.Sections.Count; si++)
            {
                var s = f.Sections[si]; var a = new Cell[s.Rows.Count, ch]; res.Add(a);
                for (int r = 0; r < s.Rows.Count; r++)
                {
                    var pr = s.Rows[r]; double left = 0, right = 0;
                    for (int c = 0; c < ch; c++)
                    {
                        int g = place.Where[si][r, c]; if (g < 0) continue;
                        var k = m.Patterns[s.Pattern][pr.Row, c]; var t = st[c]; string at = $"pattern {s.Pattern} row {pr.Row} channel {c + 1}";
                        bool delayed = k.Cmd == 0xE && k.Arg > 0xD0 && k.Arg < 0xE0;
                        if (pr.Repeat)
                        {
                            // Only what happens between two rows goes on during a pattern delay.
                            if (!delayed) { k.Note = k.Ins = 0; if (k.Vol >> 4 is not (0x6 or 0x7 or 0xB or 0xF)) k.HasVol = false; }
                            if (k.Cmd is 0x9 or 0xC or 0xF or 0x15 or 0x21 || k.Cmd == 0xE && k.Arg >> 4 is not (0x9 or 0xC or 0xD) || k.Cmd == 0x14 && k.Arg == 0) k.Cmd = k.Arg = 0;
                        }
                        if (g != last[c]) { if (last[c] >= 0) place.Cuts.Add((si, r, c, last[c])); last[c] = g; }
                        if (!ours.TryGetValue((c, g), out var my)) ours[(c, g)] = my = new XmMachine();

                        // Instrument and note
                        double before = t.Left > 0 ? t.Vol * t.Env : 0; int volBefore = (int)t.Vol;
                        int chosen = k.Ins; if (k.Ins > 0) t.Ins = k.Ins;
                        bool note = k.Note is > 0 and < 255;
                        if (note && t.Ins == 0) { note = false; k.Note = 0; rep.Add("Notes with no instrument chosen yet were left out", at); }
                        bool fires = note && !(XmPorta(k) && t.Key > 0) && !(k.Cmd == 0x14 && k.Arg == 0);
                        if (fires)
                        {
                            int w = WaveOf(t.Ins, k.Note, at); var smp = what[w].s; int high = k.Note - 1 + smp.Relative;
                            if (high is < 0 or > 118 && smp.Data.Length > 0) { k.Note = 0; fires = false; rep.Add("Notes beyond FastTracker 2's range (C-0 to B-9) stay silent there, and here", at); if (chosen > 0) k.Ins = w; }
                            else
                            {
                                t.Key = k.Note; t.Sounding = w;
                                if (chosen == 0 && my.Wave != w)
                                {
                                    // Another sample of the instrument needs a wave number, which also resets the volume.
                                    k.Ins = w; k.Cmd2 = 0xC; k.Arg2 = volBefore;
                                    rep.Add("A note without an instrument number changes to another sample of the instrument; its envelope starts again there", at);
                                }
                                else k.Ins = chosen > 0 ? w : 0;
                            }
                            if (k.Ins > 0) my.Wave = w;
                        }
                        else if (chosen > 0) k.Ins = my.Wave = WaveOf(t.Ins, t.Key > 0 ? t.Key : note ? k.Note : 49, at);

                        XmLevel(t, k, fires, chosen > 0, pr.Speed, what);
                        XmCommand(ref k, t.Real, my.Mem, pr, c, at, rep, place.At != null);
                        a[r, c] = k;

                        double v = Math.Max(before, t.Left > 0 ? t.Vol * t.Env : 0) / 64; t.Left -= pr.Speed * 2.5 / pr.Tempo;
                        if (t.Sounding > 0) v *= Top(what[t.Sounding].s);
                        var here = place.At != null ? XmGains(place.At[si][r, c]) : side[g];
                        left += v * here.l; right += v * here.r;
                    }
                    peak = Math.Max(peak, Math.Max(left, right) * pr.Global / 64);
                }
            }
            place.Peak = Math.Max(peak, 0.25);
            used = new SortedSet<int>(what.Keys);
            m.Samples = Enumerable.Range(1, used.Count > 0 ? used.Max : 0).Select(i => what.TryGetValue(i, out var x) ? x.s : new Sample()).ToList();
            if (place.At == null && what.Values.Any(x => x.x != null && x.x.PanEnvelope)) rep.Add("Pan envelopes do not move the sound; their average position is used: instruments " + string.Join(", ", Enumerable.Range(1, count).Where(i => m.Instruments[i - 1].PanEnvelope && mentioned.Contains(i))));
            place.Data = XmData(what, place.At != null);
            return res;
        }

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Sample, object> _top = new();
        static double Top(Sample s) => (double)_top.GetValue(s, q => q.Data.Length == 0 ? 0.0 : q.Data.Max(v => Math.Abs((int)v)) / 32768.0);

        // The volume a channel has after this row, and how long its sample still sounds.
        static void XmLevel(XmChannel t, in Cell k, bool fires, bool ins, int speed, SortedDictionary<int, (Sample s, Instrument x)> what)
        {
            if (t.Sounding == 0) return;
            var (s, x) = what[t.Sounding]; bool env = x != null && x.Envelope.Length > 0; int n = speed - 1, a = k.Arg, lo = a & 15;
            if (fires)
            {
                double rate = s.Rate * Math.Pow(2, (k.Note - (s.Root / 16 * 12 + s.Root % 16)) / 12.0);
                t.Left = s.LoopLength > 0 ? 1e9 : s.Data.Length / Math.Max(1, rate);
                t.Env = env ? Math.Min(64, x.Envelope.Where((_, i) => i % 2 == 1).Max()) / 64.0 : 1;
            }
            if (k.Note == 255 || k.Cmd == 0x14)
            {
                if (!env) t.Vol = 0;
                else if (x.Fadeout > 0) t.Left = Math.Min(t.Left, 32768.0 / x.Fadeout * 0.02 * 2);
            }
            if (ins) t.Vol = s.Volume;
            double v = t.Vol;
            void Slide(int arg) { if (arg > 0) t.SlideMem = arg; arg = t.SlideMem; v += n * (arg > 15 ? arg >> 4 : -arg); }
            if (k.HasVol)
                switch (k.Vol >> 4)
                {
                    case <= 5: if (k.Vol <= 0x50) v = k.Vol - 0x10; break;
                    case 6: v -= n * (k.Vol & 15); break;
                    case 7: v += n * (k.Vol & 15); break;
                    case 8: v -= k.Vol & 15; break;
                    case 9: v += k.Vol & 15; break;
                }
            switch (k.Cmd)
            {
                case 0x5: case 0x6: case 0xA: Slide(a); break;
                case 0xC: v = a; break;
                case 0xE when a >> 4 == 0xA: if (lo > 0) t.FineUpMem = lo; v += t.FineUpMem; break;
                case 0xE when a >> 4 == 0xB: if (lo > 0) t.FineDownMem = lo; v -= t.FineDownMem; break;
                case 0xE when a >> 4 == 0xC: v = 0; break;
                case 0x1B when a >> 4 > 8: v = 64; break;
            }
            t.Vol = Math.Clamp(v, 0, 64);
        }

        static void XmCommand(ref Cell k, int[] real, int[] my, PlayedRow pr, int c, string at, Report rep, bool pan)
        {
            // 0 = the last one.  Only where the machine would remember another value is it written out.
            int Recall(M i, int v)
            {
                if (v > 0) { real[(int)i] = my[(int)i] = v; return v; }
                if (my[(int)i] == real[(int)i]) return 0;
                return my[(int)i] = real[(int)i];
            }
            bool Differ(M i) => my[(int)i] != real[(int)i];
            int Now(M i) => my[(int)i] = real[(int)i];
            void Set(M i, int v) => real[(int)i] = my[(int)i] = v;
            int cmd = k.Cmd, a = k.Arg, x = a >> 4, y = a & 15, second = -1, arg2 = 0;

            // Volume column.  A command that only makes sense with a remembered value the machine lacks goes to the second command.
            int vol = -1;
            if (k.HasVol)
            {
                int v = k.Vol, d = v & 15;
                if (v <= 0x50) vol = v - 0x10;
                else switch (v >> 4)
                {
                    case 0x6: case 0x7: case 0x8: case 0x9: vol = v; break;
                    case 0xA: if (d > 0) Set(M.VibSpeed, d); vol = v; break;
                    case 0xB:
                        if (Differ(M.VibSpeed) || d == 0 && Differ(M.VibDepth)) { if (d > 0) Set(M.VibDepth, d); second = 0x4; arg2 = Now(M.VibSpeed) << 4 | Now(M.VibDepth); }
                        else { if (d > 0) Set(M.VibDepth, d); vol = v; }
                        break;
                    case 0xC: case 0xD: case 0xE: if (pan || cmd == 0x1B) vol = v; break;     // pan; but R looks at it
                    case 0xF:
                        if (d == 0 && Differ(M.Porta)) { second = 0x3; arg2 = Now(M.Porta); }
                        else { if (d > 0) Set(M.Porta, d * 16); vol = v; }
                        break;
                }
            }
            k.HasVol = vol >= 0; k.Vol = Math.Min(vol, 254);

            bool gone = false;
            switch (cmd)
            {
                case 0x0: break;
                case 0x1: a = Recall(M.Up, a); break;
                case 0x2: a = Recall(M.Down, a); break;
                case 0x3: a = Recall(M.Porta, a); break;
                case 0x4: a = Recall(M.VibSpeed, x) << 4 | Recall(M.VibDepth, y); break;
                case 0x5: case 0x6:
                    a = Recall(M.Vol, a);
                    if (second < 0 && (cmd == 5 ? Differ(M.Porta) : Differ(M.VibSpeed) || Differ(M.VibDepth)))
                    {
                        second = 0xA; arg2 = a; a = cmd == 5 ? Now(M.Porta) : Now(M.VibSpeed) << 4 | Now(M.VibDepth); cmd -= 2;     // the same in two commands
                    }
                    break;
                case 0x7: a = Recall(M.TremSpeed, x) << 4 | Recall(M.TremDepth, y); break;
                case 0x9: a = Recall(M.Offset, a); break;
                case 0xA: a = Recall(M.Vol, a); break;
                case 0xC: a = Math.Min(a, 64); break;
                case 0xE:
                    switch (x)
                    {
                        case 0x1: a = 0x10 | Recall(M.FineUp, y); break;
                        case 0x2: a = 0x20 | Recall(M.FineDown, y); break;
                        case 0x3: Set(M.Gliss, y > 0 ? 1 : 0); break;
                        case 0x4: Set(M.VibWave, y); break;
                        case 0x7: Set(M.TremWave, y); break;
                        case 0xA: a = 0xA0 | Recall(M.FineVolUp, y); break;
                        case 0xB: a = 0xB0 | Recall(M.FineVolDown, y); break;
                        case 0x5: case 0x9: case 0xC: case 0xD: break;
                        default: gone = true; break;                    // song-wide, or without effect in FastTracker 2
                    }
                    break;
                case 0xF: gone = a == 0 || c != pr.SpeedChannel; break;
                case 0x14: case 0x15: break;
                case 0x8: case 0x19: gone = !pan; break;
                case 0x1B: a = Recall(M.RetrigVol, x) << 4 | Recall(M.Retrig, y); break;
                case 0x1D: a = Recall(M.Tremor, a); break;
                case 0x21:
                    if (x == 1) a = 0x10 | Recall(M.ExtraUp, y);
                    else if (x == 2) a = 0x20 | Recall(M.ExtraDown, y);
                    else gone = true;
                    break;
                default: gone = true; break;
            }
            if (gone) cmd = a = 0;
            // Pattern columns stop at FE.  Where x wins over y the same slide has another spelling.
            if (a == 255)
            {
                a = cmd is 0x5 or 0x6 or 0xA or 0x19 ? 0xF0 : 254;
                if (cmd == 0x9) rep.Add("A sample offset of FF became FE, the highest a pattern can hold", at);
            }
            k.Cmd = cmd; k.Arg = a;
            if (second >= 0 && k.Cmd2 == 0) { k.Cmd2 = second; k.Arg2 = arg2 == 255 ? 0xF0 : arg2; }
            // Settings that last: tell a machine the channel has just moved to.
            if (k.Cmd2 == 0)
            {
                if (Differ(M.VibWave)) { k.Cmd2 = 0xE; k.Arg2 = 0x40 | Now(M.VibWave); }
                else if (Differ(M.TremWave)) { k.Cmd2 = 0xE; k.Arg2 = 0x70 | Now(M.TremWave); }
                else if (Differ(M.Gliss)) { k.Cmd2 = 0xE; k.Arg2 = 0x30 | Now(M.Gliss); }
            }
        }

        // ── Pan ──────────────────────────────────────────────────────────────
        // FastTracker's pan keeps the power the same.  ReBuzz's does too, but holds the louder side
        // at 1 (its Equal Power Panning setting, on by default), so the connection's Amp makes up for it.
        static (double l, double r) XmGains(double pan) => (Math.Sqrt(Math.Max(0, 1 - pan)), Math.Sqrt(Math.Max(0, 1 + pan)));
        static (int pan, double gain) XmConnection(double pan)
        {
            var (l, r) = XmGains(pan); double hi = Math.Max(l, r), quiet = Math.Min(l, r) / hi;
            int p = (int)Math.Round(16384 * 4 / Math.PI * Math.Asin(quiet / Math.Sqrt(2)));
            return (pan <= 0 ? p : 32768 - p, hi);
        }

        static Placement PlaceXm(Module m, FlatSong f, Options o, Report rep)
        {
            const int None = -1, Mid = 16, Most = 6;                // positions in steps of 1/16
            int ch = m.Channels; var p = new Placement(); var keys = new List<int[,]>();
            int Key(int pan) => (int)Math.Round((pan - 128) / 8.0, MidpointRounding.AwayFromZero) + Mid;
            var pan = Enumerable.Repeat(128, ch).ToArray(); var own = Enumerable.Repeat(128, ch).ToArray(); var ins = new int[ch]; var mem = new int[ch]; var shift = new double[ch];
            int Heard(int c) => Key((int)Math.Round(Math.Clamp(pan[c] + shift[c] * (128 - Math.Abs(pan[c] - 128)), 0, 255)));
            var now = Enumerable.Repeat(None, ch).ToArray(); var notes = new int[ch]; var weight = new SortedDictionary<int, double>(); var home = new Dictionary<(int, int), int>();
            var heard = new List<double[,]>(); if (o.Layout == Layout.Track) rep = new Report();      // nothing to approximate
            foreach (var s in f.Sections)
            {
                var w = new int[s.Rows.Count, ch]; keys.Add(w); var e = new double[s.Rows.Count, ch]; heard.Add(e);
                for (int r = 0; r < s.Rows.Count; r++)
                    for (int c = 0; c < ch; c++)
                    {
                        var pr = s.Rows[r]; var k = m.Patterns[s.Pattern][pr.Row, c]; int was = Heard(c), v = k.HasVol ? k.Vol : 0, ticks = pr.Speed - 1;
                        if (pr.Repeat) { k.Note = k.Ins = 0; if (v >> 4 == 0xC) v = 0; if (k.Cmd == 0x8) k.Cmd = 0; }
                        if (k.Ins > 0) ins[c] = k.Ins;
                        bool note = k.Note is > 0 and < 255 && ins[c] > 0, porta = XmPorta(k) && now[c] != None;
                        if (note && !porta && ins[c] <= m.Instruments.Count)
                        {
                            var x = m.Instruments[ins[c] - 1]; int q = x.Keymap[k.Note - 1]; own[c] = q < x.Samples.Count ? x.Samples[q].Pan : 128; shift[c] = x.PanShift;
                        }
                        if (k.Ins > 0) pan[c] = own[c];
                        if (v >> 4 == 0xC) pan[c] = (v & 15) << 4;
                        if (k.Cmd == 0x8) pan[c] = k.Arg;
                        if (note)
                        {
                            notes[c]++;
                            if (now[c] == None || k.Ins > 0 && !porta)
                            {
                                now[c] = Heard(c); weight[now[c]] = weight.GetValueOrDefault(now[c]) + 1; home[(c, now[c])] = home.GetValueOrDefault((c, now[c])) + 1;
                                was = now[c];
                            }
                        }
                        int slide = v >> 4 == 0xD ? -(v & 15) : v >> 4 == 0xE ? v & 15 : 0;
                        if (k.Cmd == 0x19) { if (k.Arg > 0) mem[c] = k.Arg; slide += mem[c] > 15 ? mem[c] >> 4 : -mem[c]; }
                        pan[c] = Math.Clamp(pan[c] + slide * ticks, 0, 255);
                        if (now[c] != None && Heard(c) != was) rep.Add("Panning while a note sounds takes effect at the channel's next note", $"pattern {s.Pattern} row {pr.Row} channel {c + 1}");
                        w[r, c] = now[c]; e[r, c] = Math.Clamp((pan[c] + shift[c] * (128 - Math.Abs(pan[c] - 128)) - 128) / 128, -1, 1);
                    }
            }
            if (o.Layout == Layout.Track) return Tracks(m, f, o, p, heard, notes);
            Backfill(keys, ch);

            if (o.Layout == Layout.Channel)
            {
                bool moves = false;
                for (int c = 0; c < ch; c++)
                {
                    var mine = home.Where(h => h.Key.Item1 == c).ToList(); moves |= mine.Count > 1;
                    m.Pan[c] = mine.Count == 0 ? 0 : (mine.MaxBy(h => h.Value).Key.Item2 - Mid) / 16.0;
                }
                if (moves) rep.Add("With --layout channel each channel stays at its most common pan position");
            }

            // Too many positions: join the two whose notes lose least by it, until few enough are left.
            var spots = weight.Select(x => (at: (double)x.Key, n: x.Value, from: new List<int> { x.Key })).ToList(); bool joined = spots.Count > Most;
            while (spots.Count > Most)
            {
                int i = Enumerable.Range(0, spots.Count - 1).MinBy(j => { var (u, v) = (spots[j], spots[j + 1]); return u.n * v.n / (u.n + v.n) * (u.at - v.at) * (u.at - v.at); });
                var (a, b) = (spots[i], spots[i + 1]); a.from.AddRange(b.from);
                spots[i] = ((a.at * a.n + b.at * b.n) / (a.n + b.n), a.n + b.n, a.from); spots.RemoveAt(i + 1);
            }
            if (joined && o.Layout == Layout.Pan) rep.Add($"Panning is rounded to {Most} positions, to keep the number of machines down");
            var to = new Dictionary<int, int>(); for (int i = 0; i < spots.Count; i++) foreach (int q in spots[i].from) to[q] = i;
            double PanOf(int i) { double z = (spots[i].at - Mid) / 16; return Math.Abs(z) < 0.04 ? 0 : z; }
            return Group(m, o, p, keys, notes, q => to[q], PanOf);
        }

        // ── Instruments ──────────────────────────────────────────────────────
        // The machine's own data, as ReBuzz saves it: 2, the length, then Pedal Tracker's state in XML.
        static string XmData(SortedDictionary<int, (Sample s, Instrument x)> what, bool pan)
        {
            var b = new StringBuilder("<?xml version=\"1.0\" encoding=\"utf-8\"?><TrackerState><Instruments>");
            foreach (var (w, (smp, x)) in what)
            {
                if (x == null || !pan && x.Envelope.Length == 0 && x.VibDepth == 0 && x.Fadeout == 0) continue;
                void El(string n, int v) => b.Append($"<{n}>{v}</{n}>");
                b.Append("<XmInstrument>"); El("Wave", w);
                b.Append("<Envelope>"); foreach (int v in x.Envelope) El("int", v); b.Append("</Envelope>");
                El("Sustain", x.Sustain); El("LoopStart", x.LoopStart); El("LoopEnd", x.LoopEnd); El("Fadeout", x.Fadeout);
                El("VibType", x.VibType); El("VibSweep", x.VibSweep); El("VibDepth", x.VibDepth); El("VibRate", x.VibRate);
                if (pan)
                {
                    El("Pan", smp.Pan);
                    b.Append("<PanEnvelope>"); foreach (int v in x.PanPoints) El("int", v); b.Append("</PanEnvelope>");
                    El("PanSustain", x.PanSustain); El("PanLoopStart", x.PanLoopStart); El("PanLoopEnd", x.PanLoopEnd);
                }
                b.Append("</XmInstrument>");
            }
            var s = Encoding.UTF8.GetBytes(b.Append("</Instruments></TrackerState>").ToString());
            return System.Convert.ToBase64String(new byte[] { 2 }.Concat(BitConverter.GetBytes(s.Length)).Concat(s).ToArray());
        }
    }
}
