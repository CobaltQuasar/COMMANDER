using System.Threading;
using System.Windows;
using Forms = System.Windows.Forms;

namespace AltSpace;

public partial class App : Application
{
    private const string MutexName = "Local\\AltSpace.SingleInstance";
    private const string ShowSignalName = "Local\\AltSpace.ShowSignal";

    private Mutex? _mutex;
    private EventWaitHandle? _showSignal;
    private Forms.NotifyIcon? _trayIcon;
    private MainWindow? _mainWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            try
            {
                using var signal = EventWaitHandle.OpenExisting(ShowSignalName);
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

        _mainWindow = new MainWindow();

        _trayIcon = new Forms.NotifyIcon
        {
            Icon = LoadAppIcon(),
            Text = "AltSpace",
            Visible = true
        };

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Show Launcher", null, (_, _) => _mainWindow.ShowLauncher());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitApp());
        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (_, _) => _mainWindow.ShowLauncher();

        StartShowSignalListener();
    }

    private static System.Drawing.Icon LoadAppIcon()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path))
            {
                var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
                if (icon != null)
                {
                    return icon;
                }
            }
        }
        catch
        {
        }

        return System.Drawing.SystemIcons.Application;
    }

    private void StartShowSignalListener()
    {
        try
        {
            _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignalName);
        }
        catch
        {
            _showSignal = null;
        }

        if (_showSignal == null)
        {
            return;
        }

        var thread = new Thread(() =>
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

                Dispatcher.BeginInvoke(new Action(() => _mainWindow?.ShowLauncher()));
            }
        })
        {
            IsBackground = true,
            Name = "AltSpace.ShowSignal"
        };
        thread.Start();
    }

    private void ExitApp()
    {
        _mainWindow?.Shutdown();
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _mainWindow?.Shutdown();
        _trayIcon?.Dispose();
        _showSignal?.Dispose();
        _mutex?.Dispose();

        base.OnExit(e);
    }
}
