// SPDX-License-Identifier: GPL-3.0-or-later
// The Polyend Tracker's reverb and delay, played by Pedal Hallverb and Pedal Dly PCM41.
//
// The delay is the same kind of delay, so its settings carry over.  The reverbs are different designs: the
// settings for Pedal Hallverb come from a table (PedalHallverb.fit.txt) made by measuring both and choosing the
// decay, damping, high cut and level that come closest to the Tracker's in seven bands from 125 Hz to 14 kHz.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace PedalReTracker
{
    public static partial class Converter
    {
        // One row for each measured setting: size|damping|diffusion|decay|damping|damp freq|wet high cut|level in dB
        static readonly double[][] Fit = LoadFit();
        static double[][] LoadFit()
        {
            using var r = new StreamReader(typeof(Converter).Assembly.GetManifestResourceStream("PedalHallverb.fit.txt"));
            return r.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('|').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray()).ToArray();
        }

        // Between measured settings, a mix of the eight around it.
        static double[] FitAt(double size, double damp, double diffusion)
        {
            var at = new[] { size, damp, diffusion }; var sides = new (double v, double w)[3][];
            for (int k = 0; k < 3; k++)
            {
                var axis = Fit.Select(r => r[k]).Distinct().OrderBy(v => v).ToArray(); double x = double.IsNaN(at[k]) ? 0.5 : Math.Clamp(at[k], axis[0], axis[^1]);
                int i = Math.Clamp(Array.FindLastIndex(axis, v => v <= x), 0, axis.Length - 2); double t = (x - axis[i]) / (axis[i + 1] - axis[i]);
                sides[k] = new[] { (axis[i], 1 - t), (axis[i + 1], t) };
            }
            var sum = new double[5];
            foreach (var a in sides[0]) foreach (var b in sides[1]) foreach (var c in sides[2])
            {
                double w = a.w * b.w * c.w; if (w == 0) continue; var row = Fit.First(r => r[0] == a.v && r[1] == b.v && r[2] == c.v);
                for (int k = 0; k < 5; k++) sum[k] += w * row[3 + k];
            }
            return sum;
        }

        static double SendGain(int send) => send <= 0 ? 0 : Math.Pow(10, (send - 100) * 0.02);        // 100 is as loud as the dry sound, each 10 less is 4 dB quieter

        static OutEffect MakeReverb(PolySong q)
        {
            var f = FitAt(q.Reverb[0], q.Reverb[1], q.Reverb[3]); double level = Math.Pow(10, f[4] / 20), amp = Math.Max(1, level); int R(double v, int lo, int hi) => Math.Clamp((int)Math.Round(v), lo, hi);
            // The Tracker lets a fifth of the plain sound through.  The Hallverb starts 6 ms late by itself.
            return new OutEffect
            {
                Library = "Pedal Hallverb", Name = "Reverb", X = -0.35, Y = -0.27, Amp = R(16384 * amp, 0, 65534),
                Globals = {
                    ["Pre Delay"] = R((double.IsNaN(q.Reverb[2]) ? 0.5 : Math.Clamp(q.Reverb[2], 0, 1)) * 5000 / 44.1 - 6, 0, 500), ["Decay"] = R(f[0], 0, 100), ["Damping"] = R(f[1], 0, 100), ["Damp Freq"] = R(f[2], 0, 100), ["Wet High Cut"] = R(f[3], 0, 100),
                    ["Wet Level"] = R(100 * level / amp, 0, 100), ["Dry Level"] = R(20 / amp, 0, 100), ["Diffusion"] = R(q.Reverb[3] / 0.7 * 100, 0, 100),
                    ["Size"] = 42, ["Mod Rate"] = 8, ["Mod Depth"] = 100, ["Low Cut"] = 0, ["Early Mix"] = 0, ["Width"] = 100, ["Bass Mult"] = 10, ["Wet Low Cut"] = 0,
                },
            };
        }

        static readonly double[] DelaySteps = { 8, 6, 4, 3, 2, 1.5, 1, .75, .5, .375, 1 / 3.0, .25, .1875, 1 / 6.0, .125, 1 / 12.0, .0625, 1 / 24.0, .03125 };

        static OutEffect MakeDelay(PolySong q, bool steady, Report rep)
        {
            double steps = q.DelaySync ? DelaySteps[Math.Min(DelaySteps.Length - 1, q.DelayRate)] : 0; bool ticks = steps >= 1 && steps == Math.Floor(steps) && steady;      // a tick is a step
            if (steps > 0 && !steady) rep.Add("The delay keeps the time it has at the project's tempo, as on the Tracker");
            var e = new OutEffect
            {
                Library = "Pedal Dly PCM41", Name = "Delay", X = 0.35, Y = -0.27,
                Globals = {
                    ["Time Mode"] = ticks ? 1 : 0, ["Delay"] = ticks ? (int)steps : Math.Clamp((int)Math.Round(steps > 0 ? steps * 15000 / q.Tempo : q.DelayTime), 1, 3500), ["Feedback"] = Math.Min(99, q.DelayFeedback), ["Mix"] = 100, ["HF Damp"] = 0,
                    ["LFO Rate"] = 0, ["LFO Depth"] = 0, ["Ping Pong"] = q.DelayPingPong ? 1 : 0, ["Filter Type"] = 0,
                },
            };
            if (q.DelayTone < 19000) { var (cutoff, width) = Tone(q.DelayTone); e.Globals["Filter Type"] = 1; e.Globals["Filter Cutoff"] = cutoff; e.Globals["Filter Bandwidth"] = width; }
            return e;
        }

        // The Tracker's delay has a gentle low-pass, 6 dB an octave, on every echo.  The PCM41's is steeper;
        // with a wide bandwidth its first bend comes early and its second late, which is close to the gentle one.
        static (int, int) Tone(int hz)
        {
            var at = Enumerable.Range(0, 25).Select(i => 100 * Math.Pow(160, i / 24.0)).ToArray(); double best = double.MaxValue; int bc = 0, bw = 0;
            var want = at.Select(f => Math.Tan(Math.PI * Math.Min(f, 21000) / 44100) / Math.Tan(Math.PI * hz / 44100.0)).Select(r => -10 * Math.Log10(1 + r * r)).ToArray();
            for (int c = 300; c <= 1000; c += 4) for (int b = 600; b <= 1000; b += 4)
            {
                double fc = Math.Min(20 * Math.Pow(1000, c / 1000.0), 0.45 * 44100), q = Math.Clamp(fc / (10 * Math.Pow(2000, b / 1000.0)), 0.1, 20); if (q > 0.7) continue;
                double sum = 0; foreach (double sr in new[] { 44100.0, 48000.0 })
                {
                    double w0 = 2 * Math.PI * fc / sr, al = Math.Sin(w0) / (2 * q), cw = Math.Cos(w0), top = (1 - cw) / 2;
                    for (int i = 0; i < at.Length; i++)
                    {
                        var z = System.Numerics.Complex.FromPolarCoordinates(1, -2 * Math.PI * at[i] / sr); double db = 20 * Math.Log10(Math.Max(1e-9, (top * (1 + 2 * z + z * z) / (1 + al - 2 * cw * z + (1 - al) * z * z)).Magnitude));
                        sum += (db - want[i]) * (db - want[i]) * Math.Pow(10, want[i] / 20);
                    }
                }
                if (sum < best) { best = sum; bc = c; bw = b; }
            }
            return (bc, bw);
        }

        static void ConnectEffects(Module m, FlatSong f, OutSong song, Placement place, Report rep)
        {
            var q = m.Poly; OutEffect reverb = null, delay = null; double tempo = q.Tempo * PolyReader.PolyTicks / 6; bool steady = f.Sections.All(s => s.Rows.All(r => Math.Abs(r.Tempo - tempo) < 1e-6));
            for (int g = 0; g < place.Groups.Count; g++)
            {
                var from = song.Machines[g]; var (rev, dly) = (place.Groups[g].Rev, place.Groups[g].Dly); int Amp(double k) => (int)Math.Clamp(Math.Round(from.Amp * k), 1, 65534);
                double l = place.Groups[g].L, r = place.Groups[g].R, both = Math.Sqrt(2 / Math.Max(0.1, l * l + r * r)); bool left = r < 0.25;
                if (rev > 0) (reverb ??= MakeReverb(q)).Inputs.Add((from, Amp(SendGain(rev) * q.ReverbGain * both), 16384));
                // The first bounce is on the right, so that is where the sound goes in.  With ReBuzz's Equal Power Panning (on by default) that side stays at full level.
                // Notes that are panned to the left for good go in there instead, as there is next to nothing of them on the right.
                if (dly > 0) (delay ??= MakeDelay(q, steady, rep)).Inputs.Add((from, Amp(SendGain(dly) * q.DelayGain * (q.DelayPingPong ? 1 / Math.Max(0.25, left ? l : r) : both)), !q.DelayPingPong ? 16384 : left ? 0 : 32768));
            }
            foreach (var e in new[] { reverb, delay }) if (e != null) song.Effects.Add(e);
            if (reverb != null) rep.Add("The reverb is Pedal Hallverb, set to the decay, tone and level of the Tracker's; it is another design, so it is close but not the same");
        }
    }
}
