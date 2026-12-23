// SPDX-License-Identifier: GPL-3.0-or-later
// OctaMED cells for Pedal Tracker's OctaMED mode.
//
// Commands stay as they are.  A second command page becomes the second command.
// A sample only has three octaves on the Amiga, and higher notes are played an
// octave or more lower: the notes written are the ones that sound.  Synth sounds
// and the hold and decay of instruments go into the machine.
//
// A held note goes on while the row below has an instrument number without a
// note, or a portamento.  The machine can't see that row, so command 38 tells it.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace PedalReTracker
{
    public static partial class Converter
    {
        sealed class MedChannel
        {
            public int Ins, Wave, Index; public double Vol, Hold = -1, Left; public bool Kept;     // Hold: ticks until the note is let go, -1 = never
            public int InitHold, Last;       // Last: the last instrument number, whatever became of it
        }

        // Octave instruments, by their number of octaves: what each octave of notes plays (0 = the highest recording), and where that octave starts.
        static readonly int[][] OctaveSample = { new[] { 1, 1, 0, 0, 0, 0 }, new[] { 2, 2, 1, 1, 0, 0 }, new[] { 3, 3, 2, 2, 1, 0 }, new[] { 4, 3, 2, 1, 1, 0 }, new[] { 5, 4, 3, 2, 1, 0 }, new[] { 6, 5, 4, 3, 2, 1 } };
        static readonly int[][] OctaveStart = { new[] { 0, 12, 12, 24, 24, 24 }, new[] { 0, 12, 12, 24, 24, 24 }, new[] { 0, 12, 12, 24, 24, 24 }, new[] { 12, 12, 12, 12, 24, 24 }, new[] { 12, 12, 12, 12, 12, 12 }, new[] { 12, 12, 12, 12, 12, 12 } };

        // What a note plays.  sounds: semitones above the period 856; written: the same, as it goes into the pattern.
        static (int sample, int sounds, int written) MedNote(Module m, MedInstrument z, int note)
        {
            if (note == 1 && z.DefaultNote > 0) note = z.DefaultNote;       // Soundstudio: C-1 stands for the instrument's own note
            int i = note - 1 + z.Transpose, wrapped;
            switch (z.Type)
            {
                case MedType.Octaves:
                    if (i < 0) i = (i % 12 + 12) % 12;
                    while (i > 62) i -= 12;
                    int n = z.Samples.Count - 2, o = Math.Min(i / 12, 5), at = i % 12 + OctaveStart[n][o];
                    return (OctaveSample[n][o], at, at);
                case MedType.Synth: wrapped = i - 24; while (wrapped > 35) wrapped -= 12; return (0, wrapped, note - 1 + wrapped - (i - 24));
                case MedType.Hybrid when m.MmdVersion > 2: return (0, i - 24, note - 1);
            }
            int low = m.MmdVersion > 2 || z.Type == MedType.ExtSample ? 24 : 0;
            wrapped = i; while (wrapped < 0) wrapped += 12;
            wrapped -= low; while (wrapped > (m.Mixed ? 47 : 35)) wrapped -= 12;
            return (0, wrapped, note - 1 + wrapped - (i - low));
        }

        static List<Cell[,]> PrepareMed(Module m, FlatSong f, Options o, Report rep, out SortedSet<int> used, out Placement place, out bool ledOn)
        {
            int ch = m.Channels, count = m.MedInstruments.Count; double sep = Math.Clamp(o.Separation, 0, 100) / 100.0, peak = 0;
            var res = new List<Cell[,]>(); var st = Enumerable.Range(0, ch).Select(_ => new MedChannel()).ToArray(); var notes = new int[ch]; var at = new List<double[,]>(); var pan = (double[])m.Pan.Clone();
            bool pans = false, filter = false; int led = 0; var volumes = new Dictionary<int, int>();       // instrument volumes changed by 0C80 and up
            // The line that follows each one.
            var follows = new Dictionary<PlayedRow, (int pattern, int row, bool repeat)>(); PlayedRow prev = null; foreach (var q in f.Sections) foreach (var y in q.Rows) { if (prev != null) follows[prev] = (q.Pattern, y.Row, y.Repeat); prev = y; }
            if (f.Loops) { var q = f.Sections.Last(x => x.Start <= f.LoopStart); var y = q.Rows[f.LoopStart - q.Start]; follows[prev] = (q.Pattern, y.Row, y.Repeat); }

            // ── Waves ────────────────────────────────────────────────────────
            var free = new Queue<int>(Enumerable.Range(count + 1, 200 - count)); var wave = new Dictionary<(int, int), int>(); var what = new SortedDictionary<int, (Sample s, MedInstrument z)>(); var silent = new MedInstrument();
            int WaveOf(int ins, int sample, int root)
            {
                if (wave.TryGetValue((ins, sample), out int w)) return w;
                var z = ins <= count ? m.MedInstruments[ins - 1] : silent; var s = sample < z.Samples.Count ? z.Samples[sample] : new Sample();
                w = sample == 0 || free.Count == 0 ? ins : free.Dequeue(); if (sample > 0 && !what.ContainsKey(ins) && !wave.ContainsKey((ins, 0))) w = ins;
                s.AmigaRoot = BuzzNote(root + 1); what[w] = (s, z); return wave[(ins, sample)] = w;
            }

            for (int si = 0; si < f.Sections.Count; si++)
            {
                var s = f.Sections[si]; var pat = m.Patterns[s.Pattern]; var a = new Cell[s.Rows.Count, ch]; res.Add(a); var here = new double[s.Rows.Count, ch]; at.Add(here);
                for (int r = 0; r < s.Rows.Count; r++)
                {
                    var pr = s.Rows[r]; double left = 0, right = 0; var changed = new List<(int ins, int volume)>();
                    for (int c = 0; c < ch; c++)
                    {
                        var k = pat[pr.Row, c]; var t = st[c]; string where = $"block {s.Pattern} line {pr.Row} track {c + 1}";
                        var cmds = Flattener.MedCommands(m, s.Pattern, pr.Row, c).ToList(); k.Cmd = k.Arg = 0; var keep = new List<(int cmd, int arg)>();
                        if (pr.Repeat) k.Note = k.Ins = 0;
                        if (k.Ins > 0) t.Last = k.Ins;
                        double before = t.Left > 0 ? t.Vol : 0;

                        if (k.Ins > count || k.Ins > 0 && m.MedInstruments[k.Ins - 1].Type == MedType.Empty && k.Note is 0 or 255) k.Ins = 0;
                        if (k.Ins > 0 && m.MedInstruments[k.Ins - 1].Type == MedType.Midi) { rep.Add("Notes for MIDI instruments are left out", where); k.Ins = 0; if (k.Note != 255) k.Note = 0; }
                        if (k.Note is > 0 and < 255 && k.Ins == 0 && t.Ins == 0) { k.Note = 0; rep.Add("Notes with no instrument chosen yet were left out", where); }
                        bool note = k.Note is > 0 and < 255, had = pat[pr.Row, c].Note is > 0 and < 255, porta = cmds.Any(x => x.cmd is 0x03) || note && cmds.Any(x => x is (0x0F, 0xFD));
                        int ins = k.Ins > 0 ? k.Ins : t.Ins; var z = ins > 0 ? m.MedInstruments[ins - 1] : null;

                        // ── Commands ─────────────────────────────────────────
                        foreach (var (cmd, arg0) in cmds)
                        {
                            int arg = arg0;
                            void Keep() => keep.Add((cmd, arg));
                            void Lost(string why) => rep.Add(why, where);
                            // A repeated line runs its commands again, but not those that belong to the note.
                            if (pr.Repeat)
                            {
                                if (cmd == 0x0F && arg == 0xF2 && had) keep.Add((0x1F, 0x30)); else if (cmd == 0x1F && had && arg > 0) Keep();
                                if (!(cmd is <= 0x07 or 0x0A or 0x0D or >= 0x11 and <= 0x14 or 0x18 or 0x1A or 0x1B || cmd == 0x0F && arg is 0xF1 or 0xF3)) continue;
                            }
                            switch (cmd)
                            {
                                case 0x01: case 0x02: case 0x0A: case 0x0D: case 0x11: case 0x12: case 0x13: case 0x1A: case 0x1B: if (arg > 0) Keep(); break;
                                case 0x00: case 0x03: case 0x04: case 0x05: case 0x06: case 0x07: case 0x0C: case 0x14: case 0x18: case 0x19: Keep(); break;
                                case 0x119: break;
                                case 0x129:         // a part of the sample, in 256ths
                                    if (note && z != null && z.Samples.Count == 1) { long off = z.Samples[0].Data.Length * (long)arg / 256; keep.Add((0x19, (int)Math.Min(255, Math.Round(off / 256.0)))); if (off % 256 != 0) Lost("Sample offsets given as a part of the sample (29) are rounded to 256 frames"); }
                                    break;
                                case 0x15:          // takes the place of the instrument's finetune; Pedal Tracker's adds to it
                                    if ((sbyte)arg is >= -8 and <= 7 && z != null && z.Samples.Count > 0) { arg = ((sbyte)arg - (int)z.Samples[0].Finetune) & 0xFF; if (arg == 0xFF) arg = 0x7F; Keep(); }      // 7F: another way to write FF
                                    break;
                                case 0x08: if (note && k.Ins > 0) { Keep(); if (arg == 0xFF) Lost("Hold and decay 08FF became 08FE"); } break;
                                case 0x09: if (c == pr.SpeedChannel && !keep.Any(x => x.cmd == 0x09)) { arg = pr.Speed; Keep(); } break;
                                case 0x0E: if (z != null && z.Synth) Keep(); break;
                                case 0x0F:
                                    if (arg is 0xF1 or 0xF2 or 0xF3 or 0xFD) Keep();
                                    else if (arg is 0xF4 or 0xF5) { if (note && pr.Speed / 3 > 0) keep.Add((0x1F, Math.Min(15, pr.Speed / 3 * (arg - 0xF3)) << 4)); }      // a third of the line late, or two
                                    else if (arg == 0xFF) { if (!note) k.Note = 255; }
                                    else if (arg is 0xF8 or 0xF9) filter = arg == 0xF9;
                                    break;
                                case 0x1F: if (note && arg > 0) Keep(); break;
                                case 0x2E: if (Math.Abs((int)(sbyte)arg) <= 16) { pan[c] = (sbyte)arg / 16.0; k.HasPan = pans = true; } break;
                                case 0x20: Lost("Reversed samples and relative sample offsets (20) are not supported by Pedal Tracker"); break;
                                case 0x0B: case 0x10: case 0x16: case 0x1C: case 0x1D: case 0x1E: break;
                                default: Lost("Commands of OctaMED Soundstudio's mixer (21 and up) are left out"); break;
                            }
                        }

                        // ── The note ─────────────────────────────────────────
                        if (note)
                        {
                            if (!porta) notes[c]++;
                            var (smp, sounds, written) = MedNote(m, z, k.Note);
                            // OctaMED slides an octave instrument on the recording that plays, by the plain table of periods.
                            bool slide = porta && z.Type == MedType.Octaves && t.Ins == ins && t.Wave > 0;
                            if (slide) { sounds = written = k.Note - 1 + z.Transpose; while (sounds > 35) sounds -= 12; if (sounds < 0) sounds = 0; written = sounds; }
                            // The wave's root is the written note that plays the period 428, an octave above the period 856.
                            int root = 24 + written - sounds, low = 0; while (root < 0) { root += 12; low += 12; } while (root > 108) { root -= 12; low -= 12; }
                            int w = slide ? t.Wave : WaveOf(ins, smp, root); k.Note = Math.Clamp(12 + written + low, 0, 119) + 1;
                            if (k.Ins > 0 || w != t.Wave) k.Ins = w;
                            t.Wave = w; t.Ins = ins;
                            if (!porta || t.Left <= 0)
                            {
                                var x = what[w].s; double rate = PAL / 856 * Math.Pow(2, sounds / 12.0 + x.Finetune / 96);
                                t.Left = z.Synth || x.LoopLength > 0 ? 1e9 : x.Data.Length / rate;
                                if (k.Ins > 0) t.InitHold = z.Hold;
                                if (keep.FirstOrDefault(q => q.cmd == 0x08) is (0x08, var hd)) t.InitHold = hd & 15;
                                t.Hold = t.InitHold > 0 ? t.InitHold : -1; t.Kept = false;
                            }
                            t.Vol = x0(what[w].s); if (k.Ins > 0 && volumes.TryGetValue(ins, out int own)) { k.HasVol = true; k.Vol = own; t.Vol = own / 64.0; }
                        }
                        else if (k.Ins > 0)
                        {
                            // An instrument number alone sets the volume, from OctaMED 3 on.  The machine also counts it as a held note.
                            int w = k.Ins == t.Ins && t.Wave > 0 ? t.Wave : WaveOf(k.Ins, 0, RootOf(k.Ins)); double v = volumes.TryGetValue(k.Ins, out int own) ? own : z.Samples.Count > 0 ? z.Samples[0].Volume : 0;
                            if (m.Version < MedReader.Octa3) k.Ins = 0;
                            else { t.Vol = v / 64; if (volumes.ContainsKey(k.Ins)) { k.HasVol = true; k.Vol = (int)v; } if (t.Hold >= 0 && !t.Kept) { k.Ins = 0; k.HasVol = true; k.Vol = (int)v; } else { k.Ins = w; if (k.Note != 255) t.Ins = ins; t.Wave = w; } }
                        }
                        int RootOf(int i) { var q = m.MedInstruments[i - 1]; if (q.Samples.Count == 0) return 24; var (_, sounds, written) = MedNote(m, q, 13); int x = 24 + written - sounds; while (x < 0) x += 12; while (x > 108) x -= 12; return x; }
                        double x0(Sample q) => q.Volume / 64.0;
                        if (k.Note == 255) { t.Left = 0; t.Hold = -1; }
                        foreach (var (cmd, arg) in keep)
                        {
                            if (cmd == 0x0C) { int v = (arg & 0x80) != 0 ? arg & 0x7F : m.HexVolume ? arg : (arg >> 4) * 10 + (arg & 15); if (v <= 64) { t.Vol = v / 64.0; if (arg >= 0x80) changed.Add((Math.Max(1, t.Last), v)); } }
                            else if (cmd is 0x05 or 0x06 or 0x0A or 0x0D or 0x1A) { if (arg > 15 || cmd == 0x1A) t.Vol = Math.Min(1, t.Vol + (cmd == 0x1A ? arg : (arg >> 4) * pr.Speed) / 64.0); }
                        }

                        // ── Hold ─────────────────────────────────────────────
                        t.Kept = false;
                        if (t.Hold >= 0)
                        {
                            // OctaMED looks at the next line once, when it starts this one; Soundstudio 2 through its repeats too.
                            bool last = !follows.TryGetValue(pr, out var nx) || pr.Repeat && m.Version < MedReader.Studio2; int np = nx.pattern, nr = nx.row;
                            if (!last && nx.repeat) for (var y = pr; follows.TryGetValue(y, out nx);) { np = nx.pattern; nr = nx.row; if (!nx.repeat) break; y = s.Rows[s.Rows.IndexOf(y) + 1]; }
                            var n = last ? default : m.Patterns[np][nr, c]; bool nn = n.Note is > 0 and < 255;
                            bool alone = !last && !nn && n.Ins > 0 && n.Ins <= count;
                            if (alone || nn && n.Cmd == 0x03)
                            {
                                t.Kept = true;
                                // An instrument number adds a row to the hold by itself; that is enough if the hold lasts until then.
                                if (!alone || t.Hold < pr.Speed || m.Version < MedReader.Octa3 || r + 1 >= s.Rows.Count || s.Rows[r + 1].Repeat || s.Rows[r + 1].Speed != pr.Speed || pr.Repeat) keep.Add((0x38, 0));
                            }
                            else if ((t.Hold -= pr.Speed) < 0) { t.Hold = -1; if (z != null && !z.Synth) t.Left = Math.Min(t.Left, z.Decay > 0 ? 64.0 / z.Decay * 2.5 / pr.Tempo : 0.02); }
                        }

                        // ── Two commands at most ─────────────────────────────
                        for (int i = 0; i < keep.Count; i++)
                        {
                            var (cmd, arg) = keep[i];
                            if (arg == 255) { arg = cmd is 0x05 or 0x06 or 0x0A or 0x0D ? 0xF0 : 0xFE; if (cmd is not (0x01 or 0x02 or 0x03 or 0x05 or 0x06 or 0x08 or 0x0A or 0x0D)) rep.Add("Arguments of FF became FE, the highest a pattern can hold", where); }
                            if (k.Cmd == 0 && k.Arg == 0) (k.Cmd, k.Arg) = (cmd, arg);
                            else if (k.Cmd2 == 0) { if (cmd == 0 && k.Cmd != 0) (k.Cmd2, k.Arg2, k.Cmd, k.Arg) = (k.Cmd, k.Arg, 0, arg); else (k.Cmd2, k.Arg2) = (cmd, arg); }
                            else rep.Add("Rows with more than two commands on a track: the ones after that were left out", where);
                        }
                        a[r, c] = k; here[r, c] = pan[c];
                        double level = Math.Max(before, t.Left > 0 ? t.Vol : 0) * m.ChannelVolume[c] / 64.0 * (t.Wave > 0 && what.TryGetValue(t.Wave, out var wz) ? Top(wz.s) : 0); t.Left -= pr.Speed * 2.5 / pr.Tempo;
                        left += level * (1 - pan[c] * sep); right += level * (1 + pan[c] * sep);
                    }
                    foreach (var (i, v) in changed) volumes[i] = v;          // heard from the next line on
                    peak = Math.Max(peak, Math.Max(left, right) * pr.Global / 64); if (filter) led++;
                }
            }
            ledOn = led * 2 > f.Length;
            if (led > 0 && led < f.Length) rep.Add($"The Amiga's filter switches during the song (0FF8, 0FF9); it is set {(ledOn ? "on" : "off")} throughout, and only heard with an Amiga sound");

            // Four tracks for four tracks, played or not; of more only those that play.
            if (ch <= 4) for (int c = 0; c < ch; c++) notes[c] = Math.Max(1, notes[c]);
            bool sides = m.Pan.All(p => p is -1 or 0 or 1) && !pans && ch <= 4;
            place = o.Layout == Layout.Pan && sides ? PlaceMod(m, f, o) : Tracks(m, f, o, new Placement(), at, notes); place.Peak = Math.Max(peak, 0.25);
            place.DataFor = channels => MedData(what, channels.Select(c => m.ChannelVolume[c]).ToArray());
            used = new SortedSet<int>(what.Keys);
            m.Samples = Enumerable.Range(1, used.Count > 0 ? used.Max : 0).Select(i => what.TryGetValue(i, out var x) ? x.s : new Sample()).ToList();
            return res;
        }

        static string MedData(SortedDictionary<int, (Sample s, MedInstrument z)> what, int[] volumes)
        {
            var b = new StringBuilder("<?xml version=\"1.0\" encoding=\"utf-8\"?><TrackerState><Instruments>"); int n = 0;
            void El(string t, int v) => b.Append($"<{t}>{v}</{t}>");
            void List(string t, int[] l) { b.Append($"<{t}>"); foreach (int v in l) El("int", v); b.Append($"</{t}>"); }
            foreach (var (w, (_, z)) in what)
            {
                if (!z.Synth && z.Hold == 0) continue;
                n++; b.Append("<XmInstrument>"); El("Wave", w); El("Med", 1); El("Hold", z.Hold); El("Decay", z.Decay);
                if (z.Synth) { List("VolList", Trim(z.VolList)); List("WaveList", Trim(z.WaveList)); El("VolSpeed", z.VolSpeed); El("WaveSpeed", z.WaveSpeed); List("Shapes", z.Type == MedType.Hybrid ? z.Shapes : z.Shapes); }
                b.Append("</XmInstrument>");
            }
            b.Append("</Instruments>"); bool turned = volumes.Any(v => v != 64); if (turned) List("TrackVolumes", volumes);
            if (n == 0 && !turned) return "AgAAAAA=";
            var s = Encoding.UTF8.GetBytes(b.Append("</TrackerState>").ToString());
            return System.Convert.ToBase64String(new byte[] { 2 }.Concat(BitConverter.GetBytes(s.Length)).Concat(s).ToArray());
            // The zeros after a list's end are of no use.
            static int[] Trim(int[] l) { int e = l.Length; while (e > 1 && l[e - 1] == 0) e--; return l.Take(e).ToArray(); }
        }
    }
}
