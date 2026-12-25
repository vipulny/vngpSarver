using System;
using System.Linq;
using System.Threading;
using System.Windows;
using LocalServer.ViewModels;

namespace LocalServer;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private MainViewModel? _vm;
    private MainWindow? _mainWindow;
    private System.Windows.Forms.NotifyIcon? _trayIcon;
    private bool _isExiting;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, exArgs) =>
        {
            try { _vm?.Logger.Error("Unhandled UI exception", exArgs.Exception); } catch { }
        };
        AppDomain.CurrentDomain.UnhandledException += (_, exArgs) =>
        {
            try
            {
                if (exArgs.ExceptionObject is Exception ex)
                    _vm?.Logger.Error("Unhandled domain exception", ex);
            }
            catch { }
        };

        _singleInstanceMutex = new Mutex(true, "Global\\vngpServerSingleInstance", out bool createdNew);
        if (!createdNew)
        {
            System.Windows.MessageBox.Show("vngpServer is already running in the background or system tray.", "vngpServer", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        _vm = new MainViewModel();
        _vm.RequestExit += PerformExit;

        _mainWindow = new MainWindow(_vm);
        SetupTrayIcon();

        bool startMinimized = e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        if (!startMinimized)
        {
            _mainWindow.Show();
        }

        await _vm.InitializeAsync();
    }

    private void SetupTrayIcon()
    {
        System.Drawing.Icon trayAppIcon = System.Drawing.SystemIcons.Application;
        try
        {
            var iconStream = GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"))?.Stream;
            if (iconStream != null)
                trayAppIcon = new System.Drawing.Icon(iconStream);
        }
        catch { }

        _trayIcon = new System.Windows.Forms.NotifyIcon
        {
            Icon = trayAppIcon,
            Text = "vngpServer",
            Visible = true
        };

        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Open Control Panel", null, (_, _) => ShowMainWindow());
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("Start All", null, (_, _) => _vm?.StartAllCommand.Execute(null));
        menu.Items.Add("Stop All", null, (_, _) => _vm?.StopAllCommand.Execute(null));
        menu.Items.Add("Restart All", null, (_, _) => _vm?.RestartAllCommand.Execute(null));
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("Open Site", null, (_, _) => { ShowMainWindow(); _vm?.OpenLocalhostCommand.Execute(null); });
        menu.Items.Add("Open phpMyAdmin", null, (_, _) => { ShowMainWindow(); _vm?.OpenPhpMyAdminCommand.Execute(null); });
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => _vm?.ExitCommand.Execute(null));

        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (_, _) => ShowMainWindow();
    }

    public void ShowMainWindow()
    {
        if (_mainWindow == null) return;
        _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized)
            _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();
    }

    public bool IsActuallyExiting => _isExiting;

    private void PerformExit()
    {
        _isExiting = true;
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        _mainWindow?.DisposeWebView();
        _vm?.Dispose();
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        Shutdown();
    }
}
