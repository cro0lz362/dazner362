using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace DAZNer
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        private const int WH_MOUSE_LL = 14;
        private const int WM_MOVE = 0x0003;
        private const int WM_SIZE = 0x0005;
        private const int WM_MOUSEMOVE = 0x0200;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_LBUTTONUP = 0x0202;
        private const int WM_SIZING = 0x0214;
        private const int WM_ENTERSIZEMOVE = 0x0231;
        private const int WM_EXITSIZEMOVE = 0x0232;
        private const int WM_DPICHANGED = 0x02E0;
        private const int WMSZ_LEFT = 1;
        private const int WMSZ_RIGHT = 2;
        private const int WMSZ_TOP = 3;
        private const int WMSZ_TOPLEFT = 4;
        private const int WMSZ_TOPRIGHT = 5;
        private const int WMSZ_BOTTOM = 6;
        private const int WMSZ_BOTTOMLEFT = 7;
        private const int WMSZ_BOTTOMRIGHT = 8;
        private const int VK_MENU = 0x12;
        private const uint GA_ROOT = 2;
        private const uint MONITOR_DEFAULTTONEAREST = 2;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_FRAMECHANGED = 0x0020;
        private static readonly IntPtr HWND_TOP = IntPtr.Zero;
        private static readonly IntPtr HWND_TOPMOST = new(-1);
        private const string HomeUrl = "https://www.dazn.com/";
        private const string ChromeUA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/157.0.0.0 Safari/537.36";

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int left;
            public int top;
            public int right;
            public int bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string? lpModuleName);

        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(POINT Point);

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ScreenToClient(IntPtr hWnd, ref POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern uint GetDoubleClickTime();

        [DllImport("user32.dll")]
        private static extern bool EnableWindow(IntPtr hWnd, bool bEnable);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        private IntPtr _windowHandle = IntPtr.Zero;
        private IntPtr _hookId = IntPtr.Zero;
        private LowLevelMouseProc? _hookProc;
        private WebView2? _secondWebView;
        private Task<CoreWebView2Environment>? _webViewEnvTask;

        private readonly bool _debugMode;
        private readonly string _debugLogPath;
        private readonly object _debugLogLock = new();
        private readonly string? _fillScript;

        private int _paneCount = 1;
        private int _focusedPane = 0;
        private bool _isDragging = false;
        private bool _isResizing = false;
        private bool _isNormalState = true;
        private bool _webViewDisabledForResize = false;
        private bool _isFullMonitor = false;
        private RECT _preFullMonitorRect;
        private WindowState _preFullMonitorWindowState = WindowState.Normal;
        private RECT _cachedWindowRect;
        private int _cachedTopResize = 4;
        private int _cachedSideResize = 6;
        private int _cachedStripBottom = 18;
        private POINT _dragStartCursor;
        private RECT _dragStartWindowRect;
        private long _lastClickTime = 0;
        private POINT _lastClickPoint;

        private double AspectRatio => (16.0 * _paneCount) / 9.0;

        public MainWindow()
        {
            string[] cmdArgs = Environment.GetCommandLineArgs();
            _debugMode = Array.Exists(cmdArgs, arg => string.Equals(arg, "--debug", StringComparison.Ordinal));
            _debugLogPath = Path.Combine(AppContext.BaseDirectory, "debug.log");

            string scriptPath = Path.Combine(AppContext.BaseDirectory, "fill-fullscreen.js");
            if (File.Exists(scriptPath))
            {
                try
                {
                    _fillScript = File.ReadAllText(scriptPath, Encoding.UTF8);
                }
                catch
                {
                    _fillScript = null;
                }
            }

            if (string.IsNullOrEmpty(_fillScript))
            {
                Console.Error.WriteLine("Falta fill-fullscreen.js junto al ejecutable; la pantalla completa no se emulara.");
                MessageBox.Show(
                    "La pantalla completa de DAZN no se emulará. Compila el proyecto para copiar shared/fill-fullscreen.js junto al ejecutable.",
                    "Falta fill-fullscreen.js",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }

            InitializeComponent();
            Loaded += (_, _) => _ = InitializePaneAsync(webView, 0, HomeUrl);
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            _windowHandle = new WindowInteropHelper(this).Handle;
            UpdateCachedWindowMetrics();
            HwndSource.FromHwnd(_windowHandle)?.AddHook(WndProc);

            _hookProc = HookCallback;
            using var curProcess = Process.GetCurrentProcess();
            using var curModule = curProcess.MainModule;
            _hookId = SetWindowsHookEx(WH_MOUSE_LL, _hookProc, GetModuleHandle(curModule?.ModuleName), 0);
        }

        protected override void OnStateChanged(EventArgs e)
        {
            base.OnStateChanged(e);
            _isNormalState = WindowState == WindowState.Normal;
            UpdateCachedWindowMetrics();
        }

        private void UpdateCachedWindowMetrics()
        {
            if (_windowHandle == IntPtr.Zero)
            {
                return;
            }

            GetWindowRect(_windowHandle, out _cachedWindowRect);
            double dpiScale = GetDpiForWindow(_windowHandle) / 96.0;
            if (dpiScale <= 0)
            {
                dpiScale = 1.0;
            }

            _cachedTopResize = (int)Math.Round(4 * dpiScale);
            _cachedSideResize = (int)Math.Round(6 * dpiScale);
            _cachedStripBottom = (int)Math.Round(18 * dpiScale);
        }

        protected override void OnClosed(EventArgs e)
        {
            if (_hookId != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hookId);
                _hookId = IntPtr.Zero;
            }

            if (_secondWebView != null)
            {
                _secondWebView.Dispose();
                _secondWebView = null;
            }

            webView.Dispose();
            base.OnClosed(e);
        }

        private void SetWebViewEnabled(bool enabled)
        {
            bool shouldDisable = !enabled;
            if (_webViewDisabledForResize == shouldDisable)
            {
                return;
            }

            IntPtr wvHandle = webView.Handle;
            if (wvHandle != IntPtr.Zero)
            {
                EnableWindow(wvHandle, enabled);
            }

            if (_secondWebView != null)
            {
                IntPtr secondHandle = _secondWebView.Handle;
                if (secondHandle != IntPtr.Zero)
                {
                    EnableWindow(secondHandle, enabled);
                }
            }

            _webViewDisabledForResize = shouldDisable;
        }

        private WebView2? GetPane(int index)
        {
            if (index == 0)
            {
                return webView;
            }
            if (index == 1)
            {
                return _secondWebView;
            }
            return null;
        }

        private Task<CoreWebView2Environment> GetWebViewEnvironmentAsync()
        {
            if (_webViewEnvTask == null)
            {
                string userDataFolder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "DAZNer");
                Directory.CreateDirectory(userDataFolder);
                var options = new CoreWebView2EnvironmentOptions
                {
                    AdditionalBrowserArguments = $"--user-agent=\"{ChromeUA}\""
                };
                _webViewEnvTask = CoreWebView2Environment.CreateAsync(null, userDataFolder, options);
            }
            return _webViewEnvTask;
        }

        private void WriteDebugLog(string message)
        {
            string line = $"[{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss 'UTC'}] {message}\n";
            lock (_debugLogLock)
            {
                try
                {
                    File.AppendAllText(_debugLogPath, line, new UTF8Encoding(false));
                }
                catch
                {
                }
            }
        }

        private async Task InitializePaneAsync(WebView2 pane, int index, string initialUrl)
        {
            pane.GotFocus += (_, _) =>
            {
                if (_focusedPane != index)
                {
                    FocusPane(index);
                }
            };

            try
            {
                var env = await GetWebViewEnvironmentAsync();
                if (index == 1 && pane != _secondWebView)
                {
                    return;
                }
                await pane.EnsureCoreWebView2Async(env);
            }
            catch
            {
                return;
            }

            if (pane.CoreWebView2 == null || (index == 1 && pane != _secondWebView))
            {
                return;
            }

            pane.CoreWebView2.Settings.AreDevToolsEnabled = _debugMode;
            pane.CoreWebView2.Settings.IsPasswordAutosaveEnabled = false;
            pane.CoreWebView2.Settings.IsGeneralAutofillEnabled = false;
            pane.CoreWebView2.Settings.UserAgent = ChromeUA;

            // Intercept HTTP requests to replace Sec-CH-UA headers that WebView2 sends
            // identifying itself as Microsoft Edge. DAZN reads these server-side to block
            // "outdated" browsers. We replace them with Chrome 136 values.
            pane.CoreWebView2.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            pane.CoreWebView2.WebResourceRequested += (_, reqArgs) =>
            {
                var request = reqArgs.Request;
                request.Headers.SetHeader("Sec-CH-UA",
                    "\"Chromium\";v=\"157\", \"Google Chrome\";v=\"157\", \"Not/A)Brand\";v=\"24\"");
                request.Headers.SetHeader("Sec-CH-UA-Full-Version-List",
                    "\"Chromium\";v=\"157.0.4341.60\", \"Google Chrome\";v=\"157.0.4341.60\", \"Not/A)Brand\";v=\"24.0.0.0\"");
                request.Headers.SetHeader("Sec-CH-UA-Mobile", "?0");
                request.Headers.SetHeader("Sec-CH-UA-Platform", "\"Windows\"");
            };

            if (_debugMode)
            {
                pane.CoreWebView2.WebMessageReceived += (_, args) =>
                {
                    try
                    {
                        string? msg = args.TryGetWebMessageAsString();
                        if (!string.IsNullOrEmpty(msg))
                        {
                            WriteDebugLog(msg);
                        }
                    }
                    catch
                    {
                    }
                };
            }

            // Orden de carga: primero las variables de la plataforma y al final el script compartido, que las lee al arrancar.
            // En WebView2 (AddScriptToExecuteOnDocumentCreatedAsync), document.head es null al inyectarse antes de parsear el HTML,
            // y al montar las rutas de su SPA DAZN puede retirar nodos <style> externos de <head>; este puente retiene el <style>
            // de fill-fullscreen.js hasta que <head> exista en el DOM, lo inserta en <head> y lo reinserta con un MutationObserver
            // si es retirado, sin tocar el script compartido.
            string headBridge = """
                (function () {
                  var d = Object.getOwnPropertyDescriptor(Document.prototype, 'head');
                  if (!d || !d.get) return;

                  var pending = [];

                  function flush() {
                    var head = d.get.call(document) || (document.documentElement && document.documentElement.querySelector('head'));
                    if (!head) return false;
                    for (var i = 0; i < pending.length; i++) {
                      var el = pending[i];
                      if (!head.contains(el)) {
                        head.appendChild(el);
                      }
                    }
                    return true;
                  }

                  if (!d.get.call(document)) {
                    Object.defineProperty(document, 'head', {
                      configurable: true,
                      enumerable: true,
                      get: function () {
                        var realHead = d.get.call(this);
                        if (realHead) {
                          try { delete document.head; } catch (e) {}
                          flush();
                          return realHead;
                        }
                        return {
                          appendChild: function (el) {
                            pending.push(el);
                            flush();
                            return el;
                          }
                        };
                      }
                    });
                  }

                  document.addEventListener('readystatechange', flush);
                  addEventListener('DOMContentLoaded', flush, { once: true });

                  var obs = new MutationObserver(function () {
                    var realHead = d.get.call(document);
                    if (realHead) {
                      try { delete document.head; } catch (e) {}
                    }
                    flush();
                  });
                  obs.observe(document, { childList: true, subtree: true });
                })();
                (function () {
                  var fmStyle = document.createElement('style');
                  fmStyle.textContent = `
                    html.__dazner-fullmon,
                    html.__dazner-fullmon body {
                      background: #000 !important;
                    }
                    html.__dazner-fullmon .__fs:not(:has([class*="multiview-container"])),
                    html.__dazner-fullmon .__fs:not(:has([class*="multiview-container"])) :has(video) {
                      width: 100% !important;
                      height: 100% !important;
                      max-width: none !important;
                      max-height: none !important;
                      min-height: 0 !important;
                      padding-top: 0 !important;
                      padding-bottom: 0 !important;
                      aspect-ratio: auto !important;
                      background-color: #000 !important;
                    }
                    html.__dazner-fullmon .__fs:not(:has([class*="multiview-container"])) video {
                      width: 100% !important;
                      height: 100% !important;
                      max-width: none !important;
                      max-height: none !important;
                      object-fit: contain !important;
                    }`;
                  (document.head || document.documentElement).appendChild(fmStyle);
                })();
                """;

            string platformBridge = _debugMode
                ? headBridge + "\nwindow.__daznerDebug = true; window.__daznerLog = function (m) { try { (window.__wv2 || window.chrome.webview).postMessage(String(m)); } catch (e) {} };"
                : headBridge + "\nwindow.__daznerDebug = false;";

            await pane.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(platformBridge);

            // Override navigator.userAgent and navigator.userAgentData so DAZN sees Chrome,
            // not Edge/WebView2. Also hide window.chrome.webview (WebView2-only API) so DAZN
            // cannot detect the embedded browser engine. Settings.UserAgent covers the HTTP
            // User-Agent header; this covers all JavaScript-side checks.
            // The brand version must match the real Chromium version that WebView2 ships
            // (Edge 157 ≈ Chromium 157) so there is no mismatch with the Sec-CH-UA headers
            // that the engine sends at the network level.
            await pane.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync("""
                (function () {
                  var UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/157.0.0.0 Safari/537.36";
                  try { Object.defineProperty(navigator, 'userAgent', { get: function () { return UA; }, configurable: true }); } catch (e) {}
                  try { Object.defineProperty(navigator, 'appVersion', { get: function () { return UA.slice(UA.indexOf('/') + 1); }, configurable: true }); } catch (e) {}
                  try {
                    var brands = [
                      { brand: "Chromium",       version: "157" },
                      { brand: "Google Chrome",  version: "157" },
                      { brand: "Not/A)Brand",    version: "24"  }
                    ];
                    var fullList = [
                      { brand: "Chromium",       version: "157.0.4341.60" },
                      { brand: "Google Chrome",  version: "157.0.4341.60" },
                      { brand: "Not/A)Brand",    version: "24.0.0.0" }
                    ];
                    var uaData = {
                      brands:   brands,
                      mobile:   false,
                      platform: "Windows",
                      getHighEntropyValues: function (hints) {
                        return Promise.resolve({
                          brands:          brands,
                          fullVersionList: fullList,
                          mobile:          false,
                          platform:        "Windows",
                          platformVersion: "15.0.0",
                          architecture:    "x86",
                          bitness:         "64",
                          model:           "",
                          uaFullVersion:   "157.0.4341.60"
                        });
                      },
                      toJSON: function () {
                        return { brands: brands, mobile: false, platform: "Windows" };
                      }
                    };
                    Object.defineProperty(navigator, 'userAgentData', { get: function () { return uaData; }, configurable: true });
                  } catch (e) {}
                  // Hide the WebView2-only API so DAZN cannot detect we are not a real browser.
                  // Keep a private reference for our own debug bridge.
                  if (window.chrome && window.chrome.webview) {
                    window.__wv2 = window.chrome.webview;
                    try {
                      Object.defineProperty(window.chrome, 'webview', { get: function () { return undefined; }, configurable: true });
                    } catch (e) {
                      try { delete window.chrome.webview; } catch (e2) {}
                    }
                  }
                })();
                """);

            if (_debugMode)
            {
                await pane.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync($"if (window === window.top) {{ window.__pane = {index}; }}");
            }

            if (!string.IsNullOrEmpty(_fillScript))
            {
                await pane.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(_fillScript);
            }

            if (pane.CoreWebView2 == null || (index == 1 && pane != _secondWebView))
            {
                return;
            }

            pane.CoreWebView2.NewWindowRequested += async (_, args) =>
            {
                if (_debugMode)
                {
                    WriteDebugLog($"NewWindowRequested: uri='{args.Uri}', hasSize={args.WindowFeatures.HasSize}, w={args.WindowFeatures.Width}, h={args.WindowFeatures.Height}");
                }

                bool isPopup = args.WindowFeatures.HasSize ||
                               (args.Uri != null && (
                                   args.Uri.Contains("accounts.google.com", StringComparison.OrdinalIgnoreCase) ||
                                   args.Uri.Contains("appleid.apple.com", StringComparison.OrdinalIgnoreCase) ||
                                   args.Uri.Contains("oauth", StringComparison.OrdinalIgnoreCase) ||
                                   args.Uri.Contains("signin", StringComparison.OrdinalIgnoreCase) ||
                                   args.Uri.Contains("login", StringComparison.OrdinalIgnoreCase)
                               ));

                if (isPopup)
                {
                    var deferral = args.GetDeferral();
                    try
                    {
                        var popupWin = new Window
                        {
                            Title = "Iniciar sesión",
                            Width = args.WindowFeatures.HasSize && args.WindowFeatures.Width >= 300 ? args.WindowFeatures.Width : 520,
                            Height = args.WindowFeatures.HasSize && args.WindowFeatures.Height >= 300 ? args.WindowFeatures.Height : 650,
                            WindowStartupLocation = WindowStartupLocation.CenterOwner,
                            Owner = this,
                            ResizeMode = ResizeMode.CanResize
                        };

                        var popupWv = new WebView2();
                        popupWin.Content = popupWv;

                        new System.Windows.Interop.WindowInteropHelper(popupWin).EnsureHandle();
                        popupWin.Show();

                        var env = await GetWebViewEnvironmentAsync();
                        await popupWv.EnsureCoreWebView2Async(env);

                        popupWv.CoreWebView2.Settings.UserAgent = ChromeUA;
                        popupWv.CoreWebView2.WindowCloseRequested += (_, _) =>
                        {
                            popupWin.Dispatcher.Invoke(() => popupWin.Close());
                        };

                        args.NewWindow = popupWv.CoreWebView2;
                        deferral.Complete();
                    }
                    catch (Exception ex)
                    {
                        if (_debugMode)
                        {
                            WriteDebugLog($"Popup error: {ex.Message}");
                        }
                        deferral.Complete();
                    }
                }
                else
                {
                    args.Handled = true;
                    if (!string.IsNullOrWhiteSpace(args.Uri))
                    {
                        pane.CoreWebView2.Navigate(args.Uri);
                    }
                }
            };

            pane.CoreWebView2.NavigationCompleted += async (_, _) =>
            {
                if (_isFullMonitor)
                {
                    try
                    {
                        await pane.CoreWebView2.ExecuteScriptAsync(
                            "document.documentElement && document.documentElement.classList.toggle('__dazner-fullmon', true);");
                    }
                    catch { }
                }
            };

            if (_debugMode)
            {
                pane.CoreWebView2.NavigationCompleted += async (_, navArgs) =>
                {
                    try
                    {
                        string hasStyle = await pane.CoreWebView2.ExecuteScriptAsync(
                            "[...document.querySelectorAll('style')].some(s => s.textContent.includes('.__fs'))");
                        string computedPos = await pane.CoreWebView2.ExecuteScriptAsync(
                            "(() => { var d = document.createElement('div'); d.className = '__fs'; (document.body || document.documentElement).appendChild(d); var p = getComputedStyle(d).position; d.remove(); return p; })()");
                        WriteDebugLog($"{{\"ev\":\"style-check\",\"pane\":{index},\"hasStyle\":{hasStyle},\"computedPos\":{computedPos}}}");
                    }
                    catch { }
                };
            }

            SyncAudio();
            pane.CoreWebView2.Navigate(initialUrl);
        }

        public void FocusPane(int index)
        {
            if (index < 0 || index >= _paneCount)
            {
                index = 0;
            }

            _focusedPane = index;
            GetPane(index)?.Focus();
            SyncAudio();
        }

        public void NextPane()
        {
            if (_paneCount > 1)
            {
                FocusPane((_focusedPane + 1) % _paneCount);
            }
        }

        private void SyncAudio()
        {
            if (_paneCount <= 1)
            {
                if (webView.CoreWebView2 != null)
                {
                    webView.CoreWebView2.IsMuted = false;
                }
                return;
            }

            for (int i = 0; i < _paneCount; i++)
            {
                var pane = GetPane(i);
                if (pane?.CoreWebView2 != null)
                {
                    pane.CoreWebView2.IsMuted = (i != _focusedPane);
                }
            }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_MOVE || msg == WM_SIZE || msg == WM_DPICHANGED)
            {
                UpdateCachedWindowMetrics();
            }
            else if (msg == WM_ENTERSIZEMOVE)
            {
                _isResizing = true;
            }
            else if (msg == WM_EXITSIZEMOVE)
            {
                _isResizing = false;
                UpdateCachedWindowMetrics();
                SetWebViewEnabled(true);
            }
            else if (msg == WM_SIZING)
            {
                int edge = wParam.ToInt32();
                RECT rect = Marshal.PtrToStructure<RECT>(lParam);
                double ratio = AspectRatio;
                int minWidth = 320 * _paneCount;
                int minHeight = (int)Math.Round(minWidth / ratio);

                int width = rect.right - rect.left;
                int height = rect.bottom - rect.top;

                switch (edge)
                {
                    case WMSZ_LEFT:
                    case WMSZ_RIGHT:
                        if (width < minWidth)
                        {
                            if (edge == WMSZ_LEFT)
                            {
                                rect.left = rect.right - minWidth;
                            }
                            else
                            {
                                rect.right = rect.left + minWidth;
                            }
                            width = minWidth;
                        }
                        rect.bottom = rect.top + (int)Math.Round(width / ratio);
                        break;

                    case WMSZ_TOP:
                    case WMSZ_BOTTOM:
                        if (height < minHeight)
                        {
                            if (edge == WMSZ_TOP)
                            {
                                rect.top = rect.bottom - minHeight;
                            }
                            else
                            {
                                rect.bottom = rect.top + minHeight;
                            }
                            height = minHeight;
                        }
                        rect.right = rect.left + (int)Math.Round(height * ratio);
                        break;

                    case WMSZ_TOPLEFT:
                    case WMSZ_TOPRIGHT:
                        if (width < minWidth)
                        {
                            if (edge == WMSZ_TOPLEFT)
                            {
                                rect.left = rect.right - minWidth;
                            }
                            else
                            {
                                rect.right = rect.left + minWidth;
                            }
                            width = minWidth;
                        }
                        rect.top = rect.bottom - (int)Math.Round(width / ratio);
                        break;

                    case WMSZ_BOTTOMLEFT:
                    case WMSZ_BOTTOMRIGHT:
                        if (width < minWidth)
                        {
                            if (edge == WMSZ_BOTTOMLEFT)
                            {
                                rect.left = rect.right - minWidth;
                            }
                            else
                            {
                                rect.right = rect.left + minWidth;
                            }
                            width = minWidth;
                        }
                        rect.bottom = rect.top + (int)Math.Round(width / ratio);
                        break;
                }

                Marshal.StructureToPtr(rect, lParam, false);
                handled = true;
                return (IntPtr)1;
            }

            return IntPtr.Zero;
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && _windowHandle != IntPtr.Zero)
            {
                int msg = wParam.ToInt32();

                if (_isDragging)
                {
                    if (msg == WM_MOUSEMOVE)
                    {
                        var moveStruct = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                        int dx = moveStruct.pt.x - _dragStartCursor.x;
                        int dy = moveStruct.pt.y - _dragStartCursor.y;
                        SetWindowPos(
                            _windowHandle,
                            IntPtr.Zero,
                            _dragStartWindowRect.left + dx,
                            _dragStartWindowRect.top + dy,
                            0,
                            0,
                            SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                    }
                    else if (msg == WM_LBUTTONUP)
                    {
                        _isDragging = false;
                        return (IntPtr)1;
                    }
                }
                else if (msg == WM_MOUSEMOVE && !_isResizing)
                {
                    bool onBorder = false;

                    if (_isNormalState && !_isFullMonitor)
                    {
                        var moveStruct = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                        int relX = moveStruct.pt.x - _cachedWindowRect.left;
                        int relY = moveStruct.pt.y - _cachedWindowRect.top;
                        int winW = _cachedWindowRect.right - _cachedWindowRect.left;
                        int winH = _cachedWindowRect.bottom - _cachedWindowRect.top;

                        if (relX >= 0 && relX < winW && relY >= 0 && relY < winH)
                        {
                            if (relX < _cachedSideResize || relX >= winW - _cachedSideResize ||
                                relY < _cachedTopResize || relY >= winH - _cachedSideResize)
                            {
                                bool isAltDown = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;
                                if (!isAltDown)
                                {
                                    onBorder = true;
                                }
                            }
                        }
                    }

                    SetWebViewEnabled(!onBorder);
                }
                else if (msg == WM_LBUTTONDOWN)
                {
                    var hookStruct = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                    IntPtr hwndAtPt = WindowFromPoint(hookStruct.pt);

                    if (hwndAtPt != IntPtr.Zero && GetAncestor(hwndAtPt, GA_ROOT) == _windowHandle)
                    {
                        var pt = hookStruct.pt;
                        ScreenToClient(_windowHandle, ref pt);
                        GetClientRect(_windowHandle, out RECT clientRect);

                        if (pt.x >= 0 && pt.x < clientRect.right && pt.y >= 0 && pt.y < clientRect.bottom)
                        {
                            bool inTopStrip = pt.y >= _cachedTopResize && pt.y < _cachedStripBottom &&
                                              pt.x >= _cachedSideResize && pt.x < (clientRect.right - _cachedSideResize);
                            bool isAltDown = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;

                            if (inTopStrip)
                            {
                                SetWebViewEnabled(true);
                                long now = Environment.TickCount64;
                                uint doubleClickTime = GetDoubleClickTime();
                                bool isDoubleClick = (now - _lastClickTime <= doubleClickTime) &&
                                                     Math.Abs(pt.x - _lastClickPoint.x) <= 6 &&
                                                     Math.Abs(pt.y - _lastClickPoint.y) <= 6;
                                _lastClickTime = now;
                                _lastClickPoint = pt;

                                if (isDoubleClick)
                                {
                                    _lastClickTime = 0;
                                    _isDragging = false;
                                    Dispatcher.InvokeAsync(() =>
                                    {
                                        if (_isFullMonitor)
                                        {
                                            ToggleFullMonitor();
                                        }
                                        else
                                        {
                                            WindowState = (WindowState == WindowState.Maximized) ? WindowState.Normal : WindowState.Maximized;
                                        }
                                    });
                                    return (IntPtr)1;
                                }

                                SetForegroundWindow(_windowHandle);
                                if (WindowState != WindowState.Maximized && !_isFullMonitor && GetWindowRect(_windowHandle, out _dragStartWindowRect))
                                {
                                    _dragStartCursor = hookStruct.pt;
                                    _isDragging = true;
                                    return (IntPtr)1;
                                }
                            }
                            else if (isAltDown)
                            {
                                SetWebViewEnabled(true);
                                SetForegroundWindow(_windowHandle);
                                if (WindowState != WindowState.Maximized && !_isFullMonitor && GetWindowRect(_windowHandle, out _dragStartWindowRect))
                                {
                                    _dragStartCursor = hookStruct.pt;
                                    _isDragging = true;
                                    return (IntPtr)1;
                                }
                            }
                            else if (_paneCount == 2)
                            {
                                int halfWidth = clientRect.right / 2;
                                int clickedPane = (pt.x >= halfWidth + 4) ? 1 : (pt.x < halfWidth - 4 ? 0 : _focusedPane);
                                if (clickedPane != _focusedPane)
                                {
                                    Dispatcher.InvokeAsync(() => FocusPane(clickedPane));
                                }
                            }
                        }
                    }
                }
            }
            return CallNextHookEx(_hookId, nCode, wParam, lParam);
        }

        public void FillAndCenter()
        {
            if (_windowHandle == IntPtr.Zero)
            {
                return;
            }

            _isFullMonitor = false;
            SyncFullMonitorCss();

            if (WindowState == WindowState.Maximized)
            {
                WindowState = WindowState.Normal;
            }

            IntPtr hMonitor = MonitorFromWindow(_windowHandle, MONITOR_DEFAULTTONEAREST);
            if (hMonitor == IntPtr.Zero)
            {
                return;
            }

            var monitorInfo = new MONITORINFO
            {
                cbSize = Marshal.SizeOf<MONITORINFO>()
            };

            if (!GetMonitorInfo(hMonitor, ref monitorInfo))
            {
                return;
            }

            RECT work = monitorInfo.rcWork;
            int workWidth = work.right - work.left;
            int workHeight = work.bottom - work.top;
            if (workWidth <= 0 || workHeight <= 0)
            {
                return;
            }

            double ratio = AspectRatio;
            int targetWidth = (int)Math.Round(Math.Min((double)workWidth, workHeight * ratio));
            int targetHeight = (int)Math.Round(targetWidth / ratio);
            if (targetHeight > workHeight)
            {
                targetHeight = workHeight;
                targetWidth = (int)Math.Round(targetHeight * ratio);
            }

            int targetX = work.left + (workWidth - targetWidth) / 2;
            int targetY = work.top + (workHeight - targetHeight) / 2;

            SetWindowPos(
                _windowHandle,
                IntPtr.Zero,
                targetX,
                targetY,
                targetWidth,
                targetHeight,
                SWP_NOZORDER | SWP_NOACTIVATE);
        }

        public void ToggleAlwaysOnTop()
        {
            Topmost = !Topmost;
        }

        public void ToggleFullMonitor()
        {
            if (_windowHandle == IntPtr.Zero)
            {
                return;
            }

            if (_isFullMonitor)
            {
                _isFullMonitor = false;
                if (_preFullMonitorWindowState == WindowState.Maximized)
                {
                    WindowState = WindowState.Maximized;
                }
                else
                {
                    int restoreW = _preFullMonitorRect.right - _preFullMonitorRect.left;
                    int restoreH = _preFullMonitorRect.bottom - _preFullMonitorRect.top;
                    if (restoreW > 0 && restoreH > 0)
                    {
                        SetWindowPos(
                            _windowHandle,
                            Topmost ? HWND_TOPMOST : HWND_TOP,
                            _preFullMonitorRect.left,
                            _preFullMonitorRect.top,
                            restoreW,
                            restoreH,
                            SWP_FRAMECHANGED);
                    }
                }
                UpdateCachedWindowMetrics();
                SyncFullMonitorCss();
                return;
            }

            IntPtr hMonitor = MonitorFromWindow(_windowHandle, MONITOR_DEFAULTTONEAREST);
            if (hMonitor == IntPtr.Zero)
            {
                return;
            }

            var monitorInfo = new MONITORINFO
            {
                cbSize = Marshal.SizeOf<MONITORINFO>()
            };
            if (!GetMonitorInfo(hMonitor, ref monitorInfo))
            {
                return;
            }

            RECT mon = monitorInfo.rcMonitor;
            int monWidth = mon.right - mon.left;
            int monHeight = mon.bottom - mon.top;
            if (monWidth <= 0 || monHeight <= 0)
            {
                return;
            }

            _preFullMonitorWindowState = WindowState;
            if (WindowState == WindowState.Normal)
            {
                GetWindowRect(_windowHandle, out _preFullMonitorRect);
            }
            else if (WindowState == WindowState.Maximized)
            {
                WindowState = WindowState.Normal;
            }

            _isFullMonitor = true;
            SetWebViewEnabled(true);
            SetWindowPos(
                _windowHandle,
                Topmost ? HWND_TOPMOST : HWND_TOP,
                mon.left,
                mon.top,
                monWidth,
                monHeight,
                SWP_FRAMECHANGED);
            SetForegroundWindow(_windowHandle);
            UpdateCachedWindowMetrics();
            SyncFullMonitorCss();
        }

        private void SyncFullMonitorCss()
        {
            string active = _isFullMonitor ? "true" : "false";
            string js = $"document.documentElement && document.documentElement.classList.toggle('__dazner-fullmon', {active}); window.dispatchEvent(new Event('resize'));";
            for (int i = 0; i < _paneCount; i++)
            {
                var pane = GetPane(i);
                if (pane?.CoreWebView2 != null)
                {
                    _ = pane.CoreWebView2.ExecuteScriptAsync(js);
                }
            }
        }

        public void SetPaneCount(int count)
        {
            if (count == _paneCount || (count != 1 && count != 2))
            {
                return;
            }

            _paneCount = count;
            ResizeWindowForPanes(count);

            if (count == 2)
            {
                var pane1 = new WebView2
                {
                    DefaultBackgroundColor = System.Drawing.Color.Black
                };
                Grid.SetColumn(pane1, 2);
                panesGrid.Children.Add(pane1);
                _secondWebView = pane1;
                _ = InitializePaneAsync(pane1, 1, HomeUrl);

                colGap.Width = new GridLength(8);
                colPane1.Width = new GridLength(1, GridUnitType.Star);
            }
            else
            {
                colGap.Width = new GridLength(0);
                colPane1.Width = new GridLength(0);

                if (_secondWebView != null)
                {
                    var paneToDispose = _secondWebView;
                    _secondWebView = null;
                    try
                    {
                        paneToDispose.CoreWebView2?.Stop();
                    }
                    catch
                    {
                    }
                    panesGrid.Children.Remove(paneToDispose);
                    paneToDispose.Dispose();
                }
            }

            if (_focusedPane >= count)
            {
                FocusPane(0);
            }
            else
            {
                SyncAudio();
            }
        }

        private void ResizeWindowForPanes(int count)
        {
            if (_windowHandle == IntPtr.Zero)
            {
                return;
            }

            _isFullMonitor = false;
            SyncFullMonitorCss();

            if (WindowState == WindowState.Maximized)
            {
                WindowState = WindowState.Normal;
            }

            if (!GetWindowRect(_windowHandle, out RECT oldRect))
            {
                return;
            }

            int oldWidth = oldRect.right - oldRect.left;
            int maxW = oldWidth * 2;
            RECT work = oldRect;
            bool hasMonitorWork = false;

            IntPtr hMonitor = MonitorFromWindow(_windowHandle, MONITOR_DEFAULTTONEAREST);
            if (hMonitor != IntPtr.Zero)
            {
                var monitorInfo = new MONITORINFO
                {
                    cbSize = Marshal.SizeOf<MONITORINFO>()
                };
                if (GetMonitorInfo(hMonitor, ref monitorInfo))
                {
                    work = monitorInfo.rcWork;
                    maxW = work.right - work.left;
                    hasMonitorWork = true;
                }
            }

            double ratio = AspectRatio;
            double scaledW = oldWidth * (count == 2 ? 2.0 : 0.5);
            int targetWidth = (int)Math.Round(Math.Min(Math.Max(scaledW, 640.0), maxW));
            int targetHeight = (int)Math.Round(targetWidth / ratio);

            int targetX = oldRect.left;
            int targetY = oldRect.top;

            if (hasMonitorWork)
            {
                if (targetX + targetWidth > work.right)
                {
                    targetX = Math.Max(work.left, work.right - targetWidth);
                }
                if (targetY + targetHeight > work.bottom)
                {
                    targetY = Math.Max(work.top, work.bottom - targetHeight);
                }
            }

            SetWindowPos(
                _windowHandle,
                IntPtr.Zero,
                targetX,
                targetY,
                targetWidth,
                targetHeight,
                SWP_NOZORDER | SWP_NOACTIVATE);
            UpdateCachedWindowMetrics();
        }

        public void OpenUrlDialog()
        {
            var activePane = GetPane(_focusedPane);
            if (activePane == null)
            {
                return;
            }

            string currentUrl = activePane.CoreWebView2?.Source ?? activePane.Source?.AbsoluteUri ?? HomeUrl;

            var dialog = new Window
            {
                Title = $"Abrir URL en el panel {_focusedPane + 1}",
                Owner = this,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                SizeToContent = SizeToContent.WidthAndHeight,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                Topmost = Topmost
            };

            var rootPanel = new StackPanel
            {
                Margin = new Thickness(16)
            };

            var label = new TextBlock
            {
                Text = $"Abrir URL en el panel {_focusedPane + 1}",
                Margin = new Thickness(0, 0, 0, 8)
            };

            var textBox = new TextBox
            {
                Width = 420,
                Text = currentUrl,
                Margin = new Thickness(0, 0, 0, 12)
            };

            var buttonPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            var openButton = new Button
            {
                Content = "Abrir",
                Width = 80,
                IsDefault = true,
                Margin = new Thickness(0, 0, 8, 0)
            };
            openButton.Click += (_, _) => dialog.DialogResult = true;

            var cancelButton = new Button
            {
                Content = "Cancelar",
                Width = 80,
                IsCancel = true
            };

            buttonPanel.Children.Add(openButton);
            buttonPanel.Children.Add(cancelButton);

            rootPanel.Children.Add(label);
            rootPanel.Children.Add(textBox);
            rootPanel.Children.Add(buttonPanel);
            dialog.Content = rootPanel;

            dialog.SourceInitialized += (_, _) =>
            {
                textBox.Focus();
                textBox.SelectAll();
            };

            if (dialog.ShowDialog() == true)
            {
                string input = textBox.Text.Trim();
                if (!string.IsNullOrEmpty(input))
                {
                    if (!input.Contains("://", StringComparison.Ordinal))
                    {
                        input = "https://" + input;
                    }

                    if (Uri.TryCreate(input, UriKind.Absolute, out Uri? targetUri))
                    {
                        if (activePane.CoreWebView2 != null)
                        {
                            activePane.CoreWebView2.Navigate(targetUri.AbsoluteUri);
                        }
                        else
                        {
                            activePane.Source = targetUri;
                        }
                    }
                }
            }
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (Keyboard.Modifiers == ModifierKeys.Control)
            {
                if (e.Key == Key.D1 || e.Key == Key.NumPad1)
                {
                    SetPaneCount(1);
                    e.Handled = true;
                }
                else if (e.Key == Key.D2 || e.Key == Key.NumPad2)
                {
                    SetPaneCount(2);
                    e.Handled = true;
                }
                else if (e.Key == Key.Oem3 || e.Key == Key.Oem5 || e.Key == Key.Oem1 || e.Key == Key.Tab)
                {
                    NextPane();
                    e.Handled = true;
                }
                else if (e.Key == Key.L)
                {
                    OpenUrlDialog();
                    e.Handled = true;
                }
                else if (e.Key == Key.F)
                {
                    FillAndCenter();
                    e.Handled = true;
                }
                else if (e.Key == Key.T)
                {
                    ToggleAlwaysOnTop();
                    e.Handled = true;
                }
                else if (e.Key == Key.R)
                {
                    GetPane(_focusedPane)?.CoreWebView2?.Reload();
                    e.Handled = true;
                }
                else if (e.Key == Key.H)
                {
                    var activePane = GetPane(_focusedPane);
                    if (activePane?.CoreWebView2 != null)
                    {
                        activePane.CoreWebView2.Navigate(HomeUrl);
                    }
                    e.Handled = true;
                }
                else if (e.Key == Key.W)
                {
                    Close();
                    e.Handled = true;
                }
                else if (e.Key == Key.Q)
                {
                    Application.Current.Shutdown();
                    e.Handled = true;
                }
            }
            else if (_debugMode && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.I)
            {
                GetPane(_focusedPane)?.CoreWebView2?.OpenDevToolsWindow();
                e.Handled = true;
            }
            else if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.F11)
            {
                ToggleFullMonitor();
                e.Handled = true;
            }
            else if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.Escape)
            {
                var activePane = GetPane(_focusedPane);
                if (activePane?.CoreWebView2 != null)
                {
                    _ = activePane.CoreWebView2.ExecuteScriptAsync("if (document.fullscreenElement) { document.exitFullscreen(); }");
                }
            }
        }
    }
}
