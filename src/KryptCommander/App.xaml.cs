using System;
using System.Threading;
using System.Windows;

namespace KryptCommander
{
    public partial class App : Application
    {
        private const string MutexName = "Local\\KryptCommander.SingleInstance";
        private const string ShowSignalName = "Local\\KryptCommander.ShowSignal";

        private Mutex? _mutex;
        private EventWaitHandle? _showSignal;

        protected override void OnStartup(StartupEventArgs e)
        {
            StartupManager.Configure("KryptCommander", "KryptCommander.exe");
            _mutex = new Mutex(true, MutexName, out bool createdNew);
            if (!createdNew)
            {
                try
                {
                    using EventWaitHandle signal = EventWaitHandle.OpenExisting(ShowSignalName);
                    signal.Set();
                }
                catch
                {
                }

                _mutex.Dispose();
                _mutex = null;
                Shutdown();
                return;
            }

            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            AppSettings settings = SettingsStore.Load();
            ThemeManager.Initialize(settings.ThemeId, 5);

            if (settings.StartWithWindows)
            {
                StartupManager.SetEnabled(true);
            }

            _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignalName);
            var listener = new Thread(() =>
            {
                while (true)
                {
                    try
                    {
                        if (!_showSignal.WaitOne())
                        {
                            return;
                        }
                    }
                    catch
                    {
                        return;
                    }

                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (MainWindow is MainWindow window)
                        {
                            window.ShowPopup();
                        }
                    }));
                }
            })
            {
                IsBackground = true,
                Name = "KryptCommander.ShowSignal"
            };
            listener.Start();

            var mainWindow = new MainWindow();
            MainWindow = mainWindow;

            base.OnStartup(e);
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
            _showSignal?.Dispose();
            base.OnExit(e);
        }
    }
}
