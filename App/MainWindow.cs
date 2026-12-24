// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 thepedal
//
// Pedal ReTracker's window: the modules on the left, what to make of them on the right.
//
// Painted in one element, like Pedal Tracker's panel, whose look it shares.  What
// can be clicked is a list of Spots, made again with every repaint.  The work is
// done in Jobs.cs, on a thread of its own.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace PedalReTracker.App
{
    internal sealed class MainWindow : Window
    {
        public MainWindow(string[] args)
        {
            Title = "Pedal ReTracker";
            ResizeMode = ResizeMode.CanMinimize;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            var p = new Panel(Choices.Load(Choices.DefaultFile), Choices.DefaultFile);
            Content = p;
            Loaded += (s, e) => { p.Focus(); p.Jobs.Add(args); };
            Closed += (s, e) => p.Close();
        }
    }

    internal sealed class Panel : FrameworkElement
    {
        const double W = 960, H = 660, TOP = 44, LW = 500, RX = 520, RW = 420, ROW = 20, LISTY = TOP + 30;
        const int ROWS = 15;
        const double NOTEY = LISTY + ROWS * ROW + 12;
        const uint INK = 0x121212, DARK = 0x1A1917, PAPER = 0xF2EEE3, PAPER2 = 0xE5DFD0, LINE = 0xC9C1AE, TEXT = 0x1D1C1A, DIM = 0x5E584E, OFF = 0xA39C8C,
                   GREY = 0x9C978B, FAINT = 0x3A3935, HOT = 0xF2A33A, ACC = 0xB5560F, GOOD = 0x6CCB8A, BAD = 0xF06A55;

        sealed class Spot { public Rect R; public Action Click, Menu; public Action<Point> Drag; }

        public readonly Jobs Jobs;
        readonly Choices _c; readonly string _file;
        readonly List<Spot> _spots = new();
        string _chosen; int _top; double _scroll, _noteHeight; bool _over;
        string _say = ""; Action<Point> _drag;
        double _dip = 1;

        public Panel(Choices c, string settingsFile)
        {
            _c = c; _file = settingsFile;
            Width = W; Height = H;
            SnapsToDevicePixels = true; UseLayoutRounding = true;
            Focusable = true; FocusVisualStyle = null; AllowDrop = true;
            Jobs = new Jobs(c);
            Jobs.Changed += () => Dispatcher.BeginInvoke(new Action(() => { _say = ""; InvalidateVisual(); }));
            // Windows doesn't let the Explorer drop files on a program that runs as administrator.
            if (AsAdmin()) _say = "Running as administrator, so files can't be dropped here. Use ADD FILES, or start it normally.";
        }

        static bool AsAdmin() { try { return OperatingSystem.IsWindows() && Environment.IsPrivilegedProcess; } catch { return false; } }

        public void Close() { _c.Save(_file); Jobs.Dispose(); }

        protected override Size MeasureOverride(Size s) => new Size(W, H);
        protected override Size ArrangeOverride(Size s) => new Size(W, H);

        void Set(Action<Choices> f) { f(_c); _c.Save(_file); Jobs.Look(_chosen, _c); InvalidateVisual(); }
        void Choose(string path) { if (path == _chosen) return; _chosen = path; _scroll = 0; Jobs.Look(path, _c); InvalidateVisual(); }

        // ── Painting ─────────────────────────────────────────────────────────
        protected override void OnRender(DrawingContext dc)
        {
            try { _dip = VisualTreeHelper.GetDpi(this).PixelsPerDip; } catch { }
            _spots.Clear();
            var items = Jobs.Items; bool busy = Jobs.Busy;
            if (items.Length > 0 && !items.Any(i => i.Path == _chosen)) { _chosen = items[Math.Min(_top, items.Length - 1)].Path; _scroll = 0; Jobs.Look(_chosen, _c); }
            if (items.Length == 0) _chosen = null;
            _top = Math.Clamp(_top, 0, Math.Max(0, items.Length - ROWS));

            Box(dc, INK, new Rect(0, 0, W, TOP));
            var t1 = Ft("pedal", Head, 21, PAPER); dc.DrawText(t1, new Point(14, 6));
            var t2 = Ft("retracker", Head, 21, HOT); dc.DrawText(t2, new Point(14 + t1.Width, 6));
            Words(dc, "v" + Program.Version, Mono, 11, GREY, 22 + t1.Width + t2.Width, 17);
            Words(dc, "Tracker modules into ReBuzz songs for Pedal Tracker", Ui, 12, GREY, RX, 14);

            PaintList(dc, items, busy);
            PaintNotes(dc, items.FirstOrDefault(i => i.Path == _chosen));
            PaintChoices(dc, items, busy);
        }

        void PaintList(DrawingContext dc, Item[] items, bool busy)
        {
            Box(dc, DARK, new Rect(0, TOP, LW, H - TOP));
            Words(dc, items.Length == 0 ? "MODULES" : items.Length == 1 ? "1 MODULE" : items.Length + " MODULES", Bold, 9, 0x8A857A, 12, TOP + 11);
            Press(dc, new Rect(LW - 202, TOP + 4, 92, 21), "ADD FILES...", true, AddFiles, true);
            Press(dc, new Rect(LW - 104, TOP + 4, 92, 21), "CLEAR LIST", items.Length > 0 && !busy, () => { _say = ""; Jobs.Clear(); }, true);

            if (items.Length == 0)
            {
                var r = new Rect(24, LISTY + 14, LW - 48, ROWS * ROW - 30);
                Box(dc, _over ? 0x2E2A22u : DARK, r, _over ? HOT : 0x55514Au, 2);
                Middle(dc, Jobs.Searching ? "Looking..." : "Drop modules here", Head, 24, _over ? HOT : PAPER, new Rect(r.Left, r.Top + 60, r.Width, 40));
                Middle(dc, ".mod   .s3m   .xm   .it   .med   Polyend .zip", Mono, 13, GREY, new Rect(r.Left, r.Top + 108, r.Width, 24));
                Middle(dc, "Files, or whole folders", Ui, 13, GREY, new Rect(r.Left, r.Top + 136, r.Width, 24));
                Spot_(r, AddFiles);
                return;
            }
            for (int k = 0; k < ROWS && k + _top < items.Length; k++)
            {
                var i = items[k + _top]; double y = LISTY + k * ROW; bool sel = i.Path == _chosen;
                if (sel) Box(dc, PAPER, new Rect(0, y, LW, ROW));
                uint ink = sel ? TEXT : i.State == State.Waiting ? GREY : 0xD9D4C7u, dim = sel ? DIM : 0x8A857Au;
                Words(dc, (k + _top + 1).ToString("X2"), Mono, 11, dim, 12, y + 3);
                Fit(dc, i.Name, sel ? MonoB : Mono, 12, i.State == State.Failed && !sel ? BAD : ink, 42, y + 2.5, 292);
                Words(dc, i.Kind, MonoB, 10, dim, 346, y + 4.5);
                Right(dc, i.Length, Mono, 12, dim, 424, y + 2.5);
                string st = i.State switch { State.Saved => "saved", State.Failed => "can't", State.Waiting => "...", _ => "" };
                Right(dc, st, Bold, 11, i.State == State.Saved ? (sel ? 0x2E7D4Fu : GOOD) : i.State == State.Failed ? (sel ? 0xB5301Fu : BAD) : dim, LW - 14, y + 2);
                string path = i.Path;
                Spot_(new Rect(0, y, LW, ROW), () => Choose(path));
            }
            if (items.Length > ROWS)
            {
                double h = ROWS * ROW, k = h / items.Length;
                Box(dc, 0x55514A, new Rect(LW - 4, LISTY + _top * k, 4, Math.Max(14, ROWS * k)));
            }
            if (_over) dc.DrawRectangle(null, P(HOT, 2), new Rect(2, LISTY, LW - 4, ROWS * ROW));
        }

        void PaintNotes(DrawingContext dc, Item i)
        {
            dc.DrawLine(P(FAINT, 1), new Point(12, NOTEY - 5), new Point(LW - 12, NOTEY - 5));
            var r = new Rect(14, NOTEY, LW - 28, H - NOTEY - 6); _noteHeight = 0;
            if (i == null) return;
            _noteHeight = Notes(null, i, r.Left, 0, r.Width - 6);           // measured first
            double most = Math.Max(0, _noteHeight - r.Height);
            _scroll = Math.Clamp(_scroll, 0, most);
            dc.PushClip(new RectangleGeometry(r));
            Notes(dc, i, r.Left, r.Top - _scroll, r.Width - 6);
            dc.Pop();
            if (most > 0) { double k = r.Height / _noteHeight; Box(dc, 0x55514A, new Rect(LW - 4, r.Top + _scroll * k, 4, Math.Max(14, r.Height * k))); }
        }

        // Returns the height; dc null: only that.
        double Notes(DrawingContext dc, Item i, double x, double y, double w)
        {
            double top = y;
            y += Wrap(dc, i.State == State.Waiting ? i.Name : i.Title.Length > 0 ? i.Title : i.State == State.Failed ? i.Name : "(untitled)", Head, 15, PAPER, x, y, w) + 2;
            if (i.State == State.Waiting) y += Wrap(dc, "Not read yet.", Ui, 12.5, GREY, x, y, w);
            if (i.Error != null) y += Wrap(dc, i.Error, Ui, 13, BAD, x, y, w);
            foreach (var f in i.Facts ?? Array.Empty<string>()) y += Wrap(dc, f, Ui, 12.5, 0xD9D4C7, x, y, w);
            if (i.Song != null) y += Wrap(dc, "Saved as " + Path.GetFileName(i.Song), Bold, 12.5, GOOD, x, y + 3, w) + 3;
            if (i.Notes != null && i.Notes.Length > 0)
            {
                Wrap(dc, "WORTH KNOWING", Bold, 9, HOT, x, y + 9, w); y += 25;
                foreach (var n in i.Notes) { Wrap(dc, "-", Ui, 12.5, HOT, x, y, 12); y += Wrap(dc, n, Ui, 12.5, 0xBDB7A8, x + 12, y, w - 12) + 3; }
            }
            return y - top;
        }

        void PaintChoices(DrawingContext dc, Item[] items, bool busy)
        {
            Box(dc, PAPER, new Rect(LW, TOP, W - LW, H - TOP));
            double y = TOP + 14;
            void Title(string s) { Words(dc, s, Bold, 10, ACC, RX, y); y += 18; }

            Title("LAYOUT");
            var lay = new[] { (Layout.Track, "One machine", "All channels on its tracks. Compact."), (Layout.Pan, "By side", "One for each side, pan or Polyend send."), (Layout.Channel, "By channel", "One each, for mixing and effects.") };
            for (int k = 0; k < 3; k++)
            {
                var (l, name, text) = lay[k]; bool on = _c.Layout == l; var r = new Rect(RX + k * 142, y, 136, 98);
                Box(dc, on ? ACC : PAPER2, r, on ? ACC : LINE);
                Picture(dc, l, new Rect(r.Left + 10, r.Top + 9, r.Width - 20, 24), on ? 0xFFFFFFu : TEXT, on ? 0xE9B896u : OFF);
                Words(dc, name, Bold, 13, on ? 0xFFFFFFu : TEXT, r.Left + 10, r.Top + 38);
                Wrap(dc, text, Ui, 11, on ? 0xFFFFFFu : DIM, r.Left + 10, r.Top + 57, r.Width - 16);
                Spot_(r, () => Set(c => c.Layout = l));
            }
            y += 110;

            Title("SOUND");
            Options3(dc, ref y, new[] { "Clean", "Amiga 500", "Amiga 1200" }, (int)_c.Sound, k => Set(c => c.Sound = (Sound)k));

            Words(dc, "STEREO WIDTH", Bold, 10, ACC, RX, y);
            Right(dc, _c.Width == 0 ? "mono" : _c.Width == 100 ? "as in the module" : _c.Width + " %", Bold, 11.5, TEXT, RX + RW, y - 1.5);
            var b = new Rect(RX, y + 18, RW, 10);
            Box(dc, PAPER2, b, LINE); Box(dc, ACC, new Rect(b.Left, b.Top, b.Width * _c.Width / 100, b.Height)); Box(dc, TEXT, new Rect(b.Left + (b.Width - 4) * _c.Width / 100, b.Top - 2, 4, b.Height + 4));
            _spots.Add(new Spot { R = new Rect(RX, y + 12, RW, 22), Drag = p => { int v = (int)Math.Round(Math.Clamp((p.X - RX) / RW, 0, 1) * 20) * 5; if (v != _c.Width) Set(c => c.Width = v); } });
            y += 42;

            Title("AT THE END");
            Options3(dc, ref y, new[] { "Start the song over", "Loop as the module does" }, _c.ModuleLoop ? 1 : 0, k => Set(c => c.ModuleLoop = k == 1));
            if (items.FirstOrDefault(i => i.Path == _chosen)?.Polyend == true)      // a Polyend project has no use for the other question
            {
                Title("REVERB AND DELAY");
                Options3(dc, ref y, new[] { "Hallverb and Dly PCM41", "Leave them out" }, _c.Effects ? 0 : 1, k => Set(c => c.Effects = k == 0));
            }
            else
            {
                Title("IN .MOD FILES, F20 AND UP IS A");
                Options3(dc, ref y, new[] { "Work it out", "Tempo", "Speed" }, _c.VBlank == null ? 0 : _c.VBlank == false ? 1 : 2, k => Set(c => c.VBlank = k == 0 ? null : k == 2));
            }

            Title("SAVE THE SONGS");
            Options3(dc, ref y, new[] { "Next to the module", _c.UseFolder ? "In " + Short(_c.Folder) : "In a folder..." }, _c.UseFolder ? 1 : 0, k => { if (k == 0) Set(c => c.UseFolder = false); else PickFolder(); }, 26);
            y -= 8;
            Options3(dc, ref y, new[] { "Add a number if it's there", "Replace it" }, _c.Overwrite ? 1 : 0, k => Set(c => c.Overwrite = k == 1), 26);

            // ── Convert ──────────────────────────────────────────────────────
            y = H - 116;
            var chosen = items.FirstOrDefault(i => i.Path == _chosen); var (total, done, failed) = Jobs.Progress;
            int able = items.Count(i => i.State != State.Failed);
            var all = new Rect(RX, y, busy || items.Length < 2 ? RW : RW - 142, 40);
            if (busy)
            {
                Box(dc, PAPER2, all, LINE); Box(dc, ACC, new Rect(all.Left, all.Top, all.Width * (done + failed) / Math.Max(1, total), all.Height));
                Middle(dc, $"{done + failed} OF {total}   -   STOP", Bold, 13, (done + failed) * 2 > total ? 0xFFFFFFu : TEXT, all);
                Spot_(all, () => Jobs.Stop());
            }
            else
            {
                Box(dc, able > 0 ? ACC : PAPER2, all, able > 0 ? ACC : LINE);
                Middle(dc, items.Length < 2 ? "CONVERT" : $"CONVERT ALL {items.Length}", Bold, 14, able > 0 ? 0xFFFFFFu : OFF, all);
                if (able > 0) Spot_(all, () => Go(items.Select(i => i.Path)));
                if (items.Length >= 2) Press(dc, new Rect(RX + RW - 136, y, 136, 40), "ONLY THIS ONE", chosen != null, () => Go(new[] { chosen.Path }));
            }
            y += 46;
            bool song = chosen?.Song != null;
            Press(dc, new Rect(RX, y, 207, 26), "OPEN IN REBUZZ", song, () => OpenInReBuzz(chosen.Song), menu: PickReBuzz);
            Press(dc, new Rect(RX + 213, y, 207, 26), "SHOW THE FILE", song, () => ShowFile(chosen.Song));
            string say = _say.Length > 0 ? _say : busy ? "" : Jobs.Message;
            Wrap(dc, say, Ui, 11.5, DIM, RX, y + 31, RW);
        }

        void Go(IEnumerable<string> paths) { _say = ""; Jobs.Convert(paths, _c); InvalidateVisual(); }

        static string Short(string folder) { var n = Path.GetFileName(folder.TrimEnd('\\', '/')); return n.Length > 0 ? n : folder; }

        // Four channels, and the machines they go to.
        void Picture(DrawingContext dc, Layout l, Rect r, uint ink, uint dim)
        {
            int n = l == Layout.Track ? 1 : l == Layout.Pan ? 2 : 4; double w = (r.Width - (n - 1) * 5) / n;
            for (int k = 0; k < n; k++)
            {
                var m = new Rect(r.Left + k * (w + 5), r.Top, w, r.Height);
                dc.DrawRectangle(null, P(ink, 1.5), m);
                for (int c = 0; c < 4 / n; c++) Box(dc, dim, new Rect(m.Left + 5, m.Top + (n == 1 ? 4 + c * 4.6 : n == 2 ? 7 + c * 6.5 : 10.5), m.Width - 10, 2.5));
            }
        }

        // A row of buttons, one of them on.
        void Options3(DrawingContext dc, ref double y, string[] names, int on, Action<int> pick, double h = 28)
        {
            double w = (RW - (names.Length - 1) * 6) / names.Length;
            for (int k = 0; k < names.Length; k++)
            {
                int n = k; var r = new Rect(RX + k * (w + 6), y, w, h);
                Box(dc, k == on ? ACC : PAPER2, r, k == on ? ACC : LINE);
                var t = Ft(names[k], Bold, 12, k == on ? 0xFFFFFFu : TEXT);
                if (t.Width > w - 16) Fit(dc, names[k], Bold, 12, k == on ? 0xFFFFFFu : TEXT, r.Left + 8, r.Top + (h - t.Height) / 2, w - 16);
                else dc.DrawText(t, new Point(r.Left + (w - t.Width) / 2, r.Top + (h - t.Height) / 2));
                Spot_(r, () => pick(n));
            }
            y += h + 14;
        }

        void Press(DrawingContext dc, Rect r, string s, bool ok, Action a, bool dark = false, Action menu = null)
        {
            Box(dc, dark ? 0x2A2926u : PAPER2, r, dark ? FAINT : LINE);
            Middle(dc, s, Bold, 10.5, dark ? (ok ? PAPER : 0x77736Au) : ok ? TEXT : OFF, r);
            if (ok) _spots.Add(new Spot { R = r, Click = a, Menu = menu });
        }

        void Spot_(Rect r, Action a) => _spots.Add(new Spot { R = r, Click = a });

        // ── Outside the window ───────────────────────────────────────────────
        void AddFiles()
        {
            var d = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Add modules", Multiselect = true,
                Filter = "Tracker modules|*.mod;*.s3m;*.xm;*.it;*.med;*.mmd0;*.mmd1;*.mmd2;*.mmd3;*.mmdc;mod.*;med.*;project.mt;*.zip|All files (*.*)|*.*",
            };
            if (d.ShowDialog(Window.GetWindow(this)) == true) { _say = ""; Jobs.Add(d.FileNames); }
        }

        void PickFolder()
        {
            var d = new Microsoft.Win32.OpenFolderDialog { Title = "Where to save the songs" };
            if (_c.Folder.Length > 0 && Directory.Exists(_c.Folder)) d.InitialDirectory = _c.Folder;
            if (d.ShowDialog(Window.GetWindow(this)) == true) Set(c => { c.Folder = d.FolderName; c.UseFolder = true; });
        }

        void PickReBuzz()
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Where is ReBuzz.exe?", Filter = "ReBuzz (ReBuzz.exe)|ReBuzz.exe|Programs (*.exe)|*.exe" };
            if (d.ShowDialog(Window.GetWindow(this)) == true) { Set(c => c.ReBuzz = d.FileName); _say = "ReBuzz is " + d.FileName; InvalidateVisual(); }
        }

        void OpenInReBuzz(string song)
        {
            try
            {
                if (!File.Exists(song)) { Tell("The song isn't there any more."); return; }
                // A second ReBuzz would fight the first one over the sound card.
                if (Process.GetProcessesByName("ReBuzz").Length > 0)
                {
                    Clipboard.SetText(song);
                    Tell("ReBuzz is already running. Open the song there: its path is on the clipboard, ready to paste.");
                    return;
                }
                string exe = _c.ReBuzz.Length > 0 && File.Exists(_c.ReBuzz) ? _c.ReBuzz : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ReBuzz", "ReBuzz.exe");
                if (!File.Exists(exe)) { PickReBuzz(); exe = _c.ReBuzz; }
                if (exe.Length == 0 || !File.Exists(exe)) return;
                var s = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe), UseShellExecute = false };
                s.ArgumentList.Add(song);
                Process.Start(s);
                Tell("ReBuzz is starting. A right-click on the button picks another ReBuzz.");
            }
            catch (Exception e) { Tell("That didn't work: " + e.Message); }
        }

        void ShowFile(string song)
        {
            try
            {
                if (!File.Exists(song)) { Tell("The song isn't there any more."); return; }
                Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + song + "\"") { UseShellExecute = false });
            }
            catch (Exception e) { Tell("That didn't work: " + e.Message); }
        }

        void Tell(string s) { _say = s; InvalidateVisual(); }

        // ── Mouse and keyboard ───────────────────────────────────────────────
        Spot At(Point p) { for (int k = _spots.Count - 1; k >= 0; k--) if (_spots[k].R.Contains(p)) return _spots[k]; return null; }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            Focus(); e.Handled = true;
            var p = e.GetPosition(this); var s = At(p);
            if (s == null) return;
            if (s.Drag != null) { _drag = s.Drag; CaptureMouse(); _drag(p); }
            else s.Click();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_drag != null && e.LeftButton == MouseButtonState.Pressed) _drag(e.GetPosition(this));
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (_drag != null) { _drag = null; ReleaseMouseCapture(); }
        }

        protected override void OnLostMouseCapture(MouseEventArgs e) { base.OnLostMouseCapture(e); _drag = null; }

        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseRightButtonUp(e);
            At(e.GetPosition(this))?.Menu?.Invoke();
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            var p = e.GetPosition(this); int d = e.Delta > 0 ? -1 : 1; e.Handled = true;
            if (p.X >= LW) return;
            if (p.Y < NOTEY - 6) _top = Math.Max(0, _top + d * 3);          // the rest of the range is seen to when painting
            else _scroll = Math.Max(0, _scroll + d * 36);
            InvalidateVisual();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            var items = Jobs.Items; int at = Array.FindIndex(items, i => i.Path == _chosen);
            if (e.Key == Key.O && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { AddFiles(); e.Handled = true; return; }
            int to = e.Key switch { Key.Up => at - 1, Key.Down => at + 1, Key.PageUp => at - ROWS, Key.PageDown => at + ROWS, Key.Home => 0, Key.End => items.Length - 1, _ => -99 };
            if (to != -99 && items.Length > 0)
            {
                to = Math.Clamp(to, 0, items.Length - 1);
                if (to < _top) _top = to; if (to >= _top + ROWS) _top = to - ROWS + 1;
                Choose(items[to].Path); e.Handled = true;
            }
            else if (e.Key == Key.Delete && at >= 0 && !Jobs.Busy)
            {
                Choose(items.Length == 1 ? null : items[at + 1 < items.Length ? at + 1 : at - 1].Path);
                Jobs.Remove(items[at].Path); e.Handled = true;
            }
        }

        // ── Dropping files ───────────────────────────────────────────────────
        protected override void OnDragOver(DragEventArgs e)
        {
            base.OnDragOver(e);
            bool ok = e.Data.GetDataPresent(DataFormats.FileDrop);
            e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true;
            if (ok != _over) { _over = ok; InvalidateVisual(); }
        }

        protected override void OnDragLeave(DragEventArgs e) { base.OnDragLeave(e); _over = false; InvalidateVisual(); }

        protected override void OnDrop(DragEventArgs e)
        {
            base.OnDrop(e);
            _over = false; _say = ""; e.Handled = true;
            if (e.Data.GetData(DataFormats.FileDrop) is string[] f) Jobs.Add(f);
            InvalidateVisual();
        }

        // ── Pieces ───────────────────────────────────────────────────────────
        static Typeface Face(string family, FontWeight w) => new Typeface(new FontFamily(family), FontStyles.Normal, w, FontStretches.Normal);
        static readonly Typeface Ui = Face("Segoe UI", FontWeights.Normal), Bold = Face("Segoe UI", FontWeights.Bold), Head = Face("Segoe UI Black, Segoe UI", FontWeights.Black),
                                 Mono = Face("Consolas, Courier New", FontWeights.Normal), MonoB = Face("Consolas, Courier New", FontWeights.Bold);
        static readonly Dictionary<uint, Brush> _brushes = new();

        static Brush B(uint c)
        {
            if (_brushes.TryGetValue(c, out var b)) return b;
            var n = new SolidColorBrush(Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c)); n.Freeze();
            return _brushes[c] = n;
        }

        static Pen P(uint c, double w) { var p = new Pen(B(c), w); p.Freeze(); return p; }
        static void Box(DrawingContext dc, uint c, Rect r) => dc.DrawRectangle(B(c), null, r);
        static void Box(DrawingContext dc, uint c, Rect r, uint line, double w = 1) => dc.DrawRectangle(B(c), P(line, w), r);

        FormattedText Ft(string s, Typeface f, double size, uint c) => new FormattedText(s ?? "", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, f, size, B(c), _dip);
        void Words(DrawingContext dc, string s, Typeface f, double size, uint c, double x, double y) => dc.DrawText(Ft(s, f, size, c), new Point(x, y));
        void Right(DrawingContext dc, string s, Typeface f, double size, uint c, double right, double y) { var t = Ft(s, f, size, c); dc.DrawText(t, new Point(right - t.Width, y)); }
        void Middle(DrawingContext dc, string s, Typeface f, double size, uint c, Rect r) { var t = Ft(s, f, size, c); dc.DrawText(t, new Point(r.Left + (r.Width - t.Width) / 2, r.Top + (r.Height - t.Height) / 2)); }

        void Fit(DrawingContext dc, string s, Typeface f, double size, uint c, double x, double y, double w)
        {
            var t = Ft(s, f, size, c);
            t.MaxLineCount = 1; t.MaxTextWidth = w; t.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawText(t, new Point(x, y));
        }

        double Wrap(DrawingContext dc, string s, Typeface f, double size, uint c, double x, double y, double w)
        {
            var t = Ft(s, f, size, c); t.MaxTextWidth = w;
            dc?.DrawText(t, new Point(x, y));
            return t.Height;
        }
    }
}
