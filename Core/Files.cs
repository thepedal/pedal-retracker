// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;

namespace PedalReTracker
{
    /// <summary>File names: which files are modules, and where their songs go.  Shared by the command line and the window.</summary>
    public static class Files
    {
        static readonly string[] Ends = { ".mod", ".s3m", ".xm", ".it", ".med", ".mmd0", ".mmd1", ".mmd2", ".mmd3", ".mmdc" };
        static readonly string[] Starts = { "mod.", "med." };       // Amiga files start with it

        public static bool IsModule(string path)
        {
            var n = Path.GetFileName(path);
            if (IsProject(path)) return true;
            return Ends.Any(e => n.EndsWith(e, StringComparison.OrdinalIgnoreCase)) || Starts.Any(s => n.StartsWith(s, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>A Polyend Tracker project, by its project.mt.  Its folder gives the song its name.</summary>
        public static bool IsProject(string path) => Path.GetFileName(path).Equals("project.mt", StringComparison.OrdinalIgnoreCase);

        /// <summary>What the converter reads: the file, or a Polyend Tracker project's folder packed into one.</summary>
        public static byte[] Load(string path) => PolyReader.Pack(path) ?? File.ReadAllBytes(path);

        public static string SongName(string path)
        {
            if (IsProject(path)) return Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(path))) is { Length: > 0 } d ? d : "project";
            var n = Path.GetFileName(path);
            return Starts.Any(s => n.StartsWith(s, StringComparison.OrdinalIgnoreCase)) ? n.Substring(4) : Path.GetFileNameWithoutExtension(n);
        }

        /// <summary>Writes the song next to its module, or in a folder.  Without overwrite a number is added to a name that is taken.  Returns the path.</summary>
        public static string Save(Result res, string module, string folder, bool overwrite)
        {
            string name = SongName(module), stem = name;
            folder ??= Path.GetDirectoryName(Path.GetFullPath(module));
            Directory.CreateDirectory(folder);
            string to = Path.Combine(folder, stem + ".bmxml");
            for (int i = 2; !overwrite && File.Exists(to); i++) to = Path.Combine(folder, (stem = $"{name}_{i}") + ".bmxml");
            // By way of another file, so that a song is never left half written.
            string part = to + ".part";
            try { File.WriteAllBytes(part, res.Bytes(stem)); File.Move(part, to, true); }
            catch { try { File.Delete(part); } catch { } throw; }
            return to;
        }
    }
}
