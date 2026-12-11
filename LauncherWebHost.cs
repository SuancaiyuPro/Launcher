using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;

namespace Gta6LaptopLauncher
{
    internal static class LauncherWebDependencies
    {
        private static readonly string SdkDirectory = Path.Combine(Launcher.State, "webview2-sdk", "1.0.4370.26");
        private static readonly Lazy<Assembly> Core = new Lazy<Assembly>(() => ReadModule("Core"));
        private static readonly Lazy<Assembly> WinForms = new Lazy<Assembly>(() => ReadModule("WinForms"));

        internal static void Register()
        {
            AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs args)
            {
                var name = new AssemblyName(args.Name).Name;
                if (name == "Microsoft.Web.WebView2.Core") return Core.Value;
                if (name == "Microsoft.Web.WebView2.WinForms") return WinForms.Value;
                return null;
            };
        }

        private static Assembly ReadModule(string name)
        {
            using (var module = typeof(LauncherWebDependencies).Assembly.GetManifestResourceStream("LauncherSdk." + name + ".dll"))
            using (var buffer = new MemoryStream())
            {
                if (module == null) throw new InvalidOperationException("启动器缺少 WebView2 组件。");
                module.CopyTo(buffer);
                return Assembly.Load(buffer.ToArray());
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void ConfigureLoader()
        {
            Extract("LauncherSdk.WebView2Loader.dll", SdkDirectory, "WebView2Loader.dll");
            Extract("LauncherSdk.LICENSE.txt", SdkDirectory, "Microsoft-WebView2-LICENSE.txt");
            Extract("LauncherSdk.NOTICE.txt", SdkDirectory, "Microsoft-WebView2-NOTICE.txt");
            Extract("LauncherWeb.licenses.txt", SdkDirectory, "React-Third-Party-Licenses.txt");
            CoreWebView2Environment.SetLoaderDllFolderPath(SdkDirectory);
        }

        internal static string Extract(string resource, string folder, string name)
        {
            using (var input = typeof(LauncherWebDependencies).Assembly.GetManifestResourceStream(resource))
            using (var hash = System.Security.Cryptography.SHA256.Create())
            {
                if (input == null) throw new InvalidDataException("启动器缺少组件。" + name);
                var expected = BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "");
                Directory.CreateDirectory(folder);
                if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("组件目录不能是重定向路径。");
                var destination = Path.Combine(folder, name);
                if (File.Exists(destination))
                {
                    if ((File.GetAttributes(destination) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("组件文件不能是重定向路径。" + name);
                    if (Launcher.Sha256(destination) == expected) return destination;
                }
                var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    input.Position = 0;
                    using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        input.CopyTo(output);
                    if (File.Exists(destination)) File.Replace(temporary, destination, null);
                    else File.Move(temporary, destination);
                    return destination;
                }
                finally { File.Delete(temporary); }
            }
        }
    }

    internal sealed class UiCommand
    {
        public string Action { get; set; }
        public string Value { get; set; }
        public bool? Checked { get; set; }
        public string Key { get; set; }
        public VideoOptions Video { get; set; }
    }

    internal sealed partial class LauncherWindow
    {
        private const string Origin = "https://launcher.gta6.invalid";
        private const string Entry = Origin + "/index.html";
        private const string Personalize = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        private const string ContentPolicy = "default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; "
            + "img-src 'self' data: blob:; font-src 'self'; connect-src 'none'; frame-ancestors 'none'; "
            + "base-uri 'none'; form-action 'none'; object-src 'none'";

        private static readonly Dictionary<string, string> ContentTypes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "/index.html", "text/html; charset=utf-8" },
            { "/app.js", "text/javascript; charset=utf-8" },
            { "/app.css", "text/css; charset=utf-8" },
            { "/coastal-night.png", "image/png" },
            { "/licenses.txt", "text/plain; charset=utf-8" }
        };

        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 65536, RecursionLimit = 8 };
        private WebView2 browser;
        private bool pageReady;
        private double windowScale;
        private Size lastNormalSize;
        private bool lastMaximized;

        [DllImport("user32.dll")]
        private static extern uint GetDpiForSystem();

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        private static bool DarkDesktop()
        {
            return !Equals(Registry.GetValue(Personalize, "AppsUseLightTheme", 0), 1);
        }

        private void BuildHost()
        {
            windowScale = Math.Max(1, GetDpiForSystem() / 96.0);
            SuspendLayout();
            AutoScaleMode = AutoScaleMode.None;
            Text = "Xbox 兼容层启动器";
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = DarkDesktop() ? Color.FromArgb(13, 20, 37) : Color.FromArgb(243, 246, 253);
            Icon = Icon.ExtractAssociatedIcon(typeof(LauncherWindow).Assembly.Location);
            var bounds = Screen.PrimaryScreen.WorkingArea.Size;
            var minFrame = SizeFromClientSize(ScaleSize(704, 518));
            MinimumSize = new Size(Math.Min(minFrame.Width, bounds.Width), Math.Min(minFrame.Height, bounds.Height));
            var requested = SizeFromClientSize(ScaleSize(preferences.WindowWidth, preferences.WindowHeight));
            Size = new Size(Math.Min(requested.Width, bounds.Width), Math.Min(requested.Height, bounds.Height));
            lastNormalSize = ClientSize;
            lastMaximized = preferences.WindowMaximized;
            if (lastMaximized) WindowState = FormWindowState.Maximized;
            Resize += delegate
            {
                if (WindowState == FormWindowState.Minimized) return;
                lastMaximized = WindowState == FormWindowState.Maximized;
                if (!lastMaximized) lastNormalSize = ClientSize;
            };
            browser = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = BackColor, AllowExternalDrop = false };
            Controls.Add(browser);
            ResumeLayout(true);
        }

        private Size ScaleSize(int width, int height)
        {
            return new Size((int)Math.Round(width * windowScale), (int)Math.Round(height * windowScale));
        }

        private bool RememberWindowSize()
        {
            var width = (int)Math.Round(lastNormalSize.Width / windowScale);
            var height = (int)Math.Round(lastNormalSize.Height / windowScale);
            if (preferences.WindowWidth == width && preferences.WindowHeight == height &&
                preferences.WindowMaximized == lastMaximized) return false;
            preferences.WindowWidth = width;
            preferences.WindowHeight = height;
            preferences.WindowMaximized = lastMaximized;
            return true;
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ApplyWindowTheme();
            SystemEvents.UserPreferenceChanged += DesktopPreferenceChanged;
            try
            {
                var profile = Path.Combine(stateDirectory, "webview2");
                var environment = await OpenWebEnvironment(profile);
                if (environment == null) { Close(); return; }
                if (IsDisposed) return;
                await browser.EnsureCoreWebView2Async(environment);
                if (IsDisposed) return;
                var core = browser.CoreWebView2;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.Settings.AreBrowserAcceleratorKeysEnabled = false;
                core.Settings.IsZoomControlEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.IsPasswordAutosaveEnabled = false;
                core.Settings.IsGeneralAutofillEnabled = false;
                core.Settings.AreHostObjectsAllowed = false;
                core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
                core.WebResourceRequested += ServeAsset;
                core.NavigationStarting += delegate(object sender, CoreWebView2NavigationStartingEventArgs args)
                {
                    args.Cancel = !String.Equals(args.Uri, Entry, StringComparison.Ordinal);
                    if (!args.Cancel) pageReady = false;
                };
                core.FrameNavigationStarting += delegate(object sender, CoreWebView2NavigationStartingEventArgs args) { args.Cancel = true; };
                core.NewWindowRequested += delegate(object sender, CoreWebView2NewWindowRequestedEventArgs args) { args.Handled = true; };
                core.PermissionRequested += delegate(object sender, CoreWebView2PermissionRequestedEventArgs args) { args.State = CoreWebView2PermissionState.Deny; };
                core.DownloadStarting += delegate(object sender, CoreWebView2DownloadStartingEventArgs args) { args.Cancel = args.Handled = true; };
                core.WebMessageReceived += ReceiveCommand;
                core.Navigate(Entry);
            }
            catch (WebView2RuntimeNotFoundException)
            {
                if (!IsDisposed) FailToOpen("找不到 Microsoft Edge WebView2 运行时。");
            }
            catch (Exception error)
            {
                if (!IsDisposed) FailToOpen(error.Message);
            }
        }

        private async Task<CoreWebView2Environment> OpenWebEnvironment(string profile)
        {
            try { return await CoreWebView2Environment.CreateAsync(null, profile); }
            catch (WebView2RuntimeNotFoundException) { }
            var accepted = MessageBox.Show(this,
                "此电脑需要 Microsoft Edge WebView2 才能显示启动器。是否现在用内置的微软安装程序联网安装？",
                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Information, MessageBoxDefaultButton.Button2);
            if (accepted != DialogResult.OK) return null;
            var folder = Path.Combine(stateDirectory, "webview2-sdk", "setup");
            var setup = LauncherWebDependencies.Extract("LauncherSdk.Setup.exe", folder, "MicrosoftEdgeWebview2Setup.exe");
            var info = new ProcessStartInfo(setup, "/silent /install") { UseShellExecute = true };
            using (var installer = Process.Start(info))
            {
                await Task.Run(() => installer.WaitForExit());
                if (installer.ExitCode != 0)
                    throw new InvalidOperationException("Microsoft WebView2 安装失败（0x" + installer.ExitCode.ToString("X8") + "）。");
            }
            return await CoreWebView2Environment.CreateAsync(null, profile);
        }

        private void FailToOpen(string message)
        {
            MessageBox.Show(this, "启动器界面未能打开。\r\n" + message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
        }

        private void DesktopPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (!IsHandleCreated || IsDisposed) return;
            try
            {
                BeginInvoke(new Action(delegate
                {
                    if (IsDisposed) return;
                    ApplyWindowTheme();
                    PublishState();
                }));
            }
            catch (InvalidOperationException) { }
        }

        private void ApplyWindowTheme()
        {
            var dark = DarkDesktop() && !SystemInformation.HighContrast ? 1 : 0;
            var corner = 2;
            DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
            DwmSetWindowAttribute(Handle, 33, ref corner, sizeof(int));
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            SystemEvents.UserPreferenceChanged -= DesktopPreferenceChanged;
            pageReady = false;
            base.OnFormClosed(e);
        }

        private static void ServeAsset(object sender, CoreWebView2WebResourceRequestedEventArgs e)
        {
            var core = (CoreWebView2)sender;
            Uri url;
            string type;
            Stream content = null;
            if (e.Request.Method == "GET" && Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out url)
                && url.GetLeftPart(UriPartial.Authority) == Origin && ContentTypes.TryGetValue(url.AbsolutePath, out type))
            {
                content = typeof(LauncherWindow).Assembly.GetManifestResourceStream("LauncherWeb." + url.AbsolutePath.Substring(1));
                if (content != null)
                {
                    e.Response = core.Environment.CreateWebResourceResponse(content, 200, "OK",
                        "Content-Type: " + type + "\r\nContent-Security-Policy: " + ContentPolicy + "\r\nX-Content-Type-Options: nosniff");
                    return;
                }
            }
            e.Response = core.Environment.CreateWebResourceResponse(Stream.Null, 404, "Not Found", "Content-Type: text/plain");
        }

        private async void ReceiveCommand(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            if (IsDisposed || !String.Equals(e.Source, Entry, StringComparison.Ordinal)) return;
            UiCommand message;
            try { message = json.Deserialize<UiCommand>(e.WebMessageAsJson); }
            catch (ArgumentException) { return; }
            catch (InvalidOperationException) { return; }
            if (message == null || message.Action == null || (message.Value != null && message.Value.Length > 4096)
                || (message.Key != null && message.Key.Length > 24)) return;
            if (message.Action == "ready")
            {
                pageReady = true;
                PublishState();
                if (updateToken != null)
                {
                    LauncherSelfUpdate.NotifyReady(updateToken);
                    updateToken = null;
                }
                await CheckUpdates();
                return;
            }
            if (!pageReady) return;
            try { await Dispatch(message); }
            catch (Exception error) { if (!IsDisposed) SetStatus(error.Message, "error"); }
        }

        private void PublishState()
        {
            if (!pageReady || IsDisposed || browser == null || browser.CoreWebView2 == null) return;
            browser.CoreWebView2.PostWebMessageAsJson(json.Serialize(new
            {
                type = "state",
                path,
                pathError,
                status,
                statusTone,
                busy,
                needsRuntime = runtime == null,
                runtimeUpdate,
                latestRuntime = latestRuntime.Tag,
                runtimeUpdatePrompt = checkedUpdates && runtimeUpdate && !dismissedRuntimeUpdate && !busy && !storageBusy ?
                    new { current = runtimeVersion.Tag, latest = latestRuntime.Tag } : null,
                launcherUpdate,
                launcherUpdatePrompt = !dismissedLauncherUpdate && !busy && !storageBusy && runningGame == null ? launcherUpdate : null,
                checkingUpdates,
                updateCheckStatus,
#if CHANNEL_RELEASE
                releaseEdition = true,
                canLaunch = !busy && pathError == null,
#else
                releaseEdition = false,
                canLaunch = !busy && (runtime == null || pathError == null),
#endif
                canExit = runningGame != null && !exitPending && !forcedExit,
                gameRunning = runningGame != null,
                confirmExit = exitConfirmation != null && !exitConfirmation.Task.IsCompleted,
                preset = preferences.Preset.ToString(),
                intro = preferences.PlayIntro,
                video = preferences.Video(maxFrames),
                customVideo = preferences.CustomVideo == null ? null :
                    preferences.CustomVideo.WithFrames(Math.Min(maxFrames, preferences.FrameMultiplier), preferences.FrameLimit),
                resolutions = VideoOptions.Resolutions,
                maxFrames,
                keyboard = preferences.KeyboardMode,
                keyboardBindings,
                keyboardFeedback,
                overlay = preferences.PerformanceOverlay,
                neural = preferences.NeuralRendering,
                neuralReady,
                neuralRepair = !neuralReady && (NeuralRendering.HasRunner(neuralRuntime) ||
                    NeuralRendering.HasRunner(NeuralRendering.InstalledRunner(stateDirectory))),
                neuralAddons = NeuralRendering.AddonsPresent(stateDirectory),
                installation = installationProgress == null ? null : new
                {
                    state = installationState,
                    message = installationProgress.Message,
                    received = installationProgress.Received,
                    total = installationProgress.Total
                },
                storage = storage == null ? null : new
                {
                    total = storage.Total,
                    cache = storage.Cache,
                    logs = storage.Logs,
                    backups = storage.Backups,
                    gameData = storage.GameData,
                    downloads = storage.Downloads,
                    oldCache = storage.OldCache,
                    oldCount = storage.OldPipelines.Length,
                    driverKnown = storage.DriverKnown
                },
                storageBusy,
                storageMessage,
                storageError,
                backupLimit = preferences.BackupLimit,
                backupStatus,
                backups = backups.Select(file => new { name = file.Name, date = SaveBackups.SavedAt(file).ToString("yyyy-MM-dd HH:mm:ss") }).ToArray(),
                savedPreferences,
                preferencesSaveError,
                dark = DarkDesktop(),
                reduceTransparency = Equals(Registry.GetValue(Personalize, "EnableTransparency", 1), 0),
                forceContrast = SystemInformation.HighContrast,
                reduceMotion = !DesktopAnimationsEnabled()
            }));
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SystemParametersInfo(uint action, uint parameter, [MarshalAs(UnmanagedType.Bool)] out bool enabled, uint flags);

        private static bool DesktopAnimationsEnabled()
        {
            const uint GetClientAreaAnimation = 0x1042;
            bool enabled;
            return !SystemParametersInfo(GetClientAreaAnimation, 0, out enabled, 0) || enabled;
        }
    }
}
