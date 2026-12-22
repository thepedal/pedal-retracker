// usage: RowDump song.mod rows.txt [index.txt]
// Prints every row the flattener plays, "position pattern row seconds", for comparing with another player.
using System; using System.IO; using PedalReTracker;
var rep = new Report(); var f = Flattener.RunGuessing(ModReader.Read(File.ReadAllBytes(args[0]), rep), rep, null);
double t = 0; int n = 0; var idx = new System.Collections.Generic.List<int>(); var o = new StreamWriter(args[1]);
foreach (var s in f.Sections) foreach (var r in s.Rows) { if (!r.Repeat) { idx.Add(n); o.WriteLine(FormattableString.Invariant($"{s.Order} {s.Pattern} {r.Row} {t:0.0000}")); } n++; t += r.Speed * 2.5 / r.Tempo; }
o.WriteLine(FormattableString.Invariant($"end {t:0.0000}")); o.Close();
if (args.Length > 2) File.WriteAllText(args[2], string.Join("\n", idx));     // the ReBuzz row each one became
