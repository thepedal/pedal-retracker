// SPDX-License-Identifier: GPL-3.0-or-later
// Polyend Tracker projects: a folder with project.mt, patterns/pattern_NN.mtp and instruments/instrument_NN.mti
// (with samples/instrNN.wav) or .pti.  The folder travels through the converter as a .zip.
//
// The layout and the meaning of the numbers were read in Polyend's published firmware,
// https://github.com/polyend/tracker-ce, and in https://github.com/polyend/tracker-lib.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace PedalReTracker
{
    /// <summary>One step of a pattern, with the file's own numbers.</summary>
    public struct PolyStep
    {
        public int Note, Ins, Vol, Micro;       // Note: 0-127, or the ones below; Ins from 0; Vol and Micro: -1 = none (version 6 files)
        public int Fx0, Val0, Fx1, Val1;
        public const int Empty = -1, Fade = -2, Cut = -3, Off = -4;
        public int Fx(int slot) => slot == 0 ? Fx0 : Fx1;
        public int Val(int slot) => slot == 0 ? Val0 : Val1;
    }

    public sealed class PolyEnv { public bool On, Loop; public double Amount; public int Delay, Attack, Hold, Decay, Release; public double Sustain; public int LfoShape, LfoSpeed; public double LfoAmount; }

    public sealed class PolyInstrument
    {
        public string Name = ""; public short[] Data = Array.Empty<short>(); public bool Stereo;
        public int Mode, Start, Loop1, Loop2, End, Window, WindowSize;          // points: 0-65535 over the sample
        public PolyEnv[] Env = Array.Empty<PolyEnv>();                          // volume, pan, cutoff, wavetable, granular, finetune
        public double Cutoff, Resonance; public int Filter; public bool FilterOn;
        public int Tune, Resample, Fine, Volume, Pan, Delay, Reverb, Glide, Overdrive, Bits, GrainLength, GrainPos, GrainShape, GrainLoop, Slice; public bool PlayThru;
        public int[] Slices = Array.Empty<int>();
    }

    public sealed class PolySong
    {
        public Dictionary<int, PolyStep[,]> Patterns = new();                   // [step, track]
        public Dictionary<int, PolyInstrument> Instruments = new();             // from 0
        public double Tempo = 130;
        public int DelayTime, DelayFeedback, DelayRate; public int DelayTone = 20000; public bool Smooth = true, DelaySync, DelayPingPong; public double ReverbGain = 1, DelayGain = 1; public double[] TrackGain = Array.Empty<double>(); public float[] Reverb = new float[4];
    }

    public static class PolyReader
    {
        public static bool Is(byte[] b) => b.Length > 22 && b[0] == 'P' && b[1] == 'K' && b[2] == 3 && b[3] == 4;

        /// <summary>The project a path belongs to, packed; null if it is something else.</summary>
        public static byte[] Pack(string path)
        {
            string dir = Directory.Exists(path) ? path : Path.GetFileName(path).Equals("project.mt", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(Path.GetFullPath(path)) : null;
            if (dir == null || !File.Exists(Path.Combine(dir, "project.mt"))) return null;
            var ms = new MemoryStream(); long total = 0; string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir))); if (name == "") name = "project";
            using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
                foreach (var f in new[] { Path.Combine(dir, "project.mt") }.Concat(new[] { "patterns", "instruments", "samples" }.Select(s => Path.Combine(dir, s)).Where(Directory.Exists).SelectMany(Directory.GetFiles)))
                {
                    if ((total += new FileInfo(f).Length) > 512L << 20) throw new ModuleException("This project is far too large.");
                    using var to = z.CreateEntry(name + "/" + Path.GetRelativePath(dir, f).Replace('\\', '/'), CompressionLevel.NoCompression).Open(); using var from = File.OpenRead(f); from.CopyTo(to);
                }
            return ms.ToArray();
        }

        public static Module Read(byte[] file, Report rep)
        {
            var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase); string root = null, title = "";
            try
            {
                using var z = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read); long total = 0;
                var mt = z.Entries.Where(e => e.Name.Equals("project.mt", StringComparison.OrdinalIgnoreCase)).OrderBy(e => e.FullName.Length).ToList();
                if (mt.Count == 0) throw new ModuleException("There is no Polyend Tracker project (project.mt) in this .zip.");
                if (mt.Count > 1) rep.Add("The .zip holds several projects; this is the first");
                root = mt[0].FullName.Replace('\\', '/'); root = root.Substring(0, root.Length - "project.mt".Length); title = root.TrimEnd('/').Split('/')[^1];
                foreach (var e in z.Entries)
                {
                    var n = e.FullName.Replace('\\', '/'); if (!n.StartsWith(root) || e.Name == "") continue;
                    n = n.Substring(root.Length); if (n.Contains('/') ? !Regex.IsMatch(n, @"^(patterns|instruments|samples)/[^/]+$", RegexOptions.IgnoreCase) : !n.Equals("project.mt", StringComparison.OrdinalIgnoreCase)) continue;
                    var ms = new MemoryStream(); var buf = new byte[1 << 16]; using var s = e.Open();
                    for (int k; (k = s.Read(buf, 0, buf.Length)) > 0;) { if ((total += k) > 512L << 20) throw new ModuleException("This project is far too large."); ms.Write(buf, 0, k); }
                    files[n] = ms.ToArray();
                }
            }
            catch (InvalidDataException) { throw new ModuleException("This .zip is damaged."); }

            var p = files["project.mt"]; if (p.Length < 0x428 || p[0] != 'M' || p[1] != 'T') throw new ModuleException("The project.mt is damaged.");
            var q = new PolySong { Tempo = F(p, 0x1C0), DelayFeedback = p[0x11A], DelayTime = W(p, 0x11C) }; if (!(q.Tempo is >= 4 and <= 999)) q.Tempo = 130;
            q.DelayRate = p[0x11E] & 63; q.DelaySync = (p[0x11E] & 64) != 0; q.DelayPingPong = (p[0x11E] & 128) != 0;
            for (int i = 0; i < 4; i++) q.Reverb[i] = p[8] < 3 ? i == 3 ? 0.68f : 0.5f : F(p, 0x418 + 4 * i);
            if (p[8] >= 14 && p.Length >= 0x600 && W(p, 0x5FE) is >= 100 and <= 20000 and var tone) q.DelayTone = tone;
            q.Smooth = p[8] < 10 || p.Length <= 0x4F9 || p[0x4F9] != 0;       // the project's anti-aliasing: linear interpolation
            Unused(p, rep);
            // The mixer: tracks, reverb, delay, then their mutes and the dry mix.  Older firmware had fewer of these, and other scales.
            if (p[8] >= 5 && p.Length >= 0x4DE)
            {
                double Mix(int o) { int v = p[o]; if (p[8] <= 6) v = Rescale(v, -19.8f, 0, -36, 6); if (p[8] <= 11) v = Rescale(v, -36, 6, -18, 3); return v <= 0 ? 0 : Math.Pow(10, (Math.Min(100, v) - 86) * 0.021); }
                double dry = p[8] >= 6 ? Mix(0x4DD) : 1; if (dry <= 0) dry = 1;
                q.TrackGain = Enumerable.Range(0, 8).Select(i => Mix(0x4D0 + i)).ToArray(); if (q.TrackGain.All(g => g == 0)) q.TrackGain = Array.Empty<double>();
                q.ReverbGain = p[8] >= 6 && p[0x4DA] != 0 ? 0 : Mix(0x4D8) / dry; q.DelayGain = p[8] >= 6 && p[0x4DB] != 0 ? 0 : Mix(0x4D9) / dry;
            }
            var m = new Module { Kind = Kind.Poly, Poly = q, Title = title, Format = "Polyend Tracker project", Linear = true, Speed = PolyTicks, Tempo = q.Tempo };
            for (int i = 0; i < 255 && p[16 + i] != 0; i++) m.Orders.Add(p[16 + i]);
            if (m.Orders.Count == 0) throw new ModuleException("The project has no song: its list of patterns is empty.");

            // ── Patterns: 6 bytes a step up to version 5, 8 in version 6 ─────
            int tracks = 0; var older = new HashSet<int>();
            foreach (int n in m.Orders.Distinct())
            {
                var b = files.FirstOrDefault(f => Number(f.Key, "patterns/pattern_", ".mtp") == n).Value;
                if (b == null || b.Length == 0) { q.Patterns[n] = null; rep.Add("Patterns the project lists but doesn't have; they play as silence", $"pattern {n}"); continue; }
                if (b.Length < 28 || b[0] != 'K' || b[1] != 'S') throw new ModuleException($"Pattern {n} is damaged.");
                int ver = b[8], size = ver >= 6 ? 8 : 6, count = (b.Length - 32) / (128 * size + 1);
                if (count is not (8 or 12 or 16)) throw new ModuleException($"Pattern {n} has a size this program doesn't know.");
                int rows = Math.Min(127, (int)b[28]) + 1; if (ver < 3) older.Add(n); var a = new PolyStep[rows, count]; tracks = Math.Max(tracks, count); q.Patterns[n] = a;
                for (int t = 0; t < count; t++) for (int r = 0; r < rows; r++)
                {
                    int o = 28 + t * (128 * size + 1) + 1 + r * size;
                    var s = new PolyStep { Note = (sbyte)b[o], Ins = b[o + 1], Fx0 = b[o + 2], Val0 = b[o + 3], Fx1 = b[o + 4], Val1 = b[o + 5], Vol = -1, Micro = -1 };
                    if (s.Note < PolyStep.Off) s.Note = PolyStep.Empty;
                    if (size == 8) { s.Vol = (sbyte)b[o + 6]; s.Micro = (sbyte)b[o + 7]; }
                    if (s.Ins < 48) for (int j = 0; j < 2; j++) if (s.Fx(j) == 18)       // volumes had other scales in older firmware
                    {
                        int v = s.Val(j); if (ver <= 1) v = From1117(v); if (ver <= 3) v = From1300(v);
                        if (j == 0) s.Val0 = v; else s.Val1 = v;
                    }
                    a[r, t] = s;
                }
            }
            if (tracks == 0) throw new ModuleException("The project has no patterns.");
            foreach (int n in m.Orders.Distinct()) q.Patterns[n] ??= Blank(64, tracks);
            m.Channels = tracks; m.Pan = new double[tracks]; m.Off = new bool[tracks];

            // ── Instruments ──────────────────────────────────────────────────
            var wanted = q.Patterns.Values.SelectMany(a => a.Cast<PolyStep>()).Where(s => s.Note >= 0 && s.Ins < 48).Select(s => s.Ins).Distinct().OrderBy(i => i).ToList();
            foreach (int i in wanted)
            {
                var b = files.FirstOrDefault(f => Number(f.Key, "instruments/instrument_", ".mti") == i + 1 || Number(f.Key, "instruments/instrument_", ".pti") == i + 1 || Number(f.Key, "instruments/", ".pti") == i + 1).Value;
                if (b == null || b.Length < 388) { rep.Add("Instruments the song uses but doesn't have; their notes are silent", $"instrument {i + 1}"); continue; }
                q.Instruments[i] = Instrument(b, files.FirstOrDefault(f => Number(f.Key, "samples/instr", ".wav") == i + 1).Value, i, rep);
            }
            // Before version 3 of the patterns, a beat slice's first note was the pads' lowest.
            int by = 12 - (p[8] <= 9 ? 24 : p[0x117]);
            foreach (int n in older) { var a = q.Patterns[n]; for (int t = 0; t < a.GetLength(1); t++) for (int r = 0; r < a.GetLength(0); r++) if (a[r, t].Note >= 0 && q.Instruments.TryGetValue(a[r, t].Ins, out var z) && z.Mode == 5) a[r, t].Note = Math.Clamp(a[r, t].Note + by, 0, 120); }
            m.SampleNames = Enumerable.Range(0, 48).Select(i => q.Instruments.TryGetValue(i, out var x) ? x.Name : "").ToList();
            return m;
        }

        // Settings of the project that a song in ReBuzz doesn't get.
        static void Unused(byte[] p, Report rep)
        {
            bool Has(int version, int o) => p[8] >= version && p.Length > o && p[o] != 0;
            var muted = Enumerable.Range(0, 8).Where(i => p[0x12C + i] != 0).Select(i => (i + 1).ToString()).ToList();
            if (muted.Count > 0) rep.Add($"Tracks muted in the project play here: {string.Join(", ", muted)}");
            if (Has(6, 0x4DC)) rep.Add("The project's dry mix is muted; here it plays");
            if (p[8] >= 10 && p.Length > 0x4FC && p[0x4FC] == 0) rep.Add("The project's sends are pre-fader; here they follow the volume of the notes");
            if (Enumerable.Range(0, 20).Any(i => Has(8, 0x4E0 + i)) || Has(8, 0x4F4) || Has(8, 0x4F5)) rep.Add("The project's equalizer, bass boost and stereo enhancer are left out");
        }

        /// <summary>Pedal Tracker's ticks in a step.  32 puts the rates of the Tracker's LFOs on whole numbers.</summary>
        public const int PolyTicks = 32;

        static PolyStep[,] Blank(int rows, int tracks) { var a = new PolyStep[rows, tracks]; for (int r = 0; r < rows; r++) for (int t = 0; t < tracks; t++) a[r, t] = new PolyStep { Note = -1, Vol = -1, Micro = -1 }; return a; }

        static PolyInstrument Instrument(byte[] b, byte[] wav, int number, Report rep)
        {
            int ver = b[8]; var x = new PolyInstrument { Name = Text(b, 21, 32) };
            int length = (int)Math.Min(int.MaxValue, L(b, 60)); x.WindowSize = W(b, 64); x.Mode = b[76]; if (ver == 1 && x.Mode > 4) x.Mode++;
            x.Start = W(b, 78); x.Loop1 = W(b, 80); x.Loop2 = W(b, 82); x.End = W(b, 84); x.Window = (int)Math.Min(1 << 20, L(b, 88));
            x.Env = Enumerable.Range(0, 6).Select(i =>
            {
                int o = 92 + 20 * i, l = 212 + 8 * i;
                return new PolyEnv { Amount = F(b, o), Delay = W(b, o + 4), Attack = W(b, o + 6), Hold = W(b, o + 8), Decay = W(b, o + 10), Sustain = Math.Clamp(F(b, o + 12), 0, 1), Release = W(b, o + 16), Loop = b[o + 18] is 1 or 3, On = b[o + 19] != 0, LfoShape = b[l], LfoSpeed = b[l + 1], LfoAmount = Math.Clamp(F(b, l + 4), 0, 1) };
            }).ToArray();
            if (ver <= 2) x.Env[5].On = false;
            int p = 260; x.Cutoff = Math.Clamp(F(b, p), 0, 1); x.Resonance = F(b, p + 4); x.Filter = b[p + 8]; x.FilterOn = b[p + 9] != 0; x.Tune = (sbyte)b[p + 10]; x.Fine = Math.Clamp((int)(sbyte)b[p + 11], -100, 100);
            x.Volume = Math.Min(100, (int)b[p + 12]); if (ver <= 4) x.Volume = From1117(x.Volume); if (ver <= 8) x.Volume = From1300(x.Volume);
            x.Glide = W(b, p + 14); x.Pan = Math.Clamp((int)(short)W(b, p + 16), 0, 100); x.Delay = Math.Min(100, (int)b[p + 18]); x.PlayThru = b[p + 19] != 0;
            x.Slices = Enumerable.Range(0, Math.Min(48, (int)b[p + 116])).Select(i => W(b, p + 20 + 2 * i)).ToArray(); x.Slice = b[p + 117];
            x.GrainLength = W(b, p + 118); x.GrainPos = W(b, p + 120); x.GrainShape = b[p + 122]; x.GrainLoop = b[p + 123];
            x.Reverb = ver <= 3 ? 0 : Math.Min(100, (int)b[p + 124]); x.Overdrive = ver <= 5 ? 0 : Math.Min(100, (int)b[p + 125]); x.Bits = ver <= 6 ? 16 : Math.Clamp((int)b[p + 126], 4, 16); x.Resample = ver <= 7 ? 0 : (sbyte)b[p + 127]; x.Tune += x.Resample;

            // The audio: a .wav beside the settings in older projects, or the rest of the file, left channel first.
            if (wav != null) (x.Data, x.Stereo) = Wave(wav, number);
            else if (b.Length > 392)
            {
                int n = (b.Length - 392) / 2; x.Stereo = length > 0 && n >= 2L * length; int len = x.Stereo ? length : length > 0 ? Math.Min(n, length) : n;
                x.Data = new short[len]; for (int i = 0; i < len; i++) x.Data[i] = x.Stereo ? (short)(((short)W(b, 392 + 2 * i) + (short)W(b, 392 + 2 * (i + len))) / 2) : (short)W(b, 392 + 2 * i);
            }
            if (x.Stereo) rep.Add("Stereo samples are mixed to mono", $"instrument {number + 1}");
            if (x.Data.Length == 0) rep.Add("Instruments without a sample; their notes are silent", $"instrument {number + 1}");
            return x;
        }

        static (short[], bool) Wave(byte[] b, int number)
        {
            int ch = 1, bits = 16;
            if (b.Length < 44 || Encoding.ASCII.GetString(b, 0, 4) != "RIFF") throw new ModuleException($"The sample of instrument {number + 1} is not a .wav file.");
            for (long o = 12; o + 8 <= b.Length;)
            {
                long n = L(b, (int)o + 4); string id = Encoding.ASCII.GetString(b, (int)o, 4); int d = (int)o + 8;
                if (id == "fmt " && d + 16 <= b.Length) { ch = Math.Clamp(W(b, d + 2), 1, 2); bits = W(b, d + 14); }
                if (id == "data")
                {
                    if (bits != 16) throw new ModuleException($"The sample of instrument {number + 1} is not 16 bit.");
                    int f = (int)(Math.Min(n, b.Length - d) / (2 * ch)); var s = new short[f];
                    for (int i = 0; i < f; i++) s[i] = ch == 1 ? (short)W(b, d + 2 * i) : (short)(((short)W(b, d + 4 * i) + (short)W(b, d + 4 * i + 2)) / 2);
                    return (s, ch == 2);
                }
                o += 8 + n + (n & 1);
            }
            return (Array.Empty<short>(), false);
        }

        static int Number(string name, string before, string after)
            => name.StartsWith(before, StringComparison.OrdinalIgnoreCase) && name.EndsWith(after, StringComparison.OrdinalIgnoreCase) && name.Length > before.Length + after.Length
               && new string(name.Substring(before.Length, name.Length - before.Length - after.Length).TakeWhile(char.IsAsciiDigit).ToArray()) is var s && int.TryParse(s, out int n) ? n : -1;

        // The scales of volume before firmware 1.1.18 and 1.3.2, in the firmware's own steps.
        static int From1117(int v) => Rescale(v, -19.8f, 0, -24, 24);
        static int From1300(int v) => Rescale(v, -24, 24, -12, 12);
        static int Rescale(int v, float a, float b, float c, float d)      // in single precision, as many values land halfway between two steps
        {
            if (v <= 0) return 0;
            float db = (float)((float)((float)(v - 1f) * (float)(b - a)) / 99f) + a, r = (float)((float)((float)(db - c) * 99f) / (float)(d - c)) + 1f; if (r > 0) r += 0.5f;
            return (int)Math.Clamp(r, 1f, 100f);
        }

        static int W(byte[] b, int o) => o + 1 < b.Length ? b[o] | b[o + 1] << 8 : 0;
        static long L(byte[] b, int o) => (uint)(W(b, o) | W(b, o + 2) << 16);
        static float F(byte[] b, int o) => o + 4 <= b.Length && BitConverter.ToSingle(b, o) is var f && float.IsFinite(f) ? f : 0;
        static string Text(byte[] b, int o, int n) => new(b.Skip(o).Take(n).TakeWhile(c => c != 0).Select(c => c is >= 32 and < 127 ? (char)c : ' ').ToArray());
    }
}
