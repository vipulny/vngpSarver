using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using LocalServer.ViewModels;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace LocalServer;

public sealed class BrowserTabEntry : INotifyPropertyChanged
{
    private string _title = "New Tab";
    private string _url = string.Empty;
    private bool _isLoading;
    private bool _isSelected;

    public string Id { get; } = Guid.NewGuid().ToString("N")[..8];
    public string Title { get => _title; set { if (_title != value) { _title = value; OnPropertyChanged(); } } }
    public string Url { get => _url; set { if (_url != value) { _url = value; OnPropertyChanged(); } } }
    public bool IsLoading { get => _isLoading; set { if (_isLoading != value) { _isLoading = value; OnPropertyChanged(); } } }
    public bool IsSelected { get => _isSelected; set { if (_isSelected != value) { _isSelected = value; OnPropertyChanged(); } } }

    public WebView2CompositionControl? View { get; set; }
    public bool Ready { get; set; }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public partial class MainWindow : Window
{
    private const double SidebarWidth = 182.0;

    private readonly MainViewModel _vm;
    private readonly ObservableCollection<BrowserTabEntry> _browserTabs = new();
    private BrowserTabEntry? _activeTab;
    private CoreWebView2Environment? _sharedEnv;
    private readonly SemaphoreSlim _envLock = new(1, 1);
    private bool _webViewUnavailable;

    // Auto-slide sidebar state
    private bool _sidebarAutoHide;
    private bool _sidebarOpen = true;
    private readonly DispatcherTimer _autoSlideOutTimer;

    // Saved window geometry before fullscreen over taskbar
    private WindowStyle _savedWindowStyle = WindowStyle.SingleBorderWindow;
    private ResizeMode _savedResizeMode = ResizeMode.CanResize;
    private WindowState _savedWindowState = WindowState.Normal;
    private double _savedLeft, _savedTop, _savedWidth, _savedHeight;

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        BrowserTabStrip.ItemsSource = _browserTabs;

        _autoSlideOutTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _autoSlideOutTimer.Tick += (_, _) =>
        {
            _autoSlideOutTimer.Stop();
            if (_sidebarAutoHide && !SidebarPanel.IsMouseOver && !LeftEdgeTrigger.IsMouseOver)
            {
                AnimateSidebar(open: false);
            }
        };

        _vm.NavigateInAppRequested += NavigateInActiveTabAsync;
        _vm.OpenInNewTabRequested += OpenNewBrowserTabAsync;
        _vm.WebViewBackRequested += () => { if (_activeTab?.Ready == true && _activeTab.View?.CanGoBack == true) _activeTab.View.GoBack(); };
        _vm.WebViewForwardRequested += () => { if (_activeTab?.Ready == true && _activeTab.View?.CanGoForward == true) _activeTab.View.GoForward(); };
        _vm.WebViewReloadRequested += () => { if (_activeTab?.Ready == true) _activeTab.View?.Reload(); };
        _vm.FullscreenChanged += ApplyFullscreenMode;
        _vm.SiteConfigChanged += ResetAllWebViewsForNewHost;
        _vm.PrewarmWebViewRequested += async () => { await EnsureSharedEnvironmentAsync(); };
    }

