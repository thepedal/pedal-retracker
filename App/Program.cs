// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 thepedal
using System;
using System.Windows;

namespace PedalReTracker.App
{
    internal static class Program
    {
        public const string Version = "0.10.2";

        /// <summary>Modules and folders dropped onto the program's icon come as arguments.</summary>
        [STAThread]
        static void Main(string[] args)
        {
            var app = new Application();
            app.DispatcherUnhandledException += (s, e) =>
            {
                MessageBox.Show(e.Exception.Message + "\n\n" + e.Exception.StackTrace, "Pedal ReTracker");
                e.Handled = true;
            };
            app.Run(new MainWindow(args));
        }
    }
}
