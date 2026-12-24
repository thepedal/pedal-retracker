// SPDX-License-Identifier: GPL-3.0-or-later
// The song model every reader fills in, and the notes made along the way.
using System;
using System.Collections.Generic;
using System.Linq;

namespace PedalReTracker
{
    /// <summary>A file that can't be converted; the message is meant for the user.</summary>
    public sealed class ModuleException : Exception { public ModuleException(string m) : base(m) { } }

    /// <summary>One channel on one row.  Commands keep the module's own numbers.</summary>
    public struct Cell
    {
        public int Note;        // semitones from C-0, plus 1; 0 = none; 255 = off
        public int Ins;         // 1-based; 0 = none
        public int Cmd, Arg, Cmd2, Arg2;
        public bool HasVol, HasPan;
        public int Vol; public double Pan;      // volume column, 0-64 (.xm, .it: its byte as in the file); -1 left to 1 right
        public bool VolSet, PanSet; public int VolTo;     // .it, while converting: a volume or pan that comes with the instrument
        public bool HasCmd => Cmd != 0 || Arg != 0;
        public bool Empty => Note == 0 && Ins == 0 && !HasCmd && !HasVol && Cmd2 == 0;
    }

    public sealed class Sample
    {
        public string Name = "";
        public short[] Data = Array.Empty<short>();
        public int Volume = 64;             // 0-64
        public int Rate;                    // Hz at C-4 (Scream Tracker); 0 = an Amiga sample, by Finetune
        public int Root = 65;               // the note, in Buzz numbers, that plays at Rate
        public int AmigaRoot = 33;          // the same for an Amiga sample: the note with the period 428
        public int Pan = 128, Relative;     // .xm: 0-255; semitones
        // .it: global volume 0-64, pan 0-64 (-1 = none), a loop until the note-off, auto-vibrato
        public int GlobalVolume = 64, DefPan = -1, SusStart, SusEnd, VibRate, VibDepth, VibSweep, VibType; public bool SusPing;
        public double Finetune;             // 1/8 semitones, -8 to 7
        public int LoopStart, LoopLength;   // frames; LoopLength 0 = no loop
        public bool PlayWholeFirst;         // ProTracker: a loop from 0 starts after one full pass
    }

    public enum Kind { Mod, S3m, Xm, It, Med, Poly }

    public sealed class Module
    {
        public const int Skip = -1, End = -2;   // markers among the positions
        public Kind Kind;
        public string Title = "", Format = "";
        public int Channels, Speed = 6, Restart; public double Tempo = 125;
        public PolySong Poly;                   // Polyend Tracker
        public bool FastTracker;                // made on a PC: no Amiga pitch limits
        public bool VBlank;                     // every F command is a speed; the tempo stays at 125
        public List<Cell[,]> Patterns = new();  // [row, channel]
        public List<int> Orders = new();
        public List<Sample> Samples = new();
        public List<Instrument> Instruments = new();    // .xm; Samples is then filled by the converter, one per wave
        public bool Linear;                     // .xm: linear, not Amiga, periods
        public double[] Pan;                    // -1 left, 0 centre, 1 right
        public bool[] Off;                      // channels that are switched off
        public double GlobalVolume = 64;        // 0-64
        // .it
        public List<ItInstrument> ItInstruments = new(); public bool UseInstruments, OldEffects, CompatG; public int[] ChannelVolume, Macro, FixedMacro; public List<string> SampleNames = new();
        public bool FastSlides;                 // volume slides run on the first tick too; OctaMED: all slides
        // OctaMED.  Its notes stay as in the file: 1 = the period 856.
        public List<MedInstrument> MedInstruments = new(); public Dictionary<int, List<(int cmd, int arg)[,]>> Pages = new();      // the command pages after the first
        public List<int> SectionStart = new(); public Func<int, double> MedTempo; public int Version, MmdVersion; public bool HexVolume, Mixed;
    }

    /// <summary>What was dropped or approximated, grouped, with the first place each happened.</summary>
    public sealed class Report
    {
        readonly Dictionary<string, (int n, string first)> _d = new();
        readonly List<string> _order = new();
        public void Add(string what, string where = null)
        {
            if (_d.TryGetValue(what, out var x)) _d[what] = (x.n + 1, x.first);
            else { _d[what] = (1, where); _order.Add(what); }
        }
        public void AddAll(Report o) { foreach (var w in o._order) { _d[w] = o._d[w]; _order.Add(w); } }
        public IEnumerable<string> Lines => _order.Select(w =>
        {
            var (n, first) = _d[w];
            return first == null ? w : n == 1 ? $"{w} ({first})" : $"{w} ({n} times, first at {first})";
        });
        public bool Any => _order.Count > 0;
    }
}