    private void ApplyFullscreenMode(bool fullscreen)
    {
        if (fullscreen)
        {
            _savedWindowStyle = WindowStyle;
            _savedResizeMode = ResizeMode;
            _savedWindowState = WindowState;
            _savedLeft = Left;
            _savedTop = Top;
            _savedWidth = Width;
            _savedHeight = Height;

            var hwnd = new WindowInteropHelper(this).Handle;
            var screen = System.Windows.Forms.Screen.FromHandle(hwnd);
            var dpi = VisualTreeHelper.GetDpi(this);

            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            Left = screen.Bounds.Left / dpi.DpiScaleX;
            Top = screen.Bounds.Top / dpi.DpiScaleY;
            Width = screen.Bounds.Width / dpi.DpiScaleX;
            Height = screen.Bounds.Height / dpi.DpiScaleY;

            BottomStatusBar.Visibility = Visibility.Collapsed;
            WebViewToolbar.Visibility = Visibility.Visible;
            MainContentContainer.Margin = new Thickness(0);

            _sidebarAutoHide = true;
            AnimateSidebar(open: false);
        }
        else
        {
            WindowStyle = _savedWindowStyle;
            ResizeMode = _savedResizeMode;
            Left = _savedLeft;
            Top = _savedTop;
            Width = _savedWidth;
            Height = _savedHeight;
            WindowState = _savedWindowState;

            BottomStatusBar.Visibility = Visibility.Visible;
            WebViewToolbar.Visibility = Visibility.Visible;

            if (_vm.ActiveTabIndex != 7)
            {
                _sidebarAutoHide = false;
                MainContentContainer.Margin = new Thickness(190, 10, 12, 10);
                AnimateSidebar(open: true);
            }
            else
            {
                MainContentContainer.Margin = _sidebarAutoHide ? new Thickness(0) : new Thickness(190, 10, 12, 10);
            }
        }
    }

