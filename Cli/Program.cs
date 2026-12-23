// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PedalReTracker;

static class Program
{
    const string Version = "0.7.0";
    const string Help = @"Pedal ReTracker {0}: turns a tracker module into a ReBuzz song that plays on Pedal Tracker.

  PedalReTracker song.mod [more.s3m ...] [options]
  (reads .mod, .s3m, .xm, .it and OctaMED's .med; or drop such files, or a folder of them, onto PedalReTracker.exe)

  --layout track      one Pedal Tracker for up to 16 channels; its tracks pan themselves (default)
  --layout pan        one Pedal Tracker for each side, or pan position
  --layout channel    one Pedal Tracker for each channel, for mixing and effects
  --sound clean       plain playback (default)
  --sound amiga500    the Amiga 500's converter and filter
  --sound amiga1200   the Amiga 1200's
  --separation 0-100  stereo width: 100 is hard left and right, as on the Amiga (default)
  --timing auto       how to read F20 and up: auto (default), cia (tempo) or vblank (speed)
  --loop song         repeat the whole song (default)
  --loop module       loop where the module does; ReBuzz then never plays the part before it
  --out folder        where to write; default is next to the module
  --overwrite         replace an existing .bmxml; without it a new number is added to the name";

    static int Main(string[] args)
    {
        var o = new Options(); var files = new List<string>(); string outDir = null; bool overwrite = false;
        // Dropped onto the exe: the console window closes with the program, so wait before the end.
        bool dropped = args.Length > 0 && args.All(a => Path.IsPathRooted(a) && (File.Exists(a) || Directory.Exists(a))) && OwnsConsole();
        try
        {
            for (int i = 0; i < args.Length; i++)
            {
                string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException(args[i] + " needs a value.");
                switch (args[i])
                {
                    case "--layout": o.Layout = Next() switch { "track" => Layout.Track, "pan" => Layout.Pan, "channel" => Layout.Channel, var v => throw new ArgumentException($"Unknown layout: {v}") }; break;
                    case "--sound": o.Sound = Next() switch { "clean" => Sound.Clean, "amiga500" => Sound.Amiga500, "amiga1200" => Sound.Amiga1200, var v => throw new ArgumentException($"Unknown sound: {v}") }; break;
                    case "--separation": if (!int.TryParse(Next(), out o.Separation) || o.Separation is < 0 or > 100) throw new ArgumentException("--separation goes from 0 to 100."); break;
                    case "--timing": o.VBlank = Next() switch { "auto" => null, "cia" => false, "vblank" => true, var v => throw new ArgumentException($"Unknown timing: {v}") }; break;
                    case "--loop": o.ModuleLoop = Next() switch { "song" => false, "module" => true, var v => throw new ArgumentException($"Unknown loop: {v}") }; break;
                    case "--out": outDir = Next(); break;
                    case "--overwrite": overwrite = true; break;
                    case "-h": case "--help": Console.WriteLine(Help, Version); return 0;
                    default:
                        if (Directory.Exists(args[i])) files.AddRange(Directory.GetFiles(args[i]).Where(IsMod).OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
                        else if (args[i].StartsWith("--")) throw new ArgumentException("Unknown option: " + args[i]);
                        else files.Add(args[i]);
                        break;
                }
            }
        }
        catch (ArgumentException e) { Console.Error.WriteLine(e.Message); return 2; }
        if (files.Count == 0) { Console.WriteLine(Help, Version); return 2; }

        int bad = 0;
        foreach (var f in files)
        {
            try { One(f, o, outDir, overwrite); }
            catch (Exception e) when (e is ModuleException or IOException or UnauthorizedAccessException) { Console.WriteLine($"{Path.GetFileName(f)}: {e.Message}"); bad++; }
        }
        if (files.Count > 1) Console.WriteLine($"\n{files.Count - bad} of {files.Count} converted.");
        if (dropped) { Console.WriteLine("\nPress a key to close."); Console.ReadKey(true); }
        return bad > 0 ? 1 : 0;
    }

    static bool IsMod(string f)
    {
        var n = Path.GetFileName(f);
        return n.EndsWith(".mod", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".s3m", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".xm", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".it", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".med", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".mmd0", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".mmd1", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".mmd2", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".mmd3", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".mmdc", StringComparison.OrdinalIgnoreCase) || n.StartsWith("med.", StringComparison.OrdinalIgnoreCase) || n.StartsWith("mod.", StringComparison.OrdinalIgnoreCase);   // Amiga files start with it
    }

    static bool OwnsConsole() { try { return OperatingSystem.IsWindows() && !Console.IsInputRedirected && Console.CursorTop == 0; } catch { return false; } }

    static void One(string path, Options o, string outDir, bool overwrite)
    {
        var res = Converter.Convert(File.ReadAllBytes(path), o);
        string name = Path.GetFileName(path);
        name = name.StartsWith("mod.", StringComparison.OrdinalIgnoreCase) || name.StartsWith("med.", StringComparison.OrdinalIgnoreCase) ? name.Substring(4) : Path.GetFileNameWithoutExtension(name);
        outDir ??= Path.GetDirectoryName(Path.GetFullPath(path));
        Directory.CreateDirectory(outDir);
        string stem = name, to = Path.Combine(outDir, stem + ".bmxml");
        for (int i = 2; !overwrite && File.Exists(to); i++) to = Path.Combine(outDir, (stem = $"{name}_{i}") + ".bmxml");
        File.WriteAllBytes(to, res.Bytes(stem));

        var s = res.Song; var len = TimeSpan.FromSeconds(res.Flat.Seconds);
        Console.WriteLine($"{Path.GetFileName(path)} -> {Path.GetFileName(to)}");
        Console.WriteLine($"  {(res.Module.Title.Length > 0 ? res.Module.Title : "(untitled)")}, {res.Module.Format}, {res.Module.Channels} channels, {(int)len.TotalMinutes}:{len.Seconds:00}");
        Console.WriteLine($"  {s.Length} rows, BPM {s.Bpm}, TPB {s.Tpb}{(res.Flat.SpeedVaries || res.Flat.TempoVaries ? ", tempo changes on the Master" : "")}; {s.Waves.Count} waves");
        foreach (var m in s.Machines) Console.WriteLine($"  {m.Name}: channel{(m.Channels.Length > 1 ? "s" : "")} {string.Join(" ", m.Channels.Select(c => c + 1))}, {m.Patterns.Count} patterns");
        foreach (var l in res.Report.Lines) Console.WriteLine("  note: " + l);
    }
}
