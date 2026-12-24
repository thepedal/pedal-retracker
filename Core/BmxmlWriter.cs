// SPDX-License-Identifier: GPL-3.0-or-later
// Writes the .bmxml ReBuzz loads.  Pattern data goes into one hidden Modern
// Pattern Editor per machine, as ReBuzz saves it.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace PedalReTracker
{
    static class BmxmlWriter
    {
        sealed record P(bool Track, string Type, string Name, string Desc, int Min, int Max, int No, int Def, string Flags);

        static readonly P[] Tracker = Load("PedalTracker.layout.txt");
        static readonly Dictionary<string, P[]> Effects = new() { ["Pedal Hallverb"] = Load("PedalHallverb.layout.txt"), ["Pedal Dly PCM41"] = Load("PedalDlyPCM41.layout.txt") };
        static P[] Load(string file)
        {
            using var r = new StreamReader(typeof(BmxmlWriter).Assembly.GetManifestResourceStream(file));
            return r.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r').Split('|')).Select(a =>
                new P(a[0] == "T", a[1], a[2], a[3], int.Parse(a[4]), int.Parse(a[5]), int.Parse(a[6]), int.Parse(a[7]), a[8])).ToArray();
        }

        internal static int GlobalIndex(string name) => Array.FindIndex(Tracker, p => !p.Track && p.Name == name);

        static readonly P[] MasterP =
        {
            new(false, "Word", "Volume", "Master Volume (0=0 dB, 4000=-80 dB)", 0, 16384, 65535, 0, "State"),
            new(false, "Word", "BPM", "Beats Per Minute (10-200 hex)", 10, 512, 65535, 126, "State"),
            new(false, "Byte", "TPB", "Ticks Per Beat (1-20 hex)", 1, 32, 255, 4, "State"),
        };
        static readonly P[] InputP =
        {
            new(false, "Word", "Amp", "Amp (0=0%, 4000=100%, FFFE=~400%)", 0, 65534, 0, 16384, "State"),
            new(false, "Word", "Pan", "Pan (0=Left, 4000=Center, 8000=Right)", 0, 32768, 0, 16384, "State"),
        };
        static readonly P[] EditorP = { new(false, "Switch", "Dummy", "Dummy", 0, 1, 255, 0, "State") };

        // Names are stored the way XmlConvert.EncodeName writes them.
        static string Enc(string s) => string.Concat(s.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' ? c.ToString() : $"_x{(int)c:X4}_"));
        static string Esc(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        static string EditorName(int i) => $"_x0001_pe{i}";

        public static byte[] Write(OutSong s, string songName)
        {
            var b = new StringBuilder(); int ind = 0;
            void W(string x) => b.Append(' ', ind * 2).Append(x).Append("\r\n");
            void Open(string t) { W($"<{t}>"); ind++; }
            void Close(string t) { ind--; W($"</{t}>"); }
            void El(string t, object v) { var x = System.Convert.ToString(v, CultureInfo.InvariantCulture); W(x == "" ? $"<{t} />" : $"<{t}>{x}</{t}>"); }

            void Group(string type, P[] ps, int tracks, Func<P, int, int> value)
            {
                Open("ParameterGroup"); El("Type", type);
                if (ps.Length == 0) W("<Parameters />");
                else
                {
                    Open("Parameters");
                    foreach (var p in ps)
                    {
                        Open("Parameter");
                        if (tracks == 0) W("<Values />");
                        else
                        {
                            Open("Values");
                            for (int t = 0; t < tracks; t++) { Open("Value"); El("Track", t); El("Value", value(p, t)); Close("Value"); }
                            Close("Values");
                        }
                        El("Type", p.Type); El("Name", Enc(p.Name)); El("Description", Enc(p.Desc)); El("MinValue", p.Min); El("MaxValue", p.Max);
                        El("NoValue", p.No); El("Flags", p.Flags); El("DefValue", p.Def);
                        Close("Parameter");
                    }
                    Close("Parameters");
                }
                El("TrackCount", tracks); Close("ParameterGroup");
            }
            void Tail(string type, double x, double y, int latency = 0)
            {
                W("<Attributes />"); El("Type", type); El("X", x); El("Y", y); El("IsMuted", "false"); El("MIDIInputChannel", -1); El("OverrideLatency", latency);
                El("OversampleFactor", 1); El("IsWireless", "false"); El("BaseOctave", 4); El("ParameterWindowVisible", "false"); El("GUIWindowVisible", "false"); El("IsBypassed", "false");
            }
            void Patterns(OutMachine m)
            {
                if (m == null || m.Patterns.Count == 0) { W("<Patterns />"); return; }
                Open("Patterns");
                foreach (var p in m.Patterns.OrderBy(p => p.Name, StringComparer.Ordinal)) { Open("Pattern"); El("Name", p.Name); El("Length", p.Length); W("<Columns />"); Close("Pattern"); }
                Close("Patterns");
            }
            void Editor(int i, byte[] data)
            {
                Open("Machine"); El("Library", "Modern Pattern Editor"); El("Data", System.Convert.ToBase64String(data)); El("Name", EditorName(i)); Patterns(null);
                Open("ParameterGroups"); Group("Input", InputP, 0, null); Group("Global", EditorP, 1, (p, t) => 0); Group("Track", Array.Empty<P>(), 0, null); Close("ParameterGroups");
                Tail("Generator", 0, 0); Close("Machine");
            }

            var glob = Tracker.Where(p => !p.Track).ToArray(); var trk = Tracker.Where(p => p.Track).ToArray();
            W("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
            Open($"ReBuzzSong xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\" Name=\"{Esc(songName).Replace("\"", "&quot;")}\" Build=\"1850\" BuildString=\"ReBuzz Build 1850\"");
            W("<SubSenctions />"); Open("Machines");

            Open("Machine"); El("Library", "Master"); El("EditorMachine", EditorName(1)); El("Name", "Master"); Patterns(s.Master);
            Open("ParameterGroups");
            var toMaster = s.Machines.Select(m => (m.Amp, m.Pan)).Concat(s.Effects.Select(e => (e.Amp, Pan: 16384))).ToArray();
            Group("Input", InputP, toMaster.Length, (p, t) => p.Name == "Amp" ? toMaster[t].Amp : toMaster[t].Pan);
            Group("Global", MasterP, 1, (p, t) => p.Name == "BPM" ? s.Bpm : p.Name == "TPB" ? s.Tpb : 0);
            Group("Track", Array.Empty<P>(), 0, null);
            Close("ParameterGroups"); Tail("Master", 0, 0); Close("Machine");
            Editor(1, Blob("Master", s.Master.Patterns, 3, 0, 0));

            for (int i = 0; i < s.Machines.Count; i++)
            {
                var m = s.Machines[i]; int n = m.Channels.Length;
                foreach (var k in m.Globals.Keys) if (!glob.Any(p => p.Name == k)) throw new InvalidOperationException("Pedal Tracker has no parameter " + k);
                Open("Machine"); El("Library", "Pedal Tracker"); El("Data", m.Data); El("EditorMachine", EditorName(i + 2)); El("Name", Enc(m.Name)); Patterns(m);
                Open("ParameterGroups"); Group("Input", InputP, 0, null);
                Group("Global", glob, 1, (p, t) => m.Globals.TryGetValue(p.Name, out int v) ? v : p.Def);
                Group("Track", trk, n, (p, t) => p.Type == "Note" ? 0 : p.Name == "Pan" && m.TrackPan != null ? m.TrackPan[t] : p.Def);        // a stored note would sound on load
                Close("ParameterGroups"); Tail("Generator", m.X, m.Y); Close("Machine");
                Editor(i + 2, Blob(m.Name, m.Patterns, glob.Length, n, trk.Length));
            }
            // Effects have an empty pattern, as ReBuzz gives a new machine.
            for (int i = 0; i < s.Effects.Count; i++)
            {
                var e = s.Effects[i]; var ps = Effects[e.Library]; int ed = s.Machines.Count + 2 + i; var rest = new OutMachine { Name = e.Name, Patterns = { new OutPattern { Name = "00", Length = 16 } } };
                foreach (var k in e.Globals) if (!ps.Any(p => p.Name == k.Key && k.Value >= p.Min && k.Value <= p.Max)) throw new InvalidOperationException($"{e.Library}: {k.Key} = {k.Value}");
                Open("Machine"); El("Library", e.Library); El("Data", "AgAAAAA="); El("EditorMachine", EditorName(ed)); El("Name", Enc(e.Name)); Patterns(rest);
                Open("ParameterGroups"); Group("Input", InputP, e.Inputs.Count, (p, t) => p.Name == "Amp" ? e.Inputs[t].amp : e.Inputs[t].pan);
                Group("Global", ps, 1, (p, t) => e.Globals.TryGetValue(p.Name, out int v) ? v : p.Def); Group("Track", Array.Empty<P>(), 0, null);
                Close("ParameterGroups"); Tail("Effect", e.X, e.Y, -1); Close("Machine");
                Editor(ed, Blob(e.Name, rest.Patterns, ps.Length, 0, 0));
            }
            Close("Machines"); W("<MachineGroup />");

            Open("Sequences");
            foreach (var m in s.Machines.Prepend(s.Master))
            {
                Open("Sequence"); Open("Events");
                foreach (var e in m.Sequence) { Open("Event"); El("Time", e.start); El("Type", "PlayPattern"); El("Span", e.length); El("Pattern", e.pattern); Close("Event"); }
                Close("Events"); El("Machine", Enc(m.Name)); El("IsDisabled", "false"); Close("Sequence");
            }
            Close("Sequences");

            Open("Waves");
            foreach (var w in s.Waves)
            {
                var raw = new byte[w.Data.Length * 4];
                for (int i = 0; i < w.Data.Length; i++) BitConverter.TryWriteBytes(raw.AsSpan(i * 4), (float)w.Data[i]);
                Open("Wave"); El("Name", Esc(w.Name)); El("Index", w.Index - 1); Open("Layers"); Open("Layer");
                El("Path", ""); El("RootNote", w.Root); El("LoopStart", w.LoopStart); El("LoopEnd", w.LoopEnd); El("ChannelCount", 1); El("Format", "Int16");
                El("SampleCount", w.Data.Length); El("SampleRate", w.Rate); El("Samples", System.Convert.ToBase64String(raw));
                Close("Layer"); Close("Layers"); El("Volume", w.Volume);
                W(w.Loop ? "<Flags>Loop</Flags>" : "<Flags></Flags>"); El("FileName", ""); Close("Wave");
            }
            Close("Waves");

            Open("MachineConnections");
            void Con(string src, int amp, int pan, string to = "Master")
            {
                Open("MachineConnection"); El("Source", src); El("Destination", to); El("Amp", amp); El("Pan", pan); El("SourceChannel", 0); El("DestinationChannel", 0);
                foreach (var x in new[] { "SourceChannels", "DestinationChannels" }) { Open(x); El("int", 0); Close(x); }
                Close("MachineConnection");
            }
            Con(EditorName(1), 16384, 16384);
            for (int i = 0; i < s.Machines.Count; i++) { Con(Enc(s.Machines[i].Name), s.Machines[i].Amp, s.Machines[i].Pan); Con(EditorName(i + 2), 16384, 16384); }
            for (int i = 0; i < s.Effects.Count; i++)
            {
                var e = s.Effects[i]; foreach (var x in e.Inputs) Con(Enc(x.from.Name), x.amp, x.pan, Enc(e.Name));
                Con(Enc(e.Name), e.Amp, 16384); Con(EditorName(s.Machines.Count + 2 + i), 16384, 16384);
            }
            Close("MachineConnections");

            El("InfoText", Esc(s.Info).Replace("\n", "&#xD;\n"));
            El("LoopStart", s.LoopStart); El("LoopEnd", s.Length); El("SongEnd", s.Length); El("Speed", 0); El("Looping", s.Loops ? "true" : "false");
            Close("ReBuzzSong");
            return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(b.ToString())).ToArray();
        }

        // The Modern Pattern Editor's own format: global columns once, then the
        // track columns for each track; four rows to a beat.
        static byte[] Blob(string machine, List<OutPattern> pats, int globals, int tracks, int perTrack)
        {
            using var ms = new MemoryStream(); using var w = new BinaryWriter(ms);
            void Str(string x) { w.Write(Encoding.Latin1.GetBytes(x)); w.Write((byte)0); }
            w.Write((byte)0xFF); w.Write((byte)1); w.Write(0); w.Write(pats.Count);
            foreach (var p in pats.OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                int beats = (p.Length + 3) / 4;
                Str(p.Name); w.Write(beats); w.Write(4); w.Write(globals + tracks * perTrack);
                void Col(int col, int track, List<(int row, int value)> ev)
                {
                    Str(machine); w.Write(col); w.Write(track); w.Write((byte)0); w.Write(ev?.Count ?? 0);
                    if (ev != null) foreach (var (r, v) in ev) { w.Write(r * 240); w.Write(v); }
                    for (int i = 0; i < beats; i++) w.Write(4);
                }
                for (int c = 0; c < globals; c++) Col(c, 0, p.Events.GetValueOrDefault((-1, c)));
                for (int t = 0; t < tracks; t++) for (int c = 0; c < perTrack; c++) Col(globals + c, t, p.Events.GetValueOrDefault((t, c)));
            }
            w.Flush(); var a = ms.ToArray(); BitConverter.TryWriteBytes(a.AsSpan(2), a.Length); return a;
        }
    }
}
