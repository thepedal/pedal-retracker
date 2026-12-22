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
        public int Cmd, Arg;
        public bool HasCmd => Cmd != 0 || Arg != 0;
        public bool Empty => Note == 0 && Ins == 0 && !HasCmd;
    }

    public sealed class Sample
    {
        public string Name = "";
        public short[] Data = Array.Empty<short>();
        public int Volume = 64;             // 0-64
        public double Finetune;             // 1/8 semitones, -8 to 7
        public int LoopStart, LoopLength;   // frames; LoopLength 0 = no loop
        public bool PlayWholeFirst;         // ProTracker: a loop from 0 starts after one full pass
    }

    public sealed class Module
    {
        public string Title = "", Format = "";
        public int Channels, Speed = 6, Tempo = 125, Restart;
        public bool FastTracker;                // made on a PC: no Amiga pitch limits
        public bool VBlank;                     // every F command is a speed; the tempo stays at 125
        public List<Cell[,]> Patterns = new();  // [row, channel]
        public List<int> Orders = new();
        public List<Sample> Samples = new();
        public int[] Pan;                       // -1 left, 0 centre, 1 right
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
