// SPDX-License-Identifier: GPL-3.0-or-later
// Impulse Tracker cells for Pedal Tracker's Impulse Tracker mode.
//
// Commands stay as they are.  The volume column's effects become the second
// command.  An instrument gives every key a note and a sample, so each sample of
// an instrument gets a wave of its own, and the notes written are the ones that
// sound.  Envelopes, fade-outs, filters and sustain loops go into the machine.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace PedalReTracker
{
    public static partial class Converter
    {
        // Command letters
        const int IT_D = 4, IT_E = 5, IT_F = 6, IT_G = 7, IT_H = 8, IT_I = 9, IT_J = 10, IT_K = 11, IT_L = 12, IT_M = 13, IT_N = 14, IT_O = 15, IT_P = 16,
                  IT_Q = 17, IT_R = 18, IT_S = 19, IT_U = 21, IT_X = 24, IT_Y = 25, IT_Z = 26, IT_NOTE = 27;

        sealed class ItChannel
        {
            public int Ins, Key, Wave, OurWave, Smp, SlideMem, Macro;     // Key: as in the pattern, 1-120; Wave: sounding; OurWave: the machine's last wave number
            public bool Playing; public ItInstrument Inst;
            public double Vol = 64, Chan = 64, Pan, PanBack = -1, Left, Env = 1;
            public int NewNote, InsOf; public List<Ringing> Ringing = new();
            public int[] Real = new int[64], My = new int[64];      // memories, by letter; +32 for the second digit where the digits are apart
        }

        // A note that rings on under the ones after it.  Times are in ticks.
        sealed class Ringing
        {
            public ItInstrument Inst; public int Ins, Key, Wave; public double Vol, Side, Left, Fade = 1; bool _fading, _off;
            public void LetGo(bool fade)
            {
                if (!fade && !_off) { _off = true; Left = Math.Min(Left, Inst.Volume.Time(true)); }
                if (fade || !Inst.Volume.On || Inst.Volume.LoopEnd >= 0) _fading = true;
            }
            public void Row(int ticks) { Left -= ticks; if (_fading) Fade -= ticks * Inst.Fadeout / 1024.0; }
            public double Level => Left > 0 && Fade > 0 ? Vol * Fade : 0;
        }

        static readonly int[] ItPortaTable = { 0, 1, 4, 8, 16, 32, 64, 96, 128, 255 };
        static bool ItPorta(in Cell k) => k.Cmd is IT_G or IT_L || k.HasVol && k.Vol is >= 193 and <= 202;

        static List<Cell[,]> PrepareIt(Module m, FlatSong f, Options o, Report rep, out SortedSet<int> used, out Placement place)
        {
            int ch = m.Channels, count = m.UseInstruments ? m.ItInstruments.Count : m.Samples.Count;
            double sep = Math.Clamp(o.Separation, 0, 100) / 100.0, peak = 0; bool native = sep == 1;
            var res = new List<Cell[,]>(); var st = Enumerable.Range(0, ch).Select(c => new ItChannel { Pan = 128 + 128 * m.Pan[c], Chan = m.ChannelVolume[c] }).ToArray();
            var at = new List<double[,]>(); var notes = new int[ch];

            // ── Waves ────────────────────────────────────────────────────────
            var mentioned = new HashSet<int>();
            foreach (var s in f.Sections) foreach (var r in s.Rows) for (int c = 0; c < ch; c++) mentioned.Add(m.Patterns[s.Pattern][r.Row, c].Ins);
            var free = new Queue<int>(Enumerable.Range(count + 1, Math.Max(0, 200 - count)).Concat(Enumerable.Range(1, Math.Min(200, count)).Where(i => !mentioned.Contains(i))));
            var wave = new Dictionary<(int, int, int), int>(); var keys = new Dictionary<(int, int, int), List<int>>(); var own = new HashSet<int>(); var what = new SortedDictionary<int, (Sample s, ItInstrument x, int ins)>(); int randoms = 0;
            int WaveOf(int ins, int smp, int key, string where)
            {
                // Where notes ring on until the same key comes again, two keys that play one note need waves of their own to tell them apart.
                int twin = 0;
                if (m.UseInstruments && m.ItInstruments[ins - 1].DupCheck == 1)
                {
                    var id = (ins, smp, m.ItInstruments[ins - 1].Notes[key - 1]);
                    if (!keys.TryGetValue(id, out var l)) keys[id] = l = new();
                    if (!l.Contains(key)) l.Add(key); twin = l.IndexOf(key);
                }
                if (wave.TryGetValue((ins, smp, twin), out int w)) return w;
                if (ins <= 200 && own.Add(ins)) w = ins;
                else if (free.Count > 0) w = free.Dequeue();
                else { rep.Add("The song uses more samples than ReBuzz has waves; some notes play another sample of their instrument", where); return Math.Min(ins, 200); }
                var x = m.UseInstruments ? m.ItInstruments[ins - 1] : null;
                if (x != null && (x.RandomVolume > 0 || x.RandomPan > 0)) randoms++;
                what[w] = (m.Samples[smp - 1], x, ins); return wave[(ins, smp, twin)] = w;
            }
            // What a key plays: the note that sounds and the sample; sample 0 = nothing there.
            (int note, int smp) Map(int ins, int key)
            {
                if (!m.UseInstruments) return (key, ins >= 1 && ins <= m.Samples.Count ? ins : 0);
                if (ins < 1 || ins > m.ItInstruments.Count) return (key, 0);
                var x = m.ItInstruments[ins - 1]; int s = x.Samples[key - 1]; return (x.Notes[key - 1] + 1, s <= m.Samples.Count ? s : 0);
            }

            bool pans = false;
            for (int pass = 0; pass < 2; pass++)            // the first pass only finds out which channels pan
            {
                if (pass == 1) { res.Clear(); at.Clear(); Array.Clear(notes); st = Enumerable.Range(0, ch).Select(c => new ItChannel { Pan = 128 + 128 * m.Pan[c], Chan = m.ChannelVolume[c] }).ToArray(); }
                var moved = pass == 0 ? new bool[ch] : _moved;
                for (int si = 0; si < f.Sections.Count; si++)
                {
                    var s = f.Sections[si]; var a = new Cell[s.Rows.Count, ch]; res.Add(a); var here = new double[s.Rows.Count, ch]; at.Add(here);
                    for (int r = 0; r < s.Rows.Count; r++)
                    {
                        var pr = s.Rows[r]; double left = 0, right = 0, ringL = 0, ringR = 0;
                        for (int c = 0; c < ch; c++)
                        {
                            if (m.Off[c]) continue;
                            var k = m.Patterns[s.Pattern][pr.Row, c]; var t = st[c]; string where = $"pattern {s.Pattern} row {pr.Row} channel {c + 1}";
                            double before = t.Left > 0 ? t.Vol * t.Env : 0, start = t.Pan; bool setPan = false;
                            var z = ItNote(ref k, t, pr, where);
                            if (z > 0) notes[c]++;
                            ItCommand(ref k, t, m, pr, c, native, where, rep, ref setPan);
                            if (si == 0 && r == 0 && m.ChannelVolume[c] < 64)
                            {
                                if (k.Cmd2 == 0) { k.Cmd2 = IT_M; k.Arg2 = m.ChannelVolume[c]; } else rep.Add("A channel's starting volume didn't fit in the first row", where);
                            }
                            moved[c] |= t.Pan != start || setPan;
                            // Said again at the start of every section, so that playing from the middle works.
                            if (r == 0 && moved[c] && !setPan && k.Cmd is not (IT_X or IT_P)) { setPan = true; k.Pan = start; }
                            if (!native && t.Pan != start) { setPan = true; k.Pan = t.Pan; }
                            k.HasPan = setPan; k.Pan = (Math.Clamp(k.Pan, 0, 256) / 128 - 1) * sep;
                            a[r, c] = k; here[r, c] = t.Pan / 128 - 1;

                            double v = Math.Max(before, t.Left > 0 ? t.Vol * t.Env : 0) / 64 * t.Chan / 64; t.Left -= pr.Speed * 2.5 / pr.Tempo;
                            if (t.Wave > 0) v *= Top(what[t.Wave].s) * ItLevel(what[t.Wave].s, what[t.Wave].x) / 8192.0;
                            double x = Math.Max(Math.Abs(start / 128 - 1), Math.Abs(t.Pan / 128 - 1)) * sep; bool l = start + t.Pan < 256;
                            foreach (var q in t.Ringing) { double y = Math.Clamp(q.Side * sep, -1, 1); ringL += Math.Pow(q.Level * (1 - y), 2); ringR += Math.Pow(q.Level * (1 + y), 2); q.Row(pr.Speed); }
                            t.Ringing.RemoveAll(q => q.Level <= 0);
                            left += v * (l ? 1 + x : start + t.Pan == 256 ? 1 : 1 - x); right += v * (l ? 1 - x : start + t.Pan == 256 ? 1 : 1 + x);
                        }
                        peak = Math.Max(peak, Math.Max(left + Math.Sqrt(ringL), right + Math.Sqrt(ringR)) * pr.Global / 64);       // notes ringing on don't peak together
                    }
                }
                _moved = moved; pans |= moved.Any(q => q);
            }
            if (randoms > 0) rep.Add("Random volume and pan of instruments are left out");

            place = Tracks(m, f, o, new Placement(), at, notes); place.Peak = Math.Max(peak, 0.25);
            used = new SortedSet<int>(what.Keys);
            m.Samples = Enumerable.Range(1, used.Count > 0 ? used.Max : 0).Select(i => what.TryGetValue(i, out var x) ? x.s : new Sample()).ToList();
            place.Data = ItData(what);
            return res;

            // Note, instrument number and volume.  Returns the wave that starts, or 0.
            int ItNote(ref Cell k, ItChannel t, PlayedRow pr, string where)
            {
                if (pr.Repeat) { k.Note = k.Ins = 0; if (k.HasVol && k.Vol <= 64) k.HasVol = false; }
                int note = k.Note, ins = k.Ins; bool isNote = note is > 0 and <= 120; k.Ins = 0;
                if (ins > count) { if (!m.UseInstruments) { k.Note = note = ItReader.Cut; t.Playing = false; t.Ins = 0; } ins = 0; if (isNote) { k = default; return 0; } }
                bool changed = ins > 0 && ins != t.Ins; int was = t.Ins; if (ins > 0) t.Ins = ins;
                if (isNote && t.Ins == 0) { k.Note = 0; rep.Add("Notes with no instrument chosen yet were left out", where); return 0; }
                if (note == ItReader.Cut) { t.Playing = false; t.Left = 0; if (ins > 0 && t.Key > 0 && Map(t.Ins, t.Key).smp > 0) Volume(ref k, t, m.Samples[Map(t.Ins, t.Key).smp - 1]); return 0; }

                if (!isNote && ins > 0 && note == 0 && changed && t.Playing && t.Key > 0 && !ItPorta(k)) { note = t.Key; isNote = true; }      // another instrument: the note starts again on it
                if (isNote)
                {
                    var (pn, smp) = Map(t.Ins, note);
                    if (smp == 0) { k = default; return 0; }        // nothing on that key: the whole cell is ignored
                    int w = WaveOf(t.Ins, smp, note, where);
                    if (ItPorta(k) && t.Playing && t.Left > 0)
                    {
                        // The sample stays.  Its note is moved so that the pitch comes out right for samples tuned differently.
                        t.Key = note; k.Note = pn;
                        if (ins > 0)
                        {
                            // Another sample takes over at the same pitch, but not with Compatible Gxx: only its volume counts.
                            if (w == t.OurWave) k.Ins = w;
                            else if (m.CompatG) { if (!k.HasVol || k.Vol > 64) Volume(ref k, t, what[w].s); }
                            else { k.Ins = t.Wave = t.OurWave = w; t.Smp = smp; t.Inst = what[w].x; t.Left = Length(what[w].s, pn); }
                            t.Vol = what[w].s.Volume;
                        }
                        return 0;
                    }
                    RingOn(t, note, w, pr.Tempo / 2.5);
                    t.Key = note; k.Note = pn; t.Smp = smp;
                    if (ins > 0) { k.Ins = w; t.Vol = what[w].s.Volume; }
                    else if (t.OurWave != w) { k.Ins = w; if (!k.HasVol || k.Vol > 64) { k.VolSet = true; k.VolTo = (int)Math.Round(t.Vol); } }      // a wave number resets the volume
                    t.Wave = t.OurWave = w; t.Playing = true; t.Inst = what[w].x; t.NewNote = t.Inst?.NewNote ?? 0; t.InsOf = t.Ins;
                    var sm = what[w].s; t.Left = Length(sm, pn);
                    t.Env = t.Inst != null && t.Inst.Volume.On ? t.Inst.Volume.Points.Where((_, i) => i % 2 == 1).Max() / 64.0 : 1;
                    // A pan of the sample or instrument holds for this note; the next one starts from the channel's own again.
                    double pan = t.PanBack >= 0 ? t.PanBack : t.Pan, old = t.Pan; t.PanBack = -1; t.Pan = pan;
                    if (sm.DefPan >= 0) { t.PanBack = pan; t.Pan = sm.DefPan * 4; } else if (t.Inst != null && t.Inst.DefPan >= 0) { t.PanBack = pan; t.Pan = t.Inst.DefPan * 4; }
                    if (t.Inst != null && t.Inst.PanSep != 0) { t.PanBack = pan; t.Pan = Math.Clamp(t.Pan + (note - 1 - t.Inst.PanCentre) * t.Inst.PanSep / 2.0, 0, 256); }
                    if (t.Pan != old || t.PanBack >= 0) k.PanSet = true;
                    return w;
                }
                if (ins > 0 && t.Key > 0)
                {
                    if (note == 255 && changed && m.OldEffects) k.Note = note = 0;      // the note goes on
                    var (_, smp) = Map(t.Ins, t.Key);
                    if (smp > 0)
                    {
                        int w = WaveOf(t.Ins, smp, t.Key, where);
                        if (w == t.OurWave) k.Ins = w; else if (!k.HasVol || k.Vol > 64) Volume(ref k, t, what[w].s);
                        t.Vol = what[w].s.Volume;
                    }
                }
                if (note == 255 && (t.Inst == null || !t.Inst.Volume.On || t.Inst.Volume.LoopEnd >= 0) && t.Inst?.Fadeout > 0 || note == ItReader.Fade && t.Inst?.Fadeout > 0)
                    t.Left = Math.Min(t.Left, 1024.0 / t.Inst.Fadeout * 0.02 * 2);
                return 0;
            }
            // The machine lets notes ring on by itself; here it only matters how loud they can get.
            void RingOn(ItChannel t, int key, int w, double ticks)
            {
                bool Same(ItInstrument x, int ins, int k0, int w0) => x != null && ins == t.Ins && x.DupCheck switch { 1 => k0 == key, 2 => w0 == w, 3 => true, _ => false };
                foreach (var q in t.Ringing.ToArray())
                    if (Same(q.Inst, q.Ins, q.Key, q.Wave)) { if (q.Inst.DupAction == 0) t.Ringing.Remove(q); else q.LetGo(q.Inst.DupAction == 2); }
                if (!t.Playing || t.Left <= 0 || t.Inst == null || t.NewNote == 0 || t.Vol <= 0) return;
                bool dup = Same(t.Inst, t.InsOf, t.Key, t.Wave);
                if (dup && t.Inst.DupAction == 0) return;
                var n = new Ringing { Inst = t.Inst, Ins = t.InsOf, Key = t.Key, Wave = t.Wave, Side = t.Pan / 128 - 1, Left = Math.Min(t.Left * ticks, t.Inst.Volume.Time(false)), Vol = t.Vol / 64 * t.Env * t.Chan / 64 * Top(what[t.Wave].s) * ItLevel(what[t.Wave].s, t.Inst) / 8192.0 };
                if (dup) n.LetGo(t.Inst.DupAction == 2);
                if (t.NewNote >= 2) n.LetGo(t.NewNote == 3);
                t.Ringing.Add(n);
            }
            static double Length(Sample s, int note) => s.Data.Length == 0 ? 0 : s.LoopLength > 0 || s.SusEnd > 0 ? 1e9 : s.Data.Length / Math.Max(1, s.Rate * Math.Pow(2, (note - 61) / 12.0));
            static void Volume(ref Cell k, ItChannel t, Sample s) { k.VolSet = true; k.VolTo = s.Volume; }
        }
        [ThreadStatic] static bool[] _moved;

        static int ItLevel(Sample s, ItInstrument x) => s.GlobalVolume * (x?.GlobalVolume ?? 128);

        static void ItCommand(ref Cell k, ItChannel t, Module m, PlayedRow pr, int c, bool native, string at, Report rep, ref bool setPan)
        {
            int cmd = k.Cmd, a = k.Arg, x = a >> 4, y = a & 15, ticks = pr.Speed - 1, note = k.Note; bool gone = false;
            // A command with argument 0 uses the last one.  Only where the machine remembers another is it written out.
            int Recall(int i, int v)
            {
                if (v > 0) { t.Real[i] = t.My[i] = v; Share(i, v); return v; }
                if (t.My[i] == t.Real[i]) return 0;
                Share(i, t.Real[i], true); return t.My[i] = t.Real[i];
            }
            void Share(int i, int v, bool mine = false)     // without Compatible Gxx, E F and G share theirs
            {
                if (m.CompatG || i is not (IT_E or IT_G)) return;
                int j = i == IT_E ? IT_G : IT_E; t.My[j] = v; if (!mine) t.Real[j] = v;
            }
            if (k.PanSet) { setPan = true; k.Pan = t.Pan; }
            int volume = -1; if (k.HasVol && k.Vol <= 64) volume = k.Vol; else if (k.VolSet) volume = k.VolTo;
            if (volume >= 0) t.Vol = volume;
            int raw = k.HasVol && k.Vol > 64 ? k.Vol : 0; k.HasVol = volume >= 0; k.Vol = Math.Max(0, volume);

            // Slides in the volume column come before the command, which matters because they share memories.
            int cmd2 = 0, arg2 = 0;
            if (raw is >= 105 and <= 124) { cmd2 = raw < 115 ? IT_E : IT_F; arg2 = Recall(IT_E, (raw - 105) % 10 * 4); }
            else if (raw is >= 193 and <= 202) { cmd2 = IT_G; arg2 = Math.Min(254, Recall(IT_G, ItPortaTable[raw - 193])); }

            switch (cmd)
            {
                case 0: a = 0; break;
                case 0x01: gone = a == 0 || c != pr.SpeedChannel; break;
                case 0x02: case 0x03: case 0x14: case 0x16: case 0x17: gone = true; break;
                case IT_D: case IT_K: case IT_L: { int v = a > 0 ? a : t.Real[IT_D]; Slide(ref t.Vol, v); a = Recall(IT_D, a); break; }
                case IT_E: case IT_F: a = Recall(IT_E, a); break;
                case IT_G: a = Recall(IT_G, a); break;
                case IT_H: case IT_U: a = Recall(IT_H, x) << 4 | Recall(IT_H + 32, y); break;      // U's depth is a quarter of H's; close enough for a memory
                case IT_R: a = Recall(IT_R, x) << 4 | Recall(IT_R + 32, y); break;
                case IT_Y: a = Recall(IT_Y, x) << 4 | Recall(IT_Y + 32, y); break;
                case IT_I: case IT_J: case IT_O: case IT_Q: a = Recall(cmd, a); break;
                case IT_M: gone = a > 64; if (!gone) t.Chan = a; break;
                case IT_N: { int v = a > 0 ? a : t.Real[IT_N]; Slide(ref t.Chan, v); a = Recall(IT_N, a); break; }
                case IT_P:
                {
                    t.PanBack = -1;
                    int v = a > 0 ? a : t.Real[IT_P]; int p = v >> 4, q = v & 15; a = Recall(IT_P, a);
                    double d = q == 15 && p > 0 ? -p : p == 15 && q > 0 ? q : p == 0 || q == 0 ? (q - p) * ticks : 0;
                    t.Pan = Math.Clamp(t.Pan + 4 * d, 0, 256); gone = !native; break;
                }
                case IT_X: t.PanBack = -1; t.Pan = a == 255 ? 256 : a; if (a == 255) { gone = true; setPan = true; k.Pan = 256; } gone |= !native; break;
                case IT_Z:
                {
                    int z = a >= 0x80 ? m.FixedMacro[a - 0x80] : m.Macro[t.Macro] switch { 1 => a, 2 => 1000 + a, _ => -1 };
                    if (z < 0) { gone = true; rep.Add("Zxx macros that do other things than set the filter are left out", at); }
                    else a = z < 1000 ? z : 0x80 + Math.Min(15, (z - 1000 + 4) / 8);        // resonance has 16 steps here
                    break;
                }
                case IT_S:
                    if (a == 0) { a = t.Real[IT_S]; x = a >> 4; y = a & 15; } else t.Real[IT_S] = a;
                    switch (x)
                    {
                        case 0x1: case 0x3: case 0x4: case 0x5: case 0xA: case 0xC: case 0xD: break;
                        case 0x7:
                            gone = y > 12 || y < 7 && !m.UseInstruments;
                            if (gone) break;
                            if (y == 0) t.Ringing.Clear(); else if (y < 3) foreach (var q in t.Ringing) q.LetGo(y == 2); else if (y < 7) t.NewNote = y - 3;
                            break;
                        case 0x8: t.PanBack = -1; t.Pan = y * 17; gone = !native; break;
                        case 0x9: gone = true; if (y == 1) { t.PanBack = -1; t.Pan = 128; setPan = true; k.Pan = 128; rep.Add("Surround (S91) plays in the centre", at); } break;
                        case 0xF: gone = true; t.Macro = y; break;
                        default: gone = true; break;
                    }
                    if (!gone) { if (a == t.My[IT_S] && k.Arg == 0) a = 0; else t.My[IT_S] = a; }
                    break;
                default: gone = true; break;
            }
            void Slide(ref double v, int arg)
            {
                int p = arg >> 4, q = arg & 15;
                v = Math.Clamp(v + (q == 15 && p > 0 ? p : p == 15 && q > 0 ? -q : p == 0 || q == 0 ? (p - q) * ticks : 0), 0, 64);
            }
            if (gone) cmd = a = 0;
            if (a == 255)
            {
                a = cmd is IT_D or IT_K or IT_L or IT_N ? 0xEF : 254;       // a fine slide by 15: 14 is the nearest
                if (cmd == IT_O) rep.Add("A sample offset of FF became FE, the highest a pattern can hold", at);
            }
            k.Cmd = cmd; k.Arg = a;

            // ── The volume column's effects ──────────────────────────────────
            if (pr.Repeat && raw is >= 65 and <= 84) { }        // the fine ones slide once, however often SEx repeats the row
            else if (raw is >= 65 and <= 104)
            {
                int v = (raw - 65) % 10; if (v > 0) t.SlideMem = v; else v = t.SlideMem;     // these four have a memory of their own
                if (v > 0)
                {
                    cmd2 = IT_D; arg2 = raw < 75 ? v << 4 | 15 : raw < 85 ? 0xF0 | v : raw < 95 ? v << 4 : v;
                    t.My[IT_D] = arg2; Slide(ref t.Vol, arg2);
                }
            }
            else if (raw is >= 128 and <= 192) { t.PanBack = -1; t.Pan = (raw - 128) * 4; setPan = true; k.Pan = t.Pan; }
            else if (raw is >= 203 and <= 212) { cmd2 = IT_H; arg2 = Recall(IT_H + 32, raw - 203); }

            if (cmd2 is (IT_E or IT_F or IT_G) && k.Cmd is (IT_E or IT_F or IT_G or IT_L)) (k.Cmd, k.Arg, cmd2, arg2) = (cmd2, arg2, k.Cmd, k.Arg);

            // The notes ReBuzz doesn't have.
            if (note is ItReader.Cut or ItReader.Fade)
            {
                k.Note = 0; int n = note == ItReader.Cut ? 0 : 1;
                if (k.Cmd == 0) { k.Cmd = IT_NOTE; k.Arg = n; }
                else
                {
                    if (cmd2 > 0) rep.Add("A volume column effect was left out beside a note cut or fade", at);
                    cmd2 = IT_NOTE; arg2 = n;
                }
            }
            k.Cmd2 = cmd2; k.Arg2 = arg2;
        }

        // ── Instruments ──────────────────────────────────────────────────────
        static string ItData(SortedDictionary<int, (Sample s, ItInstrument x, int ins)> what)
        {
            var b = new StringBuilder("<?xml version=\"1.0\" encoding=\"utf-8\"?><TrackerState><Instruments>");
            foreach (var (w, (s, i, ins)) in what)
            {
                var x = i ?? new ItInstrument();
                void El(string n, int v) => b.Append($"<{n}>{v}</{n}>");
                void Env(string n, ItEnvelope e, string pre)
                {
                    b.Append($"<{n}>"); foreach (int v in e.Points) El("int", v); b.Append($"</{n}>");
                    El(pre + "Sustain", e.SusStart); El(pre + "SustainEnd", e.SusEnd); El(pre + "LoopStart", e.LoopStart); El(pre + "LoopEnd", e.LoopEnd);
                }
                b.Append("<XmInstrument>"); El("Wave", w); El("It", 1); El("Group", ins); El("Level", ItLevel(s, i));
                Env("Envelope", x.Volume, ""); Env("PanEnvelope", x.Pan, "Pan"); Env("PitchEnvelope", x.Pitch, "Pitch");
                El("PitchIsFilter", x.PitchIsFilter ? 1 : 0); El("VolCarry", x.Volume.Carry ? 1 : 0); El("PanCarry", x.Pan.Carry ? 1 : 0); El("PitchCarry", x.Pitch.Carry ? 1 : 0);
                El("NewNote", x.NewNote); El("DupCheck", x.DupCheck); El("DupAction", Math.Min(2, x.DupAction)); El("Fadeout", x.Fadeout); El("Cutoff", x.Cutoff); El("Resonance", x.Resonance);
                El("VibType", s.VibType); El("VibSweep", s.VibSweep); El("VibDepth", s.VibDepth); El("VibRate", s.VibRate);
                if (s.SusEnd > s.SusStart) { El("WaveSusStart", s.SusStart); El("WaveSusEnd", s.SusEnd); El("WaveSusPing", s.SusPing ? 1 : 0); }
                b.Append("</XmInstrument>");
            }
            var d = Encoding.UTF8.GetBytes(b.Append("</Instruments></TrackerState>").ToString());
            return System.Convert.ToBase64String(new byte[] { 2 }.Concat(BitConverter.GetBytes(d.Length)).Concat(d).ToArray());
        }
    }
}