    private void AnimateSidebar(bool open)
    {
        _sidebarOpen = open;
        double targetX = open ? 0 : -SidebarWidth;
        var anim = new DoubleAnimation
        {
            To = targetX,
            Duration = TimeSpan.FromMilliseconds(180),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        SidebarTransform.BeginAnimation(TranslateTransform.XProperty, anim);
    }

    private void SidebarToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_sidebarAutoHide)
        {
            AnimateSidebar(open: !_sidebarOpen);
        }
        else
        {
            _sidebarAutoHide = true;
            MainContentContainer.Margin = _vm.IsFullscreenSite ? new Thickness(0) : new Thickness(14, 10, 12, 10);
            AnimateSidebar(open: false);
        }
    }

    private void LeftEdgeTrigger_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _autoSlideOutTimer.Stop();
        if (_sidebarAutoHide && !_sidebarOpen)
            AnimateSidebar(open: true);
    }

    private void LeftEdgeTrigger_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _autoSlideOutTimer.Stop();
        AnimateSidebar(open: !_sidebarOpen);
    }

    private void SidebarPanel_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _autoSlideOutTimer.Stop();
    }

    private void SidebarPanel_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_sidebarAutoHide && _sidebarOpen)
        {
            _autoSlideOutTimer.Stop();
            _autoSlideOutTimer.Start();
        }
    }

    private void NavItem_Click(object sender, RoutedEventArgs e)
    {
        if (_sidebarAutoHide && _vm.ActiveTabIndex != 7)
        {
            _sidebarAutoHide = false;
            MainContentContainer.Margin = new Thickness(190, 10, 12, 10);
            AnimateSidebar(open: true);
        }
    }

    private void SiteNavItem_Click(object sender, RoutedEventArgs e)
    {
        if (_sidebarAutoHide)
            AnimateSidebar(open: false);
        if (_vm.ActiveTabIndex == 7 && _vm.IsFullscreenSite)
            return;
        _ = _vm.EnsureServersAndNavigateInAppAsync(_vm.GetLocalhostUrl(), enterFullscreen: true);
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _vm.IsDownloadPopupOpen)
        {
            _vm.CloseDownloadPopupCommand.Execute(null);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && _vm.IsAddEnvVarPopupOpen)
        {
            _vm.CloseAddEnvVarPopupCommand.Execute(null);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && _vm.IsFullscreenSite)
        {
            _vm.SetFullscreen(false);
            e.Handled = true;
        }
        else if (e.Key == Key.F11 && _vm.ActiveTabIndex == 7)
        {
            _vm.SetFullscreen(!_vm.IsFullscreenSite);
            e.Handled = true;
        }
        else if (e.Key == Key.T && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control && _vm.ActiveTabIndex == 7)
        {
            _ = OpenNewBrowserTabAsync("about:newtab");
            e.Handled = true;
        }
        else if (e.Key == Key.W && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control && _vm.ActiveTabIndex == 7 && _activeTab != null)
        {
            CloseBrowserTab(_activeTab);
            e.Handled = true;
        }
    }

    private async Task<CoreWebView2Environment?> EnsureSharedEnvironmentAsync()
    {
        if (_webViewUnavailable) return null;
        if (_sharedEnv != null) return _sharedEnv;

        await _envLock.WaitAsync();
        try
        {
            if (_sharedEnv != null) return _sharedEnv;
            string userDataDir = Path.Combine(_vm.Paths.TempDir, "webview2");
            Directory.CreateDirectory(userDataDir);

            int port = _vm.Settings.Current.ApachePort;
            string siteHost = _vm.GetSiteHost();
            string args = string.Equals(siteHost, "localhost", StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : $"--host-resolver-rules=\"MAP {siteHost} 127.0.0.1\" --unsafely-treat-insecure-origin-as-secure=http://{siteHost},http://{siteHost}:{port}";

            var options = string.IsNullOrEmpty(args) ? null : new CoreWebView2EnvironmentOptions(args);
            _sharedEnv = await CoreWebView2Environment.CreateAsync(null, userDataDir, options);
            return _sharedEnv;
        }
        catch (WebView2RuntimeNotFoundException)
        {
            _webViewUnavailable = true;
            return null;
        }
        catch (Exception ex)
        {
            _vm.Logger.Error("WebView2 shared environment error", ex);
            return null;
        }
        finally
        {
            _envLock.Release();
        }
    }

    private async Task<bool> InitializeTabWebViewAsync(BrowserTabEntry tab)
    {
        if (tab.Ready && tab.View != null) return true;
        var env = await EnsureSharedEnvironmentAsync();
        if (env == null) return false;

        if (tab.View == null)
        {
            tab.View = new WebView2CompositionControl();
            WebViewHostGrid.Children.Add(tab.View);
        }

        await tab.View.EnsureCoreWebView2Async(env);
        var core = tab.View.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = true;
        core.Settings.AreDevToolsEnabled = true;
        core.Settings.IsStatusBarEnabled = false;

        core.NavigationStarting += (_, _) =>
        {
            Dispatcher.Invoke(() => tab.IsLoading = true);
        };
        core.NavigationCompleted += (_, _) =>
        {
            Dispatcher.Invoke(() =>
            {
                tab.IsLoading = false;
                if (string.IsNullOrWhiteSpace(tab.Title) || tab.Title == "Loading...")
                    tab.Title = GetShortTitleFromUrl(tab.Url);
            });
        };
        core.DocumentTitleChanged += (_, _) =>
        {
            Dispatcher.Invoke(() =>
            {
                string t = core.DocumentTitle;
                if (!string.IsNullOrWhiteSpace(t))
                    tab.Title = t;
            });
        };
        core.SourceChanged += (_, _) =>
        {
            Dispatcher.Invoke(() =>
            {
                string src = core.Source ?? string.Empty;
                if (!src.StartsWith("data:text/html", StringComparison.OrdinalIgnoreCase))
                {
                    tab.Url = src;
                    if (tab == _activeTab)
                        _vm.EmbeddedUrl = src;
                }
                else
                {
                    tab.Url = string.Empty;
                    if (tab == _activeTab)
                        _vm.EmbeddedUrl = string.Empty;
                }
            });
        };
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (!string.IsNullOrWhiteSpace(e.Uri))
                Dispatcher.Invoke(() => { _ = OpenNewBrowserTabAsync(e.Uri); });
        };

        tab.Ready = true;
        return true;
    }

    private void SelectTab(BrowserTabEntry tab)
    {
        foreach (var t in _browserTabs)
        {
            bool active = ReferenceEquals(t, tab);
            t.IsSelected = active;
            if (t.View != null)
                t.View.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        }
        _activeTab = tab;
        _vm.EmbeddedUrl = tab.Url;
    }

    private async Task OpenNewBrowserTabAsync(string url)
    {
        var tab = new BrowserTabEntry
        {
            Title = url == "about:newtab" ? "New Tab" : GetShortTitleFromUrl(url),
            Url = url == "about:newtab" ? string.Empty : url,
            IsLoading = url != "about:newtab"
        };
        _browserTabs.Add(tab);
        SelectTab(tab);
        await NavigateTabAsync(tab, url);
    }

    private async Task NavigateInActiveTabAsync(string url)
    {
        if (_activeTab == null)
        {
            await OpenNewBrowserTabAsync(url);
            return;
        }
        await NavigateTabAsync(_activeTab, url);
    }

    private async Task NavigateTabAsync(BrowserTabEntry tab, string url)
    {
        try
        {
            tab.IsLoading = url != "about:newtab";
            bool ok = await InitializeTabWebViewAsync(tab);
            if (!ok)
            {
                tab.IsLoading = false;
                if (_webViewUnavailable)
                    _vm.StatusBanner = "Edge WebView2 Runtime not found on this PC; opened in external browser.";
                if (url != "about:newtab")
                    OpenExternalFallback(url);
                return;
            }

            if (url == "about:newtab")
            {
                tab.Title = "New Tab";
                tab.Url = string.Empty;
                tab.IsLoading = false;
                tab.View!.CoreWebView2.NavigateToString(BuildNewTabGoogleHtml());
                if (tab == _activeTab)
                    _vm.EmbeddedUrl = string.Empty;
            }
            else
            {
                tab.View!.Source = new Uri(url);
            }
        }
        catch (Exception ex)
        {
            tab.IsLoading = false;
            _vm.Logger.Error("Embedded browser navigation error", ex);
            _vm.StatusBanner = $"In-app browser error: {ex.Message}";
        }
    }

    private string BuildNewTabGoogleHtml()
    {
        string localUrl = _vm.GetLocalhostUrl();
        string pmaUrl = _vm.GetPhpMyAdminUrl();
        string adminUrl = localUrl.TrimEnd('/') + "/admin.php";
        string siteLabel = System.Net.WebUtility.HtmlEncode(_vm.SiteDisplayName);
        return $$"""
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<title>New Tab</title>
<style>
  *{box-sizing:border-box;margin:0;padding:0}
  body{font-family:'Segoe UI',system-ui,sans-serif;background:#FBF7F0;color:#1F2937;height:100vh;display:flex;flex-direction:column;align-items:center;justify-content:center;padding:24px}
  .brand{font-size:38px;font-weight:700;letter-spacing:-1px;margin-bottom:20px}
  .g1{color:#2563EB}.g2{color:#DC2626}.g3{color:#D97706}.g4{color:#2563EB}.g5{color:#059669}.g6{color:#DC2626}
  .search-wrap{width:100%;max-width:560px;background:#FFFFFF;border:1px solid #E5DCCB;border-radius:28px;display:flex;align-items:center;padding:6px 10px 6px 18px;box-shadow:0 4px 16px rgba(15,23,42,0.06)}
  .search-wrap input{flex:1;border:none;outline:none;font-size:15px;background:transparent;color:#111827;padding:8px 0}
  .search-wrap button{background:#2563EB;color:#fff;border:none;border-radius:20px;padding:9px 20px;font-size:13.5px;font-weight:600;cursor:pointer}
  .search-wrap button:hover{background:#1D4ED8}
  .shortcuts{display:flex;gap:12px;margin-top:24px;flex-wrap:wrap;justify-content:center}
  .chip{text-decoration:none;background:#FFFFFF;border:1px solid #EBE3D4;color:#1F2937;padding:9px 18px;border-radius:12px;font-size:13px;font-weight:600;transition:all .15s}
  .chip:hover{background:#EEF4FF;border-color:#93C5FD;color:#1D4ED8}
  .sub{margin-top:16px;font-size:11.5px;color:#6B7280}
</style>
</head>
<body>
  <div class="brand"><span class="g1">G</span><span class="g2">o</span><span class="g3">o</span><span class="g4">g</span><span class="g5">l</span><span class="g6">e</span></div>
  <form class="search-wrap" action="https://www.google.com/search" method="get">
    <input type="text" name="q" placeholder="Search Google or type a URL..." autofocus autocomplete="off">
    <button type="submit">Search</button>
  </form>
  <div class="shortcuts">
    <a class="chip" href="{{localUrl}}">{{siteLabel}}</a>
    <a class="chip" href="{{adminUrl}}">Admin</a>
    <a class="chip" href="{{pmaUrl}}">phpMyAdmin</a>
    <a class="chip" href="https://www.google.com">Google Home</a>
  </div>
  <div class="sub">vngpServer Fast Tab &middot; Press Ctrl+T for New Tab, Ctrl+W to Close</div>
</body>
</html>
""";
    }

    private static string GetShortTitleFromUrl(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            if (uri.Host.Contains("google.", StringComparison.OrdinalIgnoreCase))
                return "Google";
            return string.IsNullOrEmpty(uri.Host) ? "Tab" : uri.Host;
        }
        return "Tab";
    }

    private void CloseBrowserTab(BrowserTabEntry tab)
    {
        int idx = _browserTabs.IndexOf(tab);
        if (idx < 0) return;

        try
        {
            if (tab.View != null)
            {
                WebViewHostGrid.Children.Remove(tab.View);
                tab.View.Dispose();
                tab.View = null;
            }
        }
        catch { }

        _browserTabs.RemoveAt(idx);

        if (_browserTabs.Count == 0)
        {
            _activeTab = null;
            _ = OpenNewBrowserTabAsync("about:newtab");
        }
        else if (ReferenceEquals(_activeTab, tab))
        {
            int nextIdx = Math.Clamp(idx - 1, 0, _browserTabs.Count - 1);
            SelectTab(_browserTabs[nextIdx]);
        }
    }

    private void NewTabBtn_Click(object sender, RoutedEventArgs e)
    {
        _ = OpenNewBrowserTabAsync("about:newtab");
    }

    private void CloseTabBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is BrowserTabEntry tab)
        {
            CloseBrowserTab(tab);
            e.Handled = true;
        }
    }

    private void BrowserTab_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is BrowserTabEntry tab)
        {
            SelectTab(tab);
        }
    }

    private void BrowserTab_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle && sender is FrameworkElement fe && fe.Tag is BrowserTabEntry tab)
        {
            CloseBrowserTab(tab);
            e.Handled = true;
        }
    }

    private void ResetAllWebViewsForNewHost()
    {
        foreach (var tab in _browserTabs.ToList())
        {
            try
            {
                if (tab.View != null)
                {
                    WebViewHostGrid.Children.Remove(tab.View);
                    tab.View.Dispose();
                    tab.View = null;
                }
            }
            catch { }
            tab.Ready = false;
        }
        _browserTabs.Clear();
        _activeTab = null;
        _sharedEnv = null;
    }

    private static void OpenExternalFallback(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    private void AddEnvVarModal_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (AddEnvVarModal.IsVisible)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => EnvVarNameBox.Focus());
        }
    }

    private void AddEnvVarBackdrop_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _vm.CloseAddEnvVarPopupCommand.Execute(null);
    }

    private void DownloadModalBackdrop_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _vm.CloseDownloadPopupCommand.Execute(null);
    }

    private void AddEnvVarCard_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }

    private void EnvVarPopupInput_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _vm.AddEnvVarCommand.CanExecute(null))
        {
            _vm.AddEnvVarCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            _vm.CloseAddEnvVarPopupCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void EmbeddedUrlBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _vm.NavigateEmbeddedUrlCommand.CanExecute(null))
        {
            _vm.NavigateEmbeddedUrlCommand.Execute(null);
            e.Handled = true;
        }
    }

    public void DisposeWebView()
    {
        ResetAllWebViewsForNewHost();
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState == WindowState.Minimized && _vm.Settings.Current.MinimizeToTray)
        {
            Hide();
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        var app = System.Windows.Application.Current as App;
        if (app != null && !app.IsActuallyExiting && _vm.Settings.Current.CloseToTray)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnClosing(e);
    }
}
