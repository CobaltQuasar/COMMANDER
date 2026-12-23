using System;
using System.Threading;
using System.Windows;

namespace TimeCommander
{
    public partial class App : Application
    {
        private const string MutexName = "Local\\TimeCommander.SingleInstance";
        private const string ShowSignalName = "Local\\TimeCommander.ShowSignal";

        private Mutex? _mutex;
        private EventWaitHandle? _showSignal;

        protected override void OnStartup(StartupEventArgs e)
        {
            StartupManager.Configure("TimeCommander", "TimeCommander.exe");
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

            ShutdownMode = ShutdownMode.OnMainWindowClose;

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

                    Dispatcher.BeginInvoke(new Action(() => (MainWindow as MainWindow)?.ShowFromTray()));
                }
            })
            {
                IsBackground = true,
                Name = "TimeCommander.ShowSignal"
            };
            listener.Start();

            AppSettings settings = SettingsStore.Load();
            ThemeManager.Initialize(settings.ThemeId);
            SoundService.VolumePercent = settings.AlarmVolume;
            SoundService.EnsureAlarmsFolder();

            if (settings.StartWithWindows)
            {
                StartupManager.SetEnabled(true);
            }

            base.OnStartup(e);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try
            {
                _showSignal?.Dispose();
            }
            catch
            {
            }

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
