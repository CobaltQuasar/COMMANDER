using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Threading;
using System.Windows;

namespace GlyphCommander
{
    public partial class App : Application
    {
        private const string MutexName = "Local\\GlyphCommander.SingleInstance";
        private const string PipeName = "GlyphCommander.Open";

        private Mutex? _mutex;
        private readonly List<string> _pendingOpenPaths = new();

        protected override void OnStartup(StartupEventArgs e)
        {
            StartupManager.Configure("GlyphCommander", "GlyphCommander.exe");
            _mutex = new Mutex(true, MutexName, out bool createdNew);
            if (!createdNew)
            {
                SendToExistingInstance(e.Args);
                _mutex.Dispose();
                _mutex = null;
                Shutdown();
                return;
            }

            ShutdownMode = ShutdownMode.OnMainWindowClose;

            StartPipeServer();

            AppSettings settings = SettingsStore.Load();
            ThemeManager.Initialize(settings.ThemeId, settings.OpacityStep);

            if (settings.StartWithWindows)
            {
                StartupManager.SetEnabled(true);
            }

            base.OnStartup(e);
        }

        public List<string> TakePendingOpenPaths()
        {
            var paths = new List<string>(_pendingOpenPaths);
            _pendingOpenPaths.Clear();
            return paths;
        }

        private void StartPipeServer()
        {
            var thread = new Thread(() =>
            {
                while (true)
                {
                    try
                    {
                        using var server = new NamedPipeServerStream(
                            PipeName,
                            PipeDirection.In,
                            1,
                            PipeTransmissionMode.Byte,
                            PipeOptions.None);

                        server.WaitForConnection();
                        var paths = new List<string>();
                        using (var reader = new StreamReader(server))
                        {
                            string? line;
                            while ((line = reader.ReadLine()) != null)
                            {
                                if (!string.IsNullOrWhiteSpace(line))
                                {
                                    paths.Add(line);
                                }
                            }
                        }

                        Dispatcher.BeginInvoke(new Action(() => HandleIncomingPaths(paths)));
                    }
                    catch
                    {
                        try
                        {
                            Thread.Sleep(150);
                        }
                        catch
                        {
                            return;
                        }
                    }
                }
            })
            {
                IsBackground = true,
                Name = "GlyphCommander.PipeServer"
            };
            thread.Start();
        }

        private void HandleIncomingPaths(List<string> paths)
        {
            if (MainWindow is MainWindow window)
            {
                window.HandleExternalOpen(paths);
            }
            else
            {
                _pendingOpenPaths.AddRange(paths);
            }
        }

        private static void SendToExistingInstance(string[] args)
        {
            var paths = new List<string>();
            foreach (string arg in args)
            {
                if (string.IsNullOrWhiteSpace(arg) || arg.StartsWith("--", StringComparison.Ordinal))
                {
                    continue;
                }

                try
                {
                    paths.Add(Path.GetFullPath(arg));
                }
                catch
                {
                }
            }

            for (int attempt = 0; attempt < 20; attempt++)
            {
                try
                {
                    using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
                    client.Connect(500);
                    using var writer = new StreamWriter(client) { AutoFlush = true };
                    if (paths.Count == 0)
                    {
                        writer.WriteLine();
                    }
                    else
                    {
                        foreach (string path in paths)
                        {
                            writer.WriteLine(path);
                        }
                    }

                    return;
                }
                catch
                {
                    Thread.Sleep(150);
                }
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try
            {
                _mutex?.ReleaseMutex();
            }
            catch
            {
            }

            _mutex?.Dispose();
            base.OnExit(e);
        }
    }
}
