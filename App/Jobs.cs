// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 thepedal
//
// Pedal ReTracker's window - the list of modules and the work on it.  Nothing here
// knows about the window: one thread reads and converts, and Changed says when
// there is something new to show.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace PedalReTracker.App
{
    internal enum State { Waiting, Ready, Saved, Failed }

    /// <summary>What is known of one module.  Never changed: a new one takes its place.</summary>
    internal sealed record Item(string Path, State State = State.Waiting, string Title = "", string Kind = "", string Length = "", string[] Facts = null, string[] Notes = null, string Song = null, string Error = null)
    {
        public string Name => Files.IsProject(Path) ? Files.SongName(Path) : System.IO.Path.GetFileName(Path);
        public bool Polyend => Files.IsProject(Path) || Kind == "POLY";
    }

    internal sealed class Choices
    {
        public Layout Layout = Layout.Track; public Sound Sound = Sound.Clean; public int Width = 100;
        public bool ModuleLoop, Overwrite, UseFolder, Effects = true; public bool? VBlank; public string Folder = "", ReBuzz = "";

        public Options Options => new Options { Layout = Layout, Sound = Sound, Separation = Width, ModuleLoop = ModuleLoop, VBlank = VBlank, Effects = Effects };
        public string OutFolder => UseFolder && Folder.Length > 0 ? Folder : null;
        public Choices Copy() => (Choices)MemberwiseClone();

        // ── Kept between sessions, as lines of key=value ─────────────────────
        public static string DefaultFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pedal ReTracker", "settings.txt");

        public static Choices Load(string file)
        {
            var c = new Choices();
            try
            {
                foreach (var line in File.ReadAllLines(file))
                {
                    int at = line.IndexOf('='); if (at < 0) continue;
                    string v = line.Substring(at + 1).Trim();
                    switch (line.Substring(0, at).Trim())
                    {
                        case "Layout": if (Enum.TryParse<Layout>(v, out var l) && Enum.IsDefined(l)) c.Layout = l; break;
                        case "Sound":  if (Enum.TryParse<Sound>(v, out var s) && Enum.IsDefined(s)) c.Sound = s; break;
                        case "Width":  if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int w)) c.Width = Math.Clamp(w, 0, 100); break;
                        case "ModuleLoop": c.ModuleLoop = v == "True"; break;
                        case "Overwrite":  c.Overwrite = v == "True"; break;
                        case "UseFolder":  c.UseFolder = v == "True"; break;
                        case "Effects":    c.Effects = v != "False"; break;
                        case "VBlank": c.VBlank = v == "True" ? true : v == "False" ? false : null; break;
                        case "Folder": c.Folder = v; break;
                        case "ReBuzz": c.ReBuzz = v; break;
                    }
                }
            }
            catch { }                       // none yet, or not readable: start with the usual ones
            if (c.Folder.Length == 0) c.UseFolder = false;
            return c;
        }

        public void Save(string file)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllLines(file, new[]
                {
                    "Layout=" + Layout, "Sound=" + Sound, "Width=" + Width.ToString(CultureInfo.InvariantCulture), "ModuleLoop=" + ModuleLoop, "Overwrite=" + Overwrite,
                    "UseFolder=" + UseFolder, "Effects=" + Effects, "VBlank=" + (VBlank?.ToString() ?? "Auto"), "Folder=" + Folder, "ReBuzz=" + ReBuzz,
                });
            }
            catch { }
        }
    }

    internal sealed class Jobs : IDisposable
    {
        public const int MaxFiles = 2000;

        readonly object _lock = new object();
        readonly List<Item> _items = new();
        readonly Queue<string[]> _found = new();                    // dropped, still to be looked through
        readonly Queue<string> _convert = new();
        readonly HashSet<string> _stale = new(StringComparer.OrdinalIgnoreCase);     // read with other choices
        readonly Thread _thread;
        Choices _choices, _convertWith;
        string _look;                                               // the chosen module: it comes first
        int _total, _done, _failed; bool _stop, _quit;

        /// <summary>Called from any thread, without a lock.</summary>
        public event Action Changed;

        public Jobs(Choices c)
        {
            _choices = c.Copy();
            _thread = new Thread(Run) { IsBackground = true, Name = "Pedal ReTracker" };
            _thread.Start();
        }

        public Item[] Items { get { lock (_lock) return _items.ToArray(); } }
        public bool Busy { get { lock (_lock) return _convert.Count > 0 || _convertWith != null; } }
        public bool Searching { get; private set; }
        /// <summary>Of the last or present run: songs asked for, finished and failed.</summary>
        public (int total, int done, int failed) Progress { get { lock (_lock) return (_total, _done, _failed); } }
        public string Message { get; private set; } = "";

        public void Add(params string[] paths)
        {
            if (paths == null || paths.Length == 0) return;
            lock (_lock) { _found.Enqueue(paths); Monitor.PulseAll(_lock); }
        }

        public void Remove(string path) { lock (_lock) { _items.RemoveAll(i => Same(i.Path, path)); } Changed?.Invoke(); }
        public void Clear() { lock (_lock) { _items.Clear(); _stale.Clear(); _found.Clear(); if (_convertWith == null && _convert.Count == 0) _total = _done = _failed = 0; } Message = ""; Changed?.Invoke(); }

        /// <summary>New choices, or another chosen module: what is shown of it is worked out again.</summary>
        public void Look(string path, Choices c)
        {
            lock (_lock)
            {
                var o = _choices; _choices = c.Copy(); _look = path;
                if (o.Layout != c.Layout || o.Sound != c.Sound || o.Width != c.Width || o.ModuleLoop != c.ModuleLoop || o.VBlank != c.VBlank || o.Effects != c.Effects)
                    foreach (var i in _items) if (i.State != State.Waiting) _stale.Add(i.Path);
                Monitor.PulseAll(_lock);
            }
        }

        public void Convert(IEnumerable<string> paths, Choices c)
        {
            lock (_lock)
            {
                if (_convert.Count > 0 || _convertWith != null) return;
                foreach (var p in paths) _convert.Enqueue(p);
                if (_convert.Count == 0) return;
                _convertWith = c.Copy(); _total = _convert.Count; _done = _failed = 0; _stop = false;
                Monitor.PulseAll(_lock);
            }
            Message = ""; Changed?.Invoke();
        }

        public void Stop() { lock (_lock) { _stop = true; _convert.Clear(); } }

        public void Dispose() { lock (_lock) { _quit = true; _convert.Clear(); Monitor.PulseAll(_lock); } _thread.Join(3000); }

        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        // ── The thread ───────────────────────────────────────────────────────
        void Run()
        {
            while (true)
            {
                string[] found = null; string path = null; Choices with = null; bool save = false;
                lock (_lock)
                {
                    while (true)
                    {
                        if (_quit) return;
                        if (_convert.Count > 0) { path = _convert.Dequeue(); with = _convertWith; save = true; break; }
                        if (_convertWith != null)
                        {
                            Message = (_done == 1 && _failed == 0 && _total == 1 ? "1 song saved." : $"{_done} of {_total} saved.") + (_failed > 0 ? $" {_failed} couldn't be converted." : "") + (_stop ? " Stopped." : "");
                            _convertWith = null; break;
                        }
                        if (_found.Count > 0) { found = _found.Dequeue(); break; }
                        path = _items.FirstOrDefault(i => _look != null && Same(i.Path, _look) && (i.State == State.Waiting || _stale.Contains(i.Path)))?.Path ?? _items.FirstOrDefault(i => i.State == State.Waiting)?.Path;
                        if (path != null) { with = _choices; break; }
                        Monitor.Wait(_lock);
                    }
                    if (path != null) _stale.Remove(path);
                }
                if (found != null) Find(found);
                else if (path != null) Work(path, with, save);
                Changed?.Invoke();
            }
        }

        void Find(string[] paths)
        {
            Searching = true; Changed?.Invoke();
            var l = new List<string>(); int others = 0; string why = null;
            // Folders with all that is in them; a file named by hand is tried whatever it is called.
            var all = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System };
            foreach (var p in paths)
            {
                try
                {
                    if (Directory.Exists(p)) l.AddRange(Directory.EnumerateFiles(p, "*", all).Where(Files.IsModule).Take(MaxFiles + 1).OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
                    else if (File.Exists(p) && !p.EndsWith(".bmxml", StringComparison.OrdinalIgnoreCase)) l.Add(Path.GetFullPath(p));
                    else others++;
                }
                catch (Exception e) { why = e.Message; }
            }
            int added = 0; bool full = false;
            lock (_lock)
            {
                var have = new HashSet<string>(_items.Select(i => i.Path), StringComparer.OrdinalIgnoreCase);
                foreach (var p in l)
                {
                    if (!have.Add(p)) continue;
                    if (_items.Count >= MaxFiles) { full = true; break; }
                    _items.Add(new Item(p)); added++;
                }
            }
            Message = why ?? (full ? $"The list holds {MaxFiles} modules; the rest were left out." : added > 0 ? "" : others > 0 ? "That isn't a module." : l.Count > 0 ? "Already in the list." : "No modules found there.");
            Searching = false;
        }

        void Work(string path, Choices c, bool save)
        {
            Item n; bool ok = false;
            var old = Items.FirstOrDefault(i => Same(i.Path, path));
            try
            {
                if (new FileInfo(path).Length > 256 << 20) throw new ModuleException("This file is far too large for a module.");
                var r = Converter.Convert(Files.Load(path), c.Options);
                string song = save ? Files.Save(r, path, c.OutFolder, c.Overwrite) : old?.Song;
                var len = TimeSpan.FromSeconds(r.Flat.Seconds); var s = r.Song;
                var facts = new List<string>
                {
                    $"{r.Module.Format}, {r.Module.Channels} channels",
                    $"{s.Length} rows, BPM {s.Bpm}, TPB {s.Tpb}{(r.Flat.SpeedVaries || r.Flat.TempoVaries ? ", tempo changes" : "")}, {s.Waves.Count} waves",
                    s.Machines.Count == 1 ? $"One Pedal Tracker, {s.Machines[0].Patterns.Count} patterns"
                        : $"{s.Machines.Count} Pedal Trackers: {string.Join(", ", s.Machines.Take(8).Select(m => m.Name))}{(s.Machines.Count > 8 ? " and more" : "")}" + (s.Effects.Count > 0 ? ", and " + string.Join(" and ", s.Effects.Select(e => e.Library)) : ""),
                };
                n = new Item(path, song != null ? State.Saved : State.Ready, r.Module.Title, r.Module.Kind.ToString().ToUpperInvariant(), $"{(int)len.TotalMinutes}:{len.Seconds:00}", facts.ToArray(), r.Report.Lines.Select(Say).ToArray(), song);
                ok = true;
            }
            catch (Exception e) { n = new Item(path, State.Failed, Error: e is ModuleException or IOException or UnauthorizedAccessException ? e.Message : "This file can't be converted: " + e.Message, Song: old?.Song); }
            lock (_lock)
            {
                int at = _items.FindIndex(i => Same(i.Path, path));
                if (at >= 0) _items[at] = n;
                if (save) { if (ok) _done++; else _failed++; }
            }
        }

        // The converter's notes speak of command line options; here they are buttons.
        internal static string Say(string s) => s
            .Replace("With --separation under 100", "With less than the full stereo width")
            .Replace("(--loop module changes that)", "(\"Loop as the module does\" changes that)")
            .Replace("(--timing cia turns this off)", "(\"Tempo\" turns this off)")
            .Replace("with --layout channel", "with one machine for each channel").Replace("With --layout channel", "With one machine for each channel");
    }
}
