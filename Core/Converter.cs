// SPDX-License-Identifier: GPL-3.0-or-later
// Turns a flattened module into Pedal Tracker machines, patterns and sequences.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace PedalReTracker
{
    public enum Layout { Track, Pan, Channel }
    public enum Sound { Clean, Amiga500, Amiga1200 }

    public sealed class Options
    {
        public Layout Layout = Layout.Track;     // one machine for 16 channels, one for each pan position, or one for each channel
        public Sound Sound = Sound.Clean;
        public bool ModuleLoop;             // set ReBuzz's loop start where the module loops; the part before it is then never played
        public bool? VBlank;                // null = work it out
        public int Separation = 100;        // 0 = mono, 100 = hard left and right, as on the Amiga
        public bool Effects = true;         // Polyend projects: add Pedal Hallverb and Pedal Dly PCM41, set like the Tracker's reverb and delay
        public Options With(Layout l) { var o = (Options)MemberwiseClone(); o.Layout = l; return o; }
    }

    public sealed class OutPattern
    {
        public string Name; public int Length;
        // (track, column) -> (row, value); the column counts from the first track parameter.
        // Track -1 holds the global parameters, by their own number.
        public SortedDictionary<(int track, int col), List<(int row, int value)>> Events = new();
        public void Put(int track, int col, int row, int value)
        {
            if (!Events.TryGetValue((track, col), out var l)) Events[(track, col)] = l = new();
            l.Add((row, value));
        }
        public string Key()
        {
            var b = new StringBuilder().Append(Length);
            foreach (var e in Events) { b.Append('/').Append(e.Key); foreach (var x in e.Value) b.Append(x.row).Append(':').Append(x.value).Append(','); }
            return b.ToString();
        }
    }

    public sealed class OutMachine
    {
        public string Name; public int[] Channels = Array.Empty<int>();
        public int Pan, Amp; public double X, Y;
        public string Data = "AgAAAAA=";        // the machine's own data: empty
        public Dictionary<string, int> Globals = new();
        public int[] TrackPan;                  // the tracks' Pan at the start; null = centre
        public List<OutPattern> Patterns = new();
        public List<(int start, int length, string pattern)> Sequence = new();
    }

    public sealed class OutEffect
    {
        public string Library, Name; public int Amp = 16384; public double X, Y;       // Amp: to the Master
        public Dictionary<string, int> Globals = new();
        public List<(OutMachine from, int amp, int pan)> Inputs = new();
    }

    public sealed class OutWave
    {
        public int Index; public string Name; public short[] Data; public int LoopStart, LoopEnd, Rate, Root; public bool Loop; public double Volume;
    }

    public sealed class OutSong
    {
        public string Title, Info; public int Bpm, Tpb, Length, LoopStart; public bool Loops;
        public OutMachine Master; public List<OutMachine> Machines = new(); public List<OutEffect> Effects = new(); public List<OutWave> Waves = new();
    }

    public sealed class Result
    {
        public Module Module; public FlatSong Flat; public TempoMap Tempo; public OutSong Song; public Report Report;
        public byte[] Bytes(string songName) => BmxmlWriter.Write(Song, songName);
    }

    public static partial class Converter
    {
        // Pedal Tracker's track parameters
        internal const int NOTE = 0, WAVE = 1, VOL = 2, CMD = 3, ARG = 4, CMD2 = 5, ARG2 = 6, PAN = 7;
        const double PAL = 3546895;
        public const int MaxTracks = 16;

        public static Result Convert(byte[] file, Options o)
        {
            var rep = new Report();
            var m = Reader.Read(file, rep);
            if (m.Kind == Kind.Xm && o.Layout == Layout.Track && o.Separation < 100)
            {
                o = o.With(Layout.Pan);
                rep.Add("With --separation under 100 an .xm gets one machine for each pan position, as its instruments and commands set full pans");
            }
            var f = Flattener.RunGuessing(m, rep, o.VBlank);
            var t = TempoMap.For(f);
            var song = new OutSong { Title = m.Title, Bpm = t[f.Sections[0].Rows[0]].bpm, Tpb = t[f.Sections[0].Rows[0]].tpb, Length = f.Length, LoopStart = o.ModuleLoop ? f.LoopStart : 0, Loops = f.Loops };

            SortedSet<int> used; bool ledOn = false; Placement place = null; List<Cell[,]> cells;
            if (m.Kind == Kind.Poly) cells = PreparePoly(m, f, o, rep, out used, out place);
            else if (m.Kind == Kind.Med) cells = PrepareMed(m, f, o, rep, out used, out place, out ledOn);
            else if (m.Kind == Kind.It) cells = PrepareIt(m, f, o, rep, out used, out place);
            else if (m.Kind == Kind.Xm) cells = PrepareXm(m, f, o, rep, out used, out place);
            else if (m.Kind == Kind.S3m) cells = PrepareS3m(m, f, o, rep, out used, out place);
            else { place = PlaceMod(m, f, o); cells = Prepare(m, f, rep, place, out used, out ledOn); }
            MakeWaves(m, used, song, rep);
            MakeMachines(m, f, o, song, cells, place, ledOn);
            if (m.Kind == Kind.Poly && o.Effects) ConnectEffects(m, f, song, place, rep);
            MakeMaster(f, t, song);
            if (t.WorstError > 0.0002)
                rep.Add($"ReBuzz has whole BPM values only, so some rows are up to {t.WorstError * 100:0.00} % off; {Math.Abs(t.Drift):0.00} s over the whole song");
            // ReBuzz moves the play position up to the loop start, so an intro before it would never be heard.
            if (f.Loops && f.LoopStart > 0) rep.Add(o.ModuleLoop
                ? $"The loop starts at row {f.LoopStart}, as in the module. ReBuzz never plays what is before a loop start"
                : $"The module loops back to row {f.LoopStart}. ReBuzz can't play an intro before a loop start, so here the whole song repeats (--loop module changes that)");
            if (!f.Loops) rep.Add($"The module stops itself at the end ({(m.Kind == Kind.Poly ? "tempo Stp" : m.Kind == Kind.Med ? "0FFE" : "F00")}), so ReBuzz's loop is off");
            song.Info = Info(m, o, song);
            return new Result { Module = m, Flat = f, Tempo = t, Song = song, Report = rep };
        }

        // ── Cells ────────────────────────────────────────────────────────────
        // The commands as Pedal Tracker should get them, per section, row and
        // channel.  Song-wide commands are gone: the flattener has used them.
        static List<Cell[,]> Prepare(Module m, FlatSong f, Report rep, Placement place, out SortedSet<int> used, out bool ledOn)
        {
            var res = new List<Cell[,]>(); used = new(); ledOn = false; bool o100 = place.Separation == 100;
            var ins = new int[m.Channels];
            int led = 0; bool filter = false;
            foreach (var s in f.Sections)
            {
                var a = new Cell[s.Rows.Count, m.Channels];
                for (int r = 0; r < s.Rows.Count; r++)
                {
                    var pr = s.Rows[r];
                    for (int c = 0; c < m.Channels; c++)
                    {
                        var k = m.Patterns[s.Pattern][pr.Row, c]; int x = k.Arg >> 4, y = k.Arg & 15;
                        string at = $"pattern {s.Pattern} row {pr.Row} channel {c + 1}";
                        if (pr.Repeat)
                        {
                            // A delayed row runs its commands again but plays no new notes, except delayed ones.
                            k.Ins = 0;
                            if (!(k.Cmd == 0xE && x == 0xD)) k.Note = 0;
                            if (k.Cmd is 0x9 or 0xC) k.Cmd = k.Arg = 0;
                        }
                        if (k.Ins > m.Samples.Count) { k.Ins = m.Samples.Count + 1; rep.Add("Sample numbers the file does not have; they play as silence", at); }
                        if (k.Ins > 0) { ins[c] = k.Ins; used.Add(k.Ins); }
                        else if (k.Note > 0 && ins[c] == 0) { k.Note = 0; rep.Add("Notes with no sample chosen yet were left out", at); }
                        // A sample number alone, of an empty sample, silences the channel.
                        if (k.Ins > 0 && k.Note == 0 && (k.Ins > m.Samples.Count || m.Samples[k.Ins - 1].Data.Length == 0)) k.Note = 255;
                        switch (k.Cmd)
                        {
                            case 0x8 when place.Follow: if (o100 && k.Arg < 255) break; k.HasPan = true; k.Pan = k.Arg >= 255 ? 1 : k.Arg / 128.0 - 1; Clear(); break;
                            case 0x8: Drop("Panning commands (8xx, E8x) are not converted"); break;
                            case 0xB: case 0xD: Clear(); break;
                            case 0xC: if (k.Arg > 64) k.Arg = 64; break;
                            case 0xF:
                                if (c != pr.SpeedChannel || k.Arg == 0) Clear();
                                else if (k.Arg > 31) { k.Arg = 31; rep.Add("A speed over 31 plays its slides and vibrato in 31 steps; the row is as long as it should be", at); }
                                break;
                            case 0xE:
                                switch (x)
                                {
                                    case 0x0: filter = y == 0; Clear(); break;
                                    case 0x3: if (y != 0) Drop("Glissando (E3x) is not supported by Pedal Tracker"); else Clear(); break;
                                    case 0x5:
                                        // E5x replaces the sample's finetune; Pedal Tracker's adds to it.
                                        int d = (y < 8 ? y : y - 16) - (int)Math.Round(ins[c] > 0 && ins[c] <= m.Samples.Count ? m.Samples[ins[c] - 1].Finetune : 0);
                                        if (d < -8 || d > 7) { rep.Add("A finetune command (E5x) went as far as it can, not all the way", at); d = Math.Clamp(d, -8, 7); }
                                        k.Arg = 0x50 | d & 15; break;
                                    case 0x6: case 0xE: Clear(); break;
                                    case 0x8 when place.Follow: if (o100) break; k.HasPan = true; k.Pan = y / 7.5 - 1; Clear(); break;
                                    case 0x8: Drop("Panning commands (8xx, E8x) are not converted"); break;
                                    case 0xF: if (y != 0) Drop("Invert loop (EFx) is not supported by Pedal Tracker"); else Clear(); break;
                                }
                                break;
                        }
                        // Pattern columns stop at FE.  Where x wins over y the same slide has another spelling.
                        if (k.Arg == 255)
                        {
                            if (k.Cmd is 0x5 or 0x6 or 0xA) k.Arg = 0xF0;
                            else { k.Arg = 254; if (k.Cmd is not (0x1 or 0x2 or 0x3)) rep.Add("Arguments of FF became FE, the highest a pattern can hold", at); }
                        }
                        void Clear() => k.Cmd = k.Arg = 0;
                        void Drop(string why) { rep.Add(why, at); Clear(); }
                        a[r, c] = k;
                    }
                    if (filter) led++;
                }
                res.Add(a);
            }
            ledOn = led * 2 > f.Length;
            if (led > 0 && led < f.Length) rep.Add($"The Amiga's filter switches during the song (E0x); it is set {(ledOn ? "on" : "off")} throughout, and only heard with an Amiga sound");
            return res;
        }

        // ── Waves ────────────────────────────────────────────────────────────
        static void MakeWaves(Module m, SortedSet<int> used, OutSong song, Report rep)
        {
            foreach (int i in used)
            {
                var s = i <= m.Samples.Count ? m.Samples[i - 1] : new Sample();
                if (s.Data.Length == 0)
                {
                    if (i <= m.Samples.Count) rep.Add("Samples in use that are empty in the file (a synthesised sound, or one that was never saved): " + string.Join(", ", used.Where(u => u <= m.Samples.Count && m.Samples[u - 1].Data.Length == 0)));
                    // Playing nothing silences the channel, so it needs a silent wave: an empty slot would leave the old note ringing.
                    song.Waves.Add(new OutWave { Index = i, Name = "(empty)", Data = new short[64], LoopEnd = 64, Rate = 8287, Root = s.AmigaRoot, Volume = s.Volume / 64.0 });
                    continue;
                }
                var d = s.Data; int ls = s.LoopStart, le = s.LoopStart + s.LoopLength;
                if (s.PlayWholeFirst) { ls = d.Length; d = d.Concat(d.Take(s.LoopLength)).ToArray(); le = d.Length; }
                bool loop = s.LoopLength > 0;
                int per = (int)Math.Round(428 * Math.Pow(2, -s.Finetune / 96.0));      // C-2, the root of an Amiga sample
                song.Waves.Add(new OutWave
                {
                    Index = i, Name = s.Name.Length > 0 ? s.Name : $"sample {i}", Rate = s.Rate > 0 ? s.Rate : (int)Math.Round(PAL / per), Root = s.Rate > 0 ? s.Root : s.AmigaRoot, Volume = s.Volume / 64.0,
                    // ReBuzz (up to 1852 at least) loses the last point of a wave, so give it a spare one.
                    // FastTracker 2 ramps its volumes, so there a one-shot gets a short fade instead.
                    Data = m.Kind == Kind.Xm && !loop ? d.Concat(Enumerable.Range(1, 32).Select(k => (short)(d[^1] * (32 - k) / 32))).ToArray() : d.Append(d[^1]).ToArray(), Loop = loop, LoopStart = loop ? ls : 0, LoopEnd = loop ? le : d.Length,
                });
            }
        }

        // ── Machines ─────────────────────────────────────────────────────────
        static Placement PlaceMod(Module m, FlatSong f, Options o)
        {
            var p = new Placement();
            if (o.Layout == Layout.Track)
            {
                // Amiga songs have no pan commands; trackers on the PC did, and used 8xx and E8x for them.
                p.Follow = m.FastTracker;
                var now = (double[])m.Pan.Clone(); var at = new List<double[,]>();
                foreach (var s in f.Sections)
                {
                    var w = new double[s.Rows.Count, m.Channels]; at.Add(w);
                    for (int r = 0; r < s.Rows.Count; r++)
                        for (int c = 0; c < m.Channels; c++)
                        {
                            var k = m.Patterns[s.Pattern][s.Rows[r].Row, c];
                            if (p.Follow && k.Cmd == 0x8) now[c] = k.Arg / 128.0 - 1;
                            else if (p.Follow && k.Cmd == 0xE && k.Arg >> 4 == 8) now[c] = (k.Arg & 15) / 7.5 - 1;
                            w[r, c] = now[c];
                        }
                }
                return Tracks(m, f, o, p, at, Enumerable.Repeat(1, m.Channels).ToArray());      // empty channels too: four tracks for four channels
            }
            if (o.Layout == Layout.Channel)
                for (int c = 0; c < m.Channels; c++) p.Groups.Add(new Placement.Group { Name = $"Ch{c + 1:00}_{Side(m.Pan[c])}", Pan = m.Pan[c], Channels = new[] { c } });
            else
                foreach (int side in new[] { -1, 0, 1 })
                {
                    var ch = Enumerable.Range(0, m.Channels).Where(c => m.Pan[c] == side).ToArray();
                    for (int i = 0; i < ch.Length; i += MaxTracks)
                        p.Groups.Add(new Placement.Group { Name = side < 0 ? "Left" : side > 0 ? "Right" : "Centre", Pan = side, Channels = ch.Skip(i).Take(MaxTracks).ToArray() });
                }
            foreach (var s in f.Sections)
            {
                var w = new int[s.Rows.Count, m.Channels];
                for (int r = 0; r < s.Rows.Count; r++) for (int c = 0; c < m.Channels; c++) w[r, c] = p.Groups.FindIndex(g => g.Channels.Contains(c));
                p.Where.Add(w);
            }
            return p;
        }

        static void MakeMachines(Module m, FlatSong f, Options o, OutSong song, List<Cell[,]> cells, Placement place, bool ledOn)
        {
            bool s3m = m.Kind == Kind.S3m, xm = m.Kind == Kind.Xm, poly = m.Kind == Kind.Poly, it = m.Kind == Kind.It || poly, med = m.Kind == Kind.Med; int speedCmd = s3m || it ? 0x01 : med ? 0x09 : 0x0F, topSpeed = s3m || it ? 254 : med ? 32 : 31, speedParam = BmxmlWriter.GlobalIndex("Speed");

            // ReBuzz's pan adds up to 3 dB at the sides.
            double sep = Math.Clamp(o.Separation, 0, 100) / 100.0, peak = 0;
            bool track = place.At != null;
            if (xm || it || med && track) peak = place.Peak;
            else if (s3m) peak = PeakS3m(m, f, place, sep);      // else enough for every channel at full level
            else if (track)
                for (int si = 0; si < f.Sections.Count; si++) for (int r = 0; r < f.Sections[si].Rows.Count; r++) for (int side = -1; side <= 1; side += 2)
                    peak = Math.Max(peak, Enumerable.Range(0, m.Channels).Sum(c => 1 + side * place.At[si][r, c] * sep));
            else for (int side = -1; side <= 1; side += 2) peak = Math.Max(peak, m.Pan.Sum(p => Math.Sqrt(2) * Math.Cos((1 - side * p * sep) * Math.PI / 4)));
            int amp = (int)Math.Min(65534, 16384 / peak * 0.85);      // the interpolation can overshoot a little

            for (int g = 0; g < place.Groups.Count; g++)
            {
                var (name, pan, ch) = (place.Groups[g].Name, place.Groups[g].Pan, place.Groups[g].Channels);
                var om = new OutMachine { Name = name, Channels = ch, Amp = amp, Pan = (int)Math.Round(16384 * (1 + pan * sep)) };
                if (xm || it)
                {
                    om.Data = place.Data;
                    if (!track) { var (cp, gain) = XmConnection(pan * sep); om.Pan = cp; om.Amp = (int)Math.Min(65534, amp * gain); }
                }
                if (med) om.Data = place.DataFor(ch);
                if (track)
                {
                    om.Globals["Pan Law"] = xm ? 1 : 2; om.Globals["Pan Commands"] = xm || s3m || it || place.Follow ? 1 : 0;
                    if (!xm) om.TrackPan = ch.Select(c => PanColumn(m.Pan[c] * sep)).ToArray();
                }
                Place(om, g, place.Groups.Count);
                om.Globals["Mode"] = med ? 2 : it ? 4 : xm ? 6 : s3m ? 3 : m.FastTracker ? 5 : 1;
                om.Globals["Speed"] = Math.Min(s3m || it || med ? 32 : 31, f.Sections[0].Rows[0].Speed);
                om.Globals["Retrigger"] = !poly && (s3m || xm || it) ? 0 : 1;
                if (med) om.Globals["MED Options"] = (m.HexVolume ? 1 : 0) | (m.FastSlides ? 0 : 2);
                if (it) om.Globals["IT Options"] = (m.Linear ? 0 : 1) | (m.OldEffects ? 2 : 0) | (m.CompatG ? 4 : 0);
                if (poly) om.Globals["Interpolation"] = m.Poly.Smooth ? 1 : 0;     // linear, as in the Polyend Tracker, or none; low notes keep its grain
                if (xm) { om.Globals["Interpolation"] = 1; om.Globals["FT Options"] = m.Linear ? 0 : 1; }     // linear, as in FastTracker 2
                om.Globals["Emulation"] = o.Sound == Sound.Clean ? 0 : 1;
                om.Globals["Model"] = o.Sound == Sound.Amiga1200 ? 17 : 16;
                om.Globals["Rate"] = 1;                         // as the wave
                om.Globals["Variant"] = ledOn ? 3 : 2;          // centred: the connection does the panning
                int Master(double global) => (int)Math.Round(512 * global);
                om.Globals["Master"] = Master(f.Sections[0].Rows[0].Global);

                var cuts = place.Cuts.Where(q => q.group == g).ToLookup(q => (q.section, q.row), q => q.channel);
                var names = new Names(); double global = -1;
                // A channel that pans during the song says where it is at the start of every section.
                var moves = ch.Select(c => track && !xm && !it && Enumerable.Range(0, f.Sections.Count).Any(si => Enumerable.Range(0, f.Sections[si].Rows.Count).Any(r => place.At[si][r, c] != m.Pan[c]))).ToArray();
                for (int si = 0; si < f.Sections.Count; si++)
                {
                    var s = f.Sections[si]; var p = new OutPattern { Length = s.Rows.Count };
                    for (int r = 0; r < s.Rows.Count; r++)
                    {
                        var pr = s.Rows[r]; bool spoken = false; int free = -1;
                        for (int t = 0; t < ch.Length; t++)
                        {
                            var k = place.Where[si][r, ch[t]] == g ? cells[si][r, ch[t]] : default;
                            if (cuts.Contains((si, r)) && cuts[(si, r)].Contains(ch[t])) k = xm ? new Cell { HasVol = true } : poly ? new Cell { Cmd = IT_NOTE } : new Cell { Note = 255 };      // in FastTracker 2 a note-off would start the fade-out
                            if (k.Note > 0) p.Put(t, NOTE, r, k.Note == 255 ? 255 : BuzzNote(k.Note));
                            if (k.Ins > 0) p.Put(t, WAVE, r, k.Ins);
                            if (k.HasVol) p.Put(t, VOL, r, k.Vol);
                            if (it && k.HasPan) p.Put(t, PAN, r, PanColumn(k.Pan));
                            if (track && !xm && !it && (k.HasPan || r == 0 && moves[t])) p.Put(t, PAN, r, PanColumn(place.At[si][r, ch[t]] * sep));
                            if (k.HasCmd) { p.Put(t, CMD, r, k.Cmd); p.Put(t, ARG, r, k.Arg); }
                            if (k.Cmd2 > 0) { p.Put(t, CMD2, r, k.Cmd2); p.Put(t, ARG2, r, k.Arg2); } else if (free < 0) free = t;
                            spoken |= ch[t] == pr.SpeedChannel && k.Cmd == speedCmd;
                        }
                        // Speed belongs to a machine, so a command in another machine's channel has to be
                        // repeated here.  When the speed changes in the song, every section also starts
                        // by stating it, so playing from the middle works.
                        if (!spoken && (pr.SpeedChannel >= 0 || pr.Say || (r == 0 && f.SpeedVaries)))
                        {
                            if (free < 0) p.Put(-1, speedParam, r, Math.Min(32, pr.Speed));     // both columns are taken: the parameter does the same
                            else { p.Put(free, CMD2, r, speedCmd); p.Put(free, ARG2, r, Math.Min(topSpeed, pr.Speed)); }
                        }
                        if (f.GlobalVaries && (r == 0 || pr.Global != global)) p.Put(-1, 0, r, Master(pr.Global));
                        global = pr.Global;
                    }
                    names.Add(om, p, $"{s.Pattern:00}", s.Start);
                }
                song.Machines.Add(om);
            }
        }

        static void MakeMaster(FlatSong f, TempoMap t, OutSong song)
        {
            var mm = song.Master = new OutMachine { Name = "Master" };
            bool varies = f.Sections.SelectMany(s => s.Rows).Any(r => t[r] != (song.Bpm, song.Tpb));
            var names = new Names(); var now = (-1, -1);
            foreach (var s in f.Sections)
            {
                var p = new OutPattern { Length = s.Rows.Count };
                for (int r = 0; r < s.Rows.Count; r++)
                {
                    var b = t[s.Rows[r]];
                    if (b != now || r == 0) { p.Put(-1, 1, r, b.bpm); p.Put(-1, 2, r, b.tpb); }
                    now = b;
                }
                names.Add(mm, p, varies ? $"T{s.Pattern:00}" : "Tempo", s.Start);
                if (!varies) break;
            }
        }

        // A pattern keeps its module number; versions that differ get a letter.
        sealed class Names
        {
            readonly Dictionary<(string, string), string> _known = new(); readonly Dictionary<string, int> _count = new();
            public void Add(OutMachine m, OutPattern p, string stem, int start)
            {
                var key = (stem, p.Key());
                if (!_known.TryGetValue(key, out var n))
                {
                    int i = _count.GetValueOrDefault(stem); _count[stem] = i + 1;
                    n = i == 0 ? stem : i <= 26 ? stem + (char)('a' + i - 1) : $"{stem}_{i}";
                    _known[key] = p.Name = n; m.Patterns.Add(p);
                }
                m.Sequence.Add((start, p.Length, n));
            }
        }

        static void Place(OutMachine m, int i, int n)
        {
            int perRow = 8, rows = (n + perRow - 1) / perRow, row = i / perRow, inRow = Math.Min(perRow, n - row * perRow), col = i % perRow;
            m.X = inRow == 1 ? 0 : -0.8 + 1.6 * col / (inRow - 1);
            m.Y = -0.55 - 0.2 * (rows - 1 - row);
            if (n <= 2) m.X *= 0.6;
        }

        static int PanColumn(double pan) => Math.Clamp((int)Math.Round(128 + 128 * pan), 0, 254);

        static int BuzzNote(int n) { n--; return n / 12 * 16 + n % 12 + 1; }

        static string Info(Module m, Options o, OutSong song)
        {
            var b = new StringBuilder();
            b.Append(m.Title.Length > 0 ? m.Title : "Untitled").Append($". Converted by Pedal ReTracker from {("AEIO".Contains(m.Format[0]) ? "an" : "a")} {m.Format}, {m.Channels} channels.\n");
            b.Append($"Needs Pedal Tracker {(m.Kind == Kind.Med ? "2.8 or later, in OctaMED mode" : m.Kind is Kind.It or Kind.Poly ? "2.7 or later, in Impulse Tracker mode" : m.Kind == Kind.Xm ? "2.5 or later, in FastTracker 2 mode" : m.Kind == Kind.S3m ? "2.5 or later, in Scream Tracker 3 mode" : m.FastTracker ? "2.5 or later, in FastTracker 1 mode" : "2.5 or later, in ProTracker mode")}. {(m.Kind == Kind.Poly ? "1 row = 1 step. Pattern numbers are the project's own; commands are Pedal Tracker's, for the same pitch and volume" : "1 row = 1 module row. Notes, commands, pattern numbers and wave numbers are the module's own")}; a letter after a pattern number marks a version of it.\n");
            foreach (var x in song.Machines) b.Append(x.Name).Append(": channel").Append(x.Channels.Length > 1 ? "s " : " ").Append(string.Join(" ", x.Channels.Select(c => c + 1))).Append('\n');
            if (m.Kind == Kind.Xm || m.Kind == Kind.It) b.Append("Envelopes and auto-vibrato are inside the machines. An instrument's first sample has its wave number; further samples follow after the last instrument.\n");
            if (m.Kind == Kind.Med) b.Append("Synth sounds, holds and track volumes are inside the machines. Command 38 keeps a held note going, where OctaMED looks at the next line.\n");
            if (m.Kind == Kind.Poly)
            {
                b.Append($"The first wave of an instrument has the instrument's number; waves from 49 on are the same instruments with their filter set for other notes, and rolls. Filters, overdrive and rolls are inside the waves.\n{(song.Effects.Count > 0 ? "Each Pedal Tracker holds the notes with one setting of the reverb and delay sends; its connections to " + string.Join(" and ", song.Effects.Select(e => e.Name + " (" + e.Library + ")")) + " are those sends.\n" : "")}The Tracker's delay: {(m.Poly.DelaySync ? $"{DelaySteps[Math.Min(DelaySteps.Length - 1, m.Poly.DelayRate)]:0.###} steps" : $"{m.Poly.DelayTime} ms")}, feedback {m.Poly.DelayFeedback} %{(m.Poly.DelayTone < 20000 ? $", filter at {m.Poly.DelayTone} Hz" : "")}{(m.Poly.DelayPingPong ? ", ping-pong" : "")}. Its reverb: size {m.Poly.Reverb[0] * 100:0}, damping {m.Poly.Reverb[1] * 100:0}, predelay {m.Poly.Reverb[2] * 100:0}, diffusion {m.Poly.Reverb[3] * 100:0}. A send of 100 is as loud as the dry sound; each 10 less is 4 dB quieter.\n");
            }
            var text = (m.Kind == Kind.It && m.UseInstruments ? m.ItInstruments.Select(x => x.Name).Concat(m.SampleNames) : m.Kind is Kind.It or Kind.Poly ? m.SampleNames : m.Kind == Kind.Med ? m.MedInstruments.Select(x => x.Name) : m.Kind == Kind.Xm ? m.Instruments.Select(x => x.Name) : m.Samples.Select(s => s.Name)).Select((s, i) => (s, i)).Where(q => q.s.Length > 0).ToList();
            if (text.Count > 0) { b.Append($"\n{(m.Kind is Kind.Xm or Kind.Med ? "Instrument" : "Sample")} names (often the author's message):\n"); foreach (var q in text) b.Append($"{q.i + 1:00} {q.s}\n"); }
            return b.ToString();
        }
    }
}
