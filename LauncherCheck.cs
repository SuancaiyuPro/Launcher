using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Gta6LaptopLauncher;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

internal static class LauncherCheck
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
    private static extern IntPtr GetProcAddress(IntPtr module, string name);

    [DllImport("kernel32.dll")]
    private static extern bool FreeLibrary(IntPtr module);

    [STAThread]
    private static int Main(string[] args)
    {
        LauncherData.EnableLongPaths();
        LauncherWebDependencies.Register();
        return RunChecks(args);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunChecks(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            if (args[0] == "--check-preferences")
            {
                CheckPreferencesFile(args[1]);
                return 0;
            }
            if (args[0] == "--check-larp-update")
            {
                CheckLarpUpdate(args[1]);
                CheckLauncherUpdate();
                return 0;
            }
            if (args[0] == "--check-larp-archive")
            {
                var version = LarpVersions.Catalog.Latest;
                Launcher.InstallRuntime(args[1], args[2]).GetAwaiter().GetResult();
                var path = Launcher.FindRuntime(args[2]);
                Require(Launcher.RuntimeVersion(path) == version, "The stable archive installs and verifies its runner.");
                Console.WriteLine("Verified " + version.Tag + " in a fresh profile.");
                return 0;
            }
            if (args[0] == "--check-neural-runtime")
            {
                NeuralRendering.Verify(args[1]);
                var folder = Launcher.FindStreamline(args[1]);
                var module = LoadLibraryEx(Path.Combine(folder, "sl.interposer.dll"), IntPtr.Zero, 0x00001100);
                Require(module != IntPtr.Zero, "Native Streamline load: " + Marshal.GetLastWin32Error());
                try { Require(GetProcAddress(module, "slInit") != IntPtr.Zero, "Streamline slInit export"); }
                finally { FreeLibrary(module); }
                Console.WriteLine("Verified the full experimental runtime and loaded its native Streamline interposer.");
                return 0;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            LauncherWebDependencies.ConfigureLoader();
            if (args[0] == "--check-update-settings")
            {
                var expectedTag = args.Length > 2 ? args[2] : null;
                var alreadyInstalled = expectedTag != null && expectedTag == LauncherUpdates.Current.ReleaseTag;
                if (expectedTag == null)
                {
                    LauncherUpdates.Current.ReleaseTag = null;
                    LauncherUpdates.Current.BuiltAt = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
                }
                InBrowser(args[1], async (form, web) =>
                {
                    const string Later = "Array.from(document.querySelectorAll('dialog[open] button')).find(b => b.textContent.trim() === '稍后提醒')";
                    if (!alreadyInstalled)
                    {
                        await WaitFor(web, Later, "A build predating the GitHub release shows the startup prompt.", 22000);
                        await WaitFor(web, "Array.from(" + Later + ".closest('dialog').querySelectorAll('button')).some(" +
                            "b => b.textContent.trim() === '更新并重启')", "The update prompt offers in-app installation.");
                        if (expectedTag != null)
                            await WaitFor(web, Later + ".closest('dialog').textContent.includes(" +
                                new JavaScriptSerializer().Serialize("启动器 " + expectedTag + " 已发布") + ")",
                                "The startup prompt names the expected release.");
                        await web.ExecuteScriptAsync(Later + ".click()");
                        await WaitFor(web, "!(" + Later + ")", "The startup prompt is dismissed.");
                    }
                    await web.ExecuteScriptAsync("document.getElementById('settings-button').click()");
                    const string Button = "Array.from(document.querySelectorAll('.settings-dialog[open] button')).find(b => b.textContent.trim() === '检测更新')";
                    await WaitFor(web, Button + " && !(" + Button + ").disabled",
                        "The startup check completes and Settings offers a manual check.", 22000);
                    Require(await web.ExecuteScriptAsync("!(" + Later + ")") == "true", "No launcher update prompt is left open.");
                    await web.ExecuteScriptAsync(Button + ".click()");
                    var status = alreadyInstalled ? "启动器没有可用更新" :
                        expectedTag == null ? "可下载" : "启动器 " + expectedTag + " 可下载";
                    await WaitFor(web, "Array.from(document.querySelectorAll('.settings-dialog[open] [role=status]')).some(" +
                        "p => p.textContent.includes('启动器') && p.textContent.includes(" +
                        new JavaScriptSerializer().Serialize(status) + ") && p.textContent.includes('Larp'))",
                        "The manual action reports both update results.", 22000);
                    if (!alreadyInstalled)
                        await WaitFor(web, "Array.from(document.querySelectorAll('.settings-dialog[open] button')).some(" +
                            "b => b.textContent.trim().startsWith('更新启动器 '))", "Settings can install the offered launcher update.");
                });
                Console.WriteLine(alreadyInstalled ? "Verified that the current release shows no update against GitHub." :
                    "Verified the automatic startup prompt, postponement and manual check against GitHub.");
                return 0;
            }
            if (args[0] == "--check-larp-update-ui")
            {
                CheckLarpUpdateUi(args[1], args[2], args[3], args.Length > 4 ? args[4] : LarpVersions.Catalog.Latest.Tag);
                return 0;
            }
            if (args[0] == "--check-larp-status")
            {
                InBrowser(args[1], async (form, web) =>
                {
                    await web.ExecuteScriptAsync("document.getElementById('settings-button').click()");
                    const string Button = "Array.from(document.querySelectorAll('.settings-dialog[open] button')).find(b => b.textContent.trim() === '检测更新' && !b.disabled)";
                    await WaitFor(web, Button, "The startup check completes and Settings offers a manual check.", 22000);
                    await web.ExecuteScriptAsync(Button + ".click()");
                    var expected = new JavaScriptSerializer().Serialize(args[2]);
                    await WaitFor(web, "Array.from(document.querySelectorAll('.settings-dialog[open] [role=status]')).some(" +
                        "p => p.textContent.includes(" + expected + "))", "Settings reports the expected Larp status.", 22000);
                });
                Console.WriteLine("Verified the live Larp result in Settings: " + args[2]);
                return 0;
            }
            if (args[0] == "--check-neural-download")
            {
                CheckNeuralDownload(args[1]);
                return 0;
            }
            if (args[0] == "--check-install-storage")
            {
                CheckDownloadResume(Path.Combine(args[1], "transfers")).GetAwaiter().GetResult();
                CheckCompactStorage(Path.Combine(args[1], "settings"), Path.Combine(args[1], "compact-settings.png"));
                return 0;
            }
#if CHANNEL_RELEASE
            if (args[0] == "--check-channel")
            {
                CheckChannel(args[1], args[2] == "download" ? null : args[2]);
                return 0;
            }
#endif
            if (args[0] == "--check-reopened")
            {
                CheckReopenedSettings(args[1], args[2]);
                Console.WriteLine("A new launcher process restored custom video, input mode, key bindings, and window size.");
                return 0;
            }
            if (args[0] == "--smoke-rendering") return CheckRealRendering(args[1], args[2], args[3]);
            if (args[0] == "--preview-themes")
            {
                CheckWindowModes(args[1], args[2]);
                return 0;
            }

            var runtime = args[0];
            Require(Launcher.IsRuntime(runtime), "Runtime verification");
            Require(Launcher.GameIssue(Launcher.DefaultGame) == null, "Actual game directory");
            Require(Launcher.GameIssue(runtime) != null, "Reject incorrect directory");
            Environment.SetEnvironmentVariable("LARP_NATIVE_OUTPUT", "4k");
            Environment.SetEnvironmentVariable("LARP_SKIP_INTRO", "1");
            Environment.SetEnvironmentVariable("LARP_SKIP_BINK", "1");
            Environment.SetEnvironmentVariable("UPLIFT_STATE_DIR", runtime);
            var first = Launcher.BuildLaunch(runtime, Launcher.DefaultGame, LaunchPreset.Balanced, false, true);
            var second = Launcher.BuildLaunch(runtime, Launcher.DefaultGame, LaunchPreset.Quality, true, false);
            var city = Launcher.BuildLaunch(runtime, Launcher.DefaultGame, LaunchPreset.Performance, false, true);
            var highResolution = Launcher.BuildLaunch(runtime, Launcher.DefaultGame, LaunchPreset.HighResolution, true, true);
            Require(first.Arguments.Contains("--console series-s --stream-budget 2500"), "Series S and streaming budget");
            Require(first.EnvironmentVariables["LARP_RESOLUTION"] == "1920x1080", "1080p");
            Require(first.EnvironmentVariables["LARP_UPSCALER_SCALE"] == "balanced", "Smooth DLSS");
            Require(first.EnvironmentVariables["LARP_TEXTURE_DETAIL"] == "1 level down", "Smooth textures");
            Require(first.EnvironmentVariables["LARP_FRAME_GENERATION"] == "off", "Default frame generation");
            Require(first.EnvironmentVariables["LARP_PERF_OVERLAY"] == "mini", "Compact overlay");
            Require(!first.EnvironmentVariables.ContainsKey("LARP_NATIVE_OUTPUT"), "Conflicting inherited overrides removed");
            Require(first.EnvironmentVariables["LARP_SKIP_INTRO"] == "0", "Original intro enabled");
            Require(!first.EnvironmentVariables.ContainsKey("LARP_SKIP_BINK"), "Inherited movie skipping is cleared");
            Require(!first.EnvironmentVariables.ContainsKey("UPLIFT_STATE_DIR"), "Standard launch does not activate the experimental runtime");
            Require(second.EnvironmentVariables["LARP_UPSCALER_SCALE"] == "quality", "Quality DLSS");
            Require(second.EnvironmentVariables["LARP_TEXTURE_DETAIL"] == "full", "Quality textures");
            Require(second.EnvironmentVariables["LARP_FRAME_GENERATION"] == "2x", "Optional frame generation");
            Require(!first.EnvironmentVariables.ContainsKey("LARP_FG_BACKEND"), "Frame generation off does not load Streamline");
            Require(second.EnvironmentVariables["LARP_FG_BACKEND"] == "streamline", "Streamline selected for 2x");
            var streamline = Launcher.FindStreamline(runtime);
            Require(second.EnvironmentVariables["LARP_STREAMLINE_DIR"] == streamline, "Streamline plugin location");
            Require(!second.EnvironmentVariables.ContainsKey("LARP_STREAMLINE_VERIFY"), "Larp's signature verification stays enabled");
            var withoutStreamline = Launcher.BuildLaunch(Path.GetDirectoryName(args[1]), Launcher.DefaultGame, LaunchPreset.Quality, true, false);
            Require(!withoutStreamline.EnvironmentVariables.ContainsKey("LARP_FG_BACKEND"), "The stock runtime can still use its default backend");
            var interposer = LoadLibraryEx(Path.Combine(streamline, "sl.interposer.dll"), IntPtr.Zero, 0x00001100);
            Require(interposer != IntPtr.Zero, "Native Streamline load: " + Marshal.GetLastWin32Error());
            try
            {
                Require(GetProcAddress(interposer, "slInit") != IntPtr.Zero, "Streamline slInit export");
                Require(GetProcAddress(interposer, "slIsFeatureSupported") != IntPtr.Zero, "Streamline feature support export");
            }
            finally { FreeLibrary(interposer); }
            Require(city.EnvironmentVariables["LARP_UPSCALER_SCALE"] == "performance", "City preset DLSS");
            Require(city.EnvironmentVariables["LARP_TEXTURE_DETAIL"] == first.EnvironmentVariables["LARP_TEXTURE_DETAIL"], "City preset texture level");
            Require(city.EnvironmentVariables["LARP_CONTROLS"] == "pad", "Controller-only mode");
            Require(!city.EnvironmentVariables.ContainsKey("LARP_PRELOAD_THREADS"), "Automatically sized pipeline worker pool");
            Require(city.EnvironmentVariables["LARP_DATA_DIR"] == first.EnvironmentVariables["LARP_DATA_DIR"] && city.EnvironmentVariables["LARP_CACHE_DIR"] == first.EnvironmentVariables["LARP_CACHE_DIR"], "Shared player data and cache");
            Require(highResolution.EnvironmentVariables["LARP_UPSCALER"] == "dlss", "High-resolution DLSS selection");
            Require(highResolution.EnvironmentVariables["LARP_RESOLUTION"] == "2560x1440", "High-resolution preset output");
            Require(highResolution.EnvironmentVariables["LARP_UPSCALER_SCALE"] == "0.833333", "High-resolution preset render scale");
            Require(!highResolution.EnvironmentVariables.ContainsKey("LARP_NATIVE_OUTPUT"), "Custom resolution is not overridden by a parent variable");
            Require(highResolution.EnvironmentVariables["LARP_FG_BACKEND"] == "streamline", "High-resolution frame generation backend");
            Require(highResolution.EnvironmentVariables["LARP_CONTROLS"] == "pad", "High-resolution controller mode");
            Require(highResolution.EnvironmentVariables["LARP_DATA_DIR"] == first.EnvironmentVariables["LARP_DATA_DIR"] && highResolution.EnvironmentVariables["LARP_CACHE_DIR"] == first.EnvironmentVariables["LARP_CACHE_DIR"], "High-resolution preset uses shared player data and cache");
            var probe = Path.Combine(Path.GetDirectoryName(args[1]), "probe-" + Guid.NewGuid().ToString("N") + ".log");
            highResolution.FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            highResolution.Arguments = "/d /c \"echo probe-%LARP_RESOLUTION%-%LARP_UPSCALER_SCALE% & echo skip-intro-%LARP_SKIP_INTRO% & echo probe-error 1>&2 & exit /b 7\"";
            using (var child = new Process { StartInfo = highResolution })
                Require(Launcher.RunLogged(child, probe).GetAwaiter().GetResult() == 7, "Child exit code");
            var output = File.ReadAllText(probe);
            Require(output.Contains("probe-2560x1440-0.833333") && output.Contains("probe-error") && output.Contains("Exit: 0x00000007"), "Child environment and both streams");
            Require(output.Contains("skip-intro-0"), "Child can play the original intro");
            Require(output.Contains("Series S | 2560x1440 | DLSS 0.833333"), "Log header reports the selected output and scale");
            var scratch = Path.GetDirectoryName(args[1]);
            CheckSaveBackups(scratch);
            CheckPreferencesFile(scratch);
            CheckNeuralRendering(scratch, runtime);
            EditSettings(args[2], args[1], Path.Combine(scratch, "settings-preview.png"));
            Console.WriteLine("Passed WebView2 UI, draggable settings, preference recovery, runtime launch options, and save archives.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void CheckNeuralDownload(string state)
    {
        Require(!NeuralRendering.AddonsPresent(state) && Launcher.FindRuntime(state) == null,
            "The published build starts without Larp or DLSS 5 add-ons");
        InBrowser(state, async (form, web) =>
        {
            await web.ExecuteScriptAsync("document.getElementById('settings-button').click()");
            await WaitFor(web, "document.querySelector('.settings-dialog[open]') != null", "Settings opens");
            Require(await web.ExecuteScriptAsync("document.querySelector('input[name=neural]').disabled") == "true",
                "Experimental mode requires the complete runtime");
            await web.ExecuteScriptAsync("chrome.webview.addEventListener('message',function cancelOnce(event) {" +
                "const job=event.data.installation; const button=document.querySelector('.settings-dialog .install-feedback[data-state=running] button');" +
                "if (!button || !job || job.received<=0 || job.received>=job.total) return;" +
                "chrome.webview.removeEventListener('message',cancelOnce); button.click();})");
            await web.ExecuteScriptAsync("Array.from(document.querySelectorAll('.runtime-tools button')).find(x=>x.textContent.trim()==='下载并安装 DLSS 5').click()");
            await WaitFor(web, "document.querySelector('.settings-dialog .install-feedback[data-state=cancelled] button') !== null",
                "The download can be cancelled from Settings", 100000);
            var partial = Path.Combine(state, ComponentDownloads.FolderName, LarpVersions.Catalog.ExperimentBase.FileName + ".part");
            Require(File.Exists(partial) && new FileInfo(partial).Length > 0 && Launcher.FindRuntime(state) == null,
                "Cancel retains downloaded bytes without treating the partial Larp archive as installed");
            await web.ExecuteScriptAsync("document.querySelector('.settings-dialog .install-feedback[data-state=cancelled] button').click()");
            await WaitFor(web, "document.querySelector('.settings-dialog [role=status]') && " +
                "Array.from(document.querySelectorAll('.settings-dialog [role=status]')).some(x=>x.textContent.includes('实验组件已就绪')) || " +
                "document.querySelector('.runtime-feedback')?.textContent.includes('安装未完成')",
                "One click prepares Larp and the complete DLSS 5 environment", 360000);
            var feedback = await web.ExecuteScriptAsync("document.querySelector('.runtime-feedback')?.textContent");
            Require(await web.ExecuteScriptAsync("!document.querySelector('input[name=neural]').disabled && !document.querySelector('input[name=neural]').checked") == "true",
                "The installed mode is available and still opt-in. " + feedback);
        });
        Require(NeuralRendering.AddonsPresent(state), "Verified add-ons are cached next to launcher data");
        var experiment = NeuralRendering.InstalledRunner(state);
        NeuralRendering.Verify(experiment);
        var streamline = Launcher.FindStreamline(experiment);
        Require(streamline != null, "Experimental installation includes all Streamline frame generation modules");
        var launch = Launcher.BuildLaunch(experiment, Launcher.DefaultGame, LaunchPreset.Performance, true, true, false, true, state);
        Require(launch.EnvironmentVariables["LARP_FG_BACKEND"] == "streamline" &&
            launch.EnvironmentVariables["LARP_STREAMLINE_DIR"] == streamline, "Experimental launch uses its own Streamline directory");
        var runtime = Launcher.FindRuntime(state);
        Require(runtime != null && !NeuralRendering.IsPresent(runtime), "The ordinary runtime is isolated from the installed add-ons");
        Require(File.Exists(Path.Combine(experiment, "bin", "vcruntime140.dll")) &&
            File.Exists(Path.Combine(experiment, "bin", "dlss", "nvngx_dlss.dll")),
            "The experiment includes the base Visual C++ and DLSS components");
        Require(!Directory.EnumerateDirectories(Path.Combine(state, "DLSS5"), "download-*").Any(), "Temporary archives are cleaned after download");
        var existing = Path.Combine(experiment, "bin", "ReShade.ini");
        File.WriteAllText(existing, "[Uplift]\r\nResolutionMode=2");
        var nr = Path.Combine(experiment, "bin", "GITC-Uplift", "nvngx_dlssnr.dll");
        var previousWrite = File.GetLastWriteTimeUtc(nr);
        File.Delete(Path.Combine(streamline, "sl.pcl.dll"));
        InBrowser(state, async (form, web) =>
        {
            await web.ExecuteScriptAsync("document.getElementById('settings-button').click()");
            await WaitFor(web, "document.querySelector('.settings-dialog[open]') != null", "Settings opens after restarting");
            await WaitFor(web, "document.querySelector('input[name=neural]').disabled && document.querySelector('.runtime-tools').textContent.includes('修复 DLSS 5 组件')",
                "The managed runtime reports its missing frame generation module");
            await web.ExecuteScriptAsync("Array.from(document.querySelectorAll('.runtime-tools button')).find(x=>x.textContent.trim()==='修复 DLSS 5 组件').click()");
            await WaitFor(web, "document.querySelector('.runtime-feedback')?.textContent.includes('实验组件已就绪')",
                "Repair restores the missing component in the existing runtime", 240000);
            await web.ExecuteScriptAsync("document.querySelector('input[name=neural]').click()");
            await WaitFor(web, "document.querySelector('input[name=neural]').checked", "The experimental mode can be enabled after installation");
        });
        NeuralRendering.Verify(experiment);
        Require(File.ReadAllText(existing).Contains("ResolutionMode=2") && File.GetLastWriteTimeUtc(nr) == previousWrite,
            "Repair keeps the selected rendering configuration and does not reinstall the verified NR library");
        Console.WriteLine("Verified cancellation, retry, fresh DLSS 5 installation with Streamline, and in-place repair.");
    }

    private sealed class TestDownload : HttpMessageHandler
    {
        private readonly byte[] bytes;
        internal long RequestedOffset;
        internal int Requests;
        internal bool IgnoreRange;

        internal TestDownload(byte[] bytes) { this.bytes = bytes; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
        {
            Requests++;
            RequestedOffset = request.Headers.Range == null ? 0 : request.Headers.Range.Ranges.Single().From.Value;
            var from = IgnoreRange ? 0 : (int)RequestedOffset;
            var response = new HttpResponseMessage(from == 0 ? HttpStatusCode.OK : HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(bytes, from, bytes.Length - from)
            };
            if (from > 0) response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, bytes.Length - 1, bytes.Length);
            return Task.FromResult(response);
        }
    }

    private sealed class CancelTransfer : IProgress<ComponentProgress>
    {
        private readonly CancellationTokenSource source;
        internal CancelTransfer(CancellationTokenSource source) { this.source = source; }
        public void Report(ComponentProgress progress)
        {
            if (progress.Received > 0 && progress.Received < progress.Total) source.Cancel();
        }
    }

    private static async Task CheckDownloadResume(string folder)
    {
        var bytes = new byte[260000];
        new Random(42).NextBytes(bytes);
        string hash;
        using (var sha = System.Security.Cryptography.SHA256.Create())
            hash = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
        var archive = new ComponentArchive("测试组件", "https://example.invalid/runtime.zip", hash, bytes.Length);
        var handler = new TestDownload(bytes);
        using (var client = new HttpClient(handler))
        using (var cancellation = new CancellationTokenSource())
        {
            var interrupted = false;
            try { await ComponentDownloads.Fetch(client, folder, archive, new CancelTransfer(cancellation), cancellation.Token); }
            catch (OperationCanceledException) { interrupted = true; }
            var verified = Path.Combine(folder, archive.FileName);
            var partial = verified + ".part";
            var received = new FileInfo(partial).Length;
            Require(interrupted && received > 0 && received < bytes.Length && !File.Exists(verified),
                "Cancellation keeps an unfinished archive and leaves the verified destination alone");
            await ComponentDownloads.Fetch(client, folder, archive, null, CancellationToken.None);
            Require(handler.RequestedOffset == received && File.ReadAllBytes(verified).SequenceEqual(bytes) && !File.Exists(partial),
                "A later attempt uses Range and atomically promotes a verified archive");
            await ComponentDownloads.Fetch(client, folder, archive, null, CancellationToken.None);
            Require(handler.Requests == 2, "A verified archive is reused without another request");

            File.Move(verified, partial);
            using (var file = File.OpenWrite(partial)) file.SetLength(received);
            handler.IgnoreRange = true;
            await ComponentDownloads.Fetch(client, folder, archive, null, CancellationToken.None);
            Require(handler.RequestedOffset == received && File.ReadAllBytes(verified).SequenceEqual(bytes),
                "A server that ignores Range is handled without appending duplicate bytes");

            File.Delete(verified);
            File.WriteAllBytes(partial, new byte[received]);
            handler.IgnoreRange = false;
            await ComponentDownloads.Fetch(client, folder, archive, null, CancellationToken.None);
            Require(handler.Requests == 5 && handler.RequestedOffset == 0 && File.ReadAllBytes(verified).SequenceEqual(bytes),
                "A mismatched resumed file is retried from zero and verified");
        }
        Console.WriteLine("Download cancellation, Range resume, fallback, checksum and reuse passed.");
    }

    private static void CheckCompactStorage(string state, string preview)
    {
        var drivers = PortableStorage.CurrentDrivers();
        Require(drivers.Count > 0, "DXGI reported the current hardware driver versions");
        var newest = Path.Combine(state, "cache", "pipelines", "blobs-windows-v1-" + new string('a', 64) + "-" + drivers.First() + "-plain");
        var oldest = Path.Combine(state, "cache", "pipelines", "blobs-windows-v1-" + new string('b', 64) + "-0000000000000001-plain");
        var saves = Path.Combine(state, "save-backups", "fixture.zip");
        Directory.CreateDirectory(newest);
        Directory.CreateDirectory(oldest);
        Directory.CreateDirectory(Path.GetDirectoryName(saves));
        File.WriteAllBytes(Path.Combine(newest, "current.bin"), new byte[32]);
        File.WriteAllBytes(Path.Combine(oldest, "retired.bin"), new byte[512]);
        File.WriteAllBytes(saves, new byte[12]);
        var snapshot = PortableStorage.Measure(state);
        Require(snapshot.Total == 556 && snapshot.Cache == 544 && snapshot.OldCache == 512 && snapshot.Backups == 12 && snapshot.OldPipelines.Length == 1,
            "Only the retired driver is offered for deletion, using the real DXGI versions");
        InBrowser(state, async (form, web) =>
        {
            form.Size = form.MinimumSize;
            await web.ExecuteScriptAsync("document.getElementById('settings-button').click()");
            await WaitFor(web, "document.querySelector('.settings-dialog[open] .storage-sizes')?.textContent.includes('544 B')",
                "Settings reads the directory sizes at the minimum window size");
            var panel = "document.querySelector('.settings-dialog[open]')";
            await WaitFor(web, panel + "?.querySelector('.lg-dialog-body').scrollHeight > " + panel +
                "?.querySelector('.lg-dialog-body').clientHeight", "Only the inner settings content needs scrolling");
            var aligned = await web.ExecuteScriptAsync("(() => { const dialog = " + panel + "; const rail = dialog.querySelector('.lg-dialog-body');" +
                "const title = dialog.querySelector('h2'); const before = title.getBoundingClientRect().top;" +
                "rail.scrollTop = rail.scrollHeight; const base = dialog.getBoundingClientRect(); const glass = dialog.querySelector('.lg-decoration').getBoundingClientRect();" +
                "return rail.scrollTop > 0 && dialog.scrollTop === 0 && Math.abs(glass.bottom-base.bottom) < 1 &&" +
                "Math.abs(glass.top-base.top) < 1 && Math.abs(title.getBoundingClientRect().top-before) < 1 && base.bottom <= innerHeight; })()");
            Require(aligned == "true", "The glass background and menu title stay aligned at the end of the scroll");
            await Preview(web, preview);
            await web.ExecuteScriptAsync("Array.from(document.querySelectorAll('.storage-actions button')).find(x=>x.textContent.trim()==='清理旧驱动缓存').click()");
            await WaitFor(web, "document.querySelector('dialog[open][role=alertdialog]')?.textContent.includes('512 B')", "Cleanup shows the expected size in a confirmation");
            Require(Directory.Exists(oldest), "Opening the cleanup confirmation preserves the target");
            await web.ExecuteScriptAsync("document.querySelector('dialog[open][role=alertdialog] [data-role=destructive]').click()");
            await WaitFor(web, "document.querySelector('.storage-sizes')?.textContent.includes('32 B') && " +
                "document.querySelector('.storage-details [role=status]')?.textContent.includes('已清理 1 个')", "Confirmed cleanup updates the displayed usage");
        });
        Require(Directory.Exists(newest) && !Directory.Exists(oldest) && File.Exists(saves),
            "Current cache and save backups remain after cleanup");
        Console.WriteLine("Compact WebView2 menu, portable usage, and scoped cleanup passed.");
    }

#if CHANNEL_RELEASE
    private static void CheckChannel(string scratch, string localZip)
    {
        var state = Path.Combine(scratch, "settings");
        Require(Launcher.DefaultGame == "" && Launcher.FindRuntime(state) == null, "The channel version starts with no private path or preinstalled Larp");
        var package = Directory.CreateDirectory(Path.Combine(scratch, "adjacent", "launcher")).FullName;
        var game = Directory.CreateDirectory(Path.Combine(package, "game")).FullName;
        var textures = Directory.CreateDirectory(Path.Combine(game, "data", "ttdb", "graphics")).FullName;
        File.WriteAllText(Path.Combine(game, "game_scarlett_master.exe"), "fixture");
        File.WriteAllText(Path.Combine(game, "levels.rpf"), "fixture");
        File.WriteAllText(Path.Combine(textures, "ttdb_graphics.ttpf"), "fixture");
        Require(Launcher.DiscoverGame("", package) == game, "Recognizes a valid adjacent game directory");
        InBrowser(state, async (form, web) =>
        {
            await WaitFor(web, "document.getElementById('game-directory').value === '' && document.querySelector('.launch-action').disabled",
                "A new user starts with an empty path and a disabled launch button");
            await EnterDirectory(web, game);
            await WaitFor(web, "!document.querySelector('.launch-action').disabled && document.querySelector('.launch-action').textContent.includes('准备并启动')",
                "An accepted game path enables first-use preparation");
            if (localZip == null)
            {
                await web.ExecuteScriptAsync("document.getElementById('settings-button').click()");
                await WaitFor(web, "document.querySelector('.settings-dialog[open]') != null", "The release Settings dialog opens");
                await web.ExecuteScriptAsync("Array.from(document.querySelectorAll('.runtime-tools button')).find(x=>x.textContent.trim()==='下载 Larp 组件').click()");
                await WaitFor(web, "Array.from(document.querySelectorAll('.runtime-tools button')).some(x=>x.textContent.trim()==='Larp 已就绪')",
                    "The in-app download installs the pinned Larp package", 100000);
            }
        });
        Console.WriteLine("Clean WebView2 startup and game-directory flow passed.");
        if (localZip != null) Launcher.InstallRuntime(localZip, state).GetAwaiter().GetResult();
        var installed = Path.Combine(state, LarpVersions.Catalog.Latest.FolderName);
        Require(Launcher.IsRuntime(installed) &&
            !Directory.GetFiles(installed, "*.bat", SearchOption.AllDirectories).Any(), "Only the required runtime is installed");
        InBrowser(state, async (form, web) =>
        {
            await WaitFor(web, "!document.querySelector('.launch-action').disabled && document.querySelector('.launch-action').textContent.includes('启动游戏')",
                "A fresh window finds the installed runtime and is ready to start");
        });
        Console.WriteLine(localZip == null ? "Verified online download and the post-install launch screen." :
            "Verified the official ZIP import and the post-install launch screen.");
    }
#endif

    private static void EditSettings(string state, string launcherPreview, string settingsPreview)
    {
        Directory.CreateDirectory(state);
        File.WriteAllText(Path.Combine(state, "game-dir.txt"), Launcher.DefaultGame + Environment.NewLine);
        var backupSave = Path.Combine(state, "data", "7952987A", "saves");
        Directory.CreateDirectory(backupSave);
        var saveFile = Path.Combine(backupSave, "test-slot");
        File.WriteAllText(saveFile, "archived checkpoint");
        SaveBackups.Create(backupSave, Path.Combine(state, "save-backups"));
        File.WriteAllText(saveFile, "current checkpoint");
        InBrowser(state, async (form, web) =>
        {
            await WaitFor(web, "document.querySelectorAll('input[name=preset]').length === 2 && " +
                "document.querySelector('input[name=preset]:checked')?.value === 'Balanced'", "Two presets, including the default");
            Require(await ReadText(web, "document.querySelector('#game-directory').value") == Launcher.DefaultGame, "Legacy game path");
            await WaitFor(web, "document.querySelector('.hero-toolbar')?.dataset.renderer === 'svg'", "The library paints real SVG refraction in WebView2");
            await web.ExecuteScriptAsync("Array.from(document.querySelectorAll('.hero-toolbar button')).find(x=>x.textContent.trim()==='存档备份').click()");
            await WaitFor(web, "document.querySelector('.backup-dialog[open] .backup-list input') != null", "Backup menu lists the dated archive");
            await web.ExecuteScriptAsync("document.querySelector('.backup-list input').click();" +
                "Array.from(document.querySelectorAll('.backup-dialog button')).find(x=>x.textContent.trim()==='恢复选中存档').click()");
            await WaitFor(web, "document.querySelector('[role=alertdialog][open] button[data-role=destructive]') !== null", "Restore offers a confirmation");
            Require(File.ReadAllText(saveFile) == "current checkpoint", "Opening confirmation does not replace the save");
            await web.ExecuteScriptAsync("document.querySelector('[role=alertdialog][open] button[data-role=destructive]').click()");
            await WaitFor(web, "document.querySelector('.backup-dialog [role=status]').textContent.includes('存档已恢复')", "Restore completes through the web UI");
            Require(File.ReadAllText(saveFile) == "archived checkpoint", "The selected archive replaced live saves");
            await web.ExecuteScriptAsync("document.querySelector('.backup-dialog .lg-dialog-close').click()");
            await WaitFor(web, "!document.querySelector('.backup-dialog')", "Backup dialog closes");
            await web.ExecuteScriptAsync("document.querySelector('input[value=Quality]').click()");
            await WaitFor(web, "document.querySelector('input[name=preset]:checked')?.value === 'Quality'", "Changing the graphics preset");
            await Preview(web, launcherPreview);
            await web.ExecuteScriptAsync("document.getElementById('custom-video-button').click()");
            await WaitFor(web, "document.querySelector('.video-dialog[open] input[name=Resolution]') !== null", "The bottom dock opens custom graphics");
            await AdjustSlider(web, "Resolution", "End", 35);
            await AdjustSlider(web, "Dlss", "Home", 36);
            await AdjustSlider(web, "Texture", "Home", 36);
            await AdjustSlider(web, "Limit", "End", 35);
            if (await web.ExecuteScriptAsync("!!document.querySelector('.video-dialog input[name=Frames]')") == "true")
                await AdjustSlider(web, "Frames", "ArrowRight", 39);
            await web.ExecuteScriptAsync("Array.from(document.querySelectorAll('.video-dialog button')).find(x=>x.textContent.trim()==='保存并使用').click()");
            await WaitFor(web, "document.getElementById('custom-video-button').textContent.includes('自定义已启用') && " +
                "document.querySelector('.output').textContent.includes('3840 × 2160')", "Custom graphics apply to launch summary");

            await web.ExecuteScriptAsync("document.getElementById('settings-button').click()");
            await WaitFor(web, "document.querySelector('.settings-dialog[open]') !== null", "Settings button opens the library dialog");
            await WaitFor(web, "document.querySelector('input[name=intro]').checked && " +
                "document.querySelector('input[name=overlay]').checked && " +
                "!document.querySelector('input[name=neural]').checked", "Initial setting values");
            await web.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia",
                "{\"features\":[{\"name\":\"prefers-reduced-motion\",\"value\":\"no-preference\"}]}");
            await Task.Delay(480);
            await web.ExecuteScriptAsync("for (const name of ['intro','overlay']) document.querySelector('input[name='+name+']').click()");
            await DragSwitch(web, "neural");
            await WaitFor(web, "!document.querySelector('input[name=intro]').checked && " +
                "!document.querySelector('input[name=overlay]').checked && " +
                "document.querySelector('input[name=neural]').checked && document.querySelector('.settings-footer').textContent.includes('设置已保存')",
                "Setting changes from clicks and a real pointer drag");
            await web.ExecuteScriptAsync("document.querySelector('.input-settings input[value=mnk]').click()");
            await WaitFor(web, "document.getElementById('key-bindings-button') !== null", "Keyboard mode exposes key bindings");
            await web.ExecuteScriptAsync("document.getElementById('key-bindings-button').click()");
            await WaitFor(web, "document.querySelector('.key-dialog[open] button[data-action=move_up]') !== null", "The key menu reads the available Larp actions");
            await web.ExecuteScriptAsync("document.querySelector('.key-dialog button[data-action=move_up]').click()");
            await WaitFor(web, "document.querySelector('.capture-target') === document.activeElement", "Key capture receives keyboard focus");
            await PressKey(web, "K", 75, "KeyK");
            await WaitFor(web, "document.querySelector('.key-dialog button[data-action=move_up]')?.textContent.trim() === 'K'", "A key press is saved and reflected in the key menu");
            Require(File.ReadAllText(KeyboardBindings.GetPath(state)).Contains("move_up = K"), "Keyboard mapping is written in Larp format");
            await web.ExecuteScriptAsync("document.querySelector('.key-dialog .lg-dialog-close').click()");
            await WaitFor(web, "!document.querySelector('.key-dialog')", "Exiting key bindings returns to launch settings");
            string warning;
            var saved = LauncherPreferences.Load(state, out warning);
            Require(warning == null && saved.Preset == LaunchPreset.Custom && !saved.PlayIntro &&
                saved.Video(6).Resolution == "3840x2160" && saved.FrameLimit == 60 && saved.KeyboardMode &&
                !saved.PerformanceOverlay && saved.NeuralRendering, "Custom graphics and input options are persisted");
            await Preview(web, settingsPreview);

            await web.ExecuteScriptAsync("Array.from(document.querySelectorAll('.settings-footer button')).find(button => button.textContent.trim() === '完成').click()");
            await WaitFor(web, "!document.querySelector('.settings-dialog[open]')", "Finishing settings closes the dialog");
            await web.ExecuteScriptAsync("window.dispatchEvent(new KeyboardEvent('keydown',{key:',',ctrlKey:true,cancelable:true}))");
            await WaitFor(web, "document.querySelector('.settings-dialog[open]') !== null", "The settings keyboard shortcut opens the dialog");
            await web.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", "{\"type\":\"keyDown\",\"key\":\"Escape\",\"code\":\"Escape\",\"windowsVirtualKeyCode\":27}");
            await web.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", "{\"type\":\"keyUp\",\"key\":\"Escape\",\"code\":\"Escape\",\"windowsVirtualKeyCode\":27}");
            await WaitFor(web, "!document.querySelector('.settings-dialog[open]')", "Escape dismisses settings");
            var game = Path.Combine(state, "游戏 & 测试");
            var textures = Path.Combine(game, "data", "ttdb", "graphics");
            Directory.CreateDirectory(textures);
            File.WriteAllText(Path.Combine(textures, "ttdb_graphics.ttpf"), "fixture");
            File.WriteAllText(Path.Combine(game, "game_scarlett_master.exe"), "fixture");
            File.WriteAllText(Path.Combine(game, "levels.rpf"), "fixture");
            await EnterDirectory(web, game);
            await WaitFor(web, "!document.querySelector('.launch-action').disabled", "A valid directory enables launch");
            Require(LauncherPreferences.Load(state, out warning).GameDirectory == game, "Valid directory is persisted");
            await EnterDirectory(web, Path.Combine(state, "incomplete-path"));
            await WaitFor(web, "document.querySelector('.launch-action').disabled", "An incomplete folder cannot launch the game");
            Require(LauncherPreferences.Load(state, out warning).GameDirectory == game, "An incomplete folder does not replace the last usable directory");
            form.ClientSize = new Size(form.ClientSize.Width + 72, form.ClientSize.Height + 42);
            await WaitFor(web, "innerWidth > 960 && innerHeight > 670", "The test resizes the desktop window");
            File.WriteAllText(Path.Combine(state, "window-test-size.txt"), await web.ExecuteScriptAsync("[innerWidth, innerHeight]"));
        });
    }

    private static void CheckReopenedSettings(string state, string runtime)
    {
        InBrowser(state, async (form, web) =>
        {
            Require(await ReadText(web, "document.querySelector('#game-directory').value") == Path.Combine(state, "游戏 & 测试"),
                "The last usable directory survives a new WebView process");
            await WaitFor(web, "document.getElementById('custom-video-button').textContent.includes('自定义已启用')", "Custom mode restores after restarting");
            var previousSize = new JavaScriptSerializer().Deserialize<int[]>(File.ReadAllText(Path.Combine(state, "window-test-size.txt")));
            await WaitFor(web, "Math.abs(innerWidth - " + previousSize[0] + ") <= 2 && Math.abs(innerHeight - " +
                previousSize[1] + ") <= 2", "Both window dimensions restore after restarting");
            await web.ExecuteScriptAsync("document.getElementById('settings-button').click()");
            await WaitFor(web, "document.querySelector('.settings-dialog[open]') && !document.querySelector('input[name=intro]').checked && " +
                "!document.querySelector('input[name=overlay]').checked && document.querySelector('input[name=neural]').checked && " +
                "document.getElementById('key-bindings-button')", "All settings restore after restarting");
            string warning;
            var saved = LauncherPreferences.Load(state, out warning);
            var start = Launcher.BuildLaunch(NeuralRendering.PortableRunner, saved.GameDirectory, saved.Video(VideoOptions.GetMaxFrames()),
                saved.KeyboardMode, saved.PerformanceOverlay, saved.PlayIntro, saved.NeuralRendering, state);
            Require(warning == null && start.EnvironmentVariables["LARP_GAME_DIR"] == saved.GameDirectory &&
                start.EnvironmentVariables["LARP_SKIP_INTRO"] == "1" && start.EnvironmentVariables["LARP_RESOLUTION"] == "3840x2160" &&
                start.EnvironmentVariables["LARP_FRAME_RATE"] == "60" && start.EnvironmentVariables["LARP_TEXTURE_DETAIL"] == "2 levels down" &&
                start.EnvironmentVariables["LARP_CONTROLS"] == "mnk" && start.EnvironmentVariables["LARP_CONTROLS_INI"] == KeyboardBindings.GetPath(state) &&
                start.EnvironmentVariables["LARP_PERF_OVERLAY"] == "off" && start.EnvironmentVariables["LARP_UPSCALER_SCALE"] == "performance" &&
                start.EnvironmentVariables["UPLIFT_STATE_DIR"] == Path.Combine(state, "DLSS5", "Uplift"), "Restored settings reach the game launch arguments");
        });
    }

    private static async Task PressKey(CoreWebView2 web, string key, int vk, string code = null)
    {
        var json = new JavaScriptSerializer();
        await web.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", json.Serialize(new { type = "keyDown", key, code = code ?? key, windowsVirtualKeyCode = vk }));
        await web.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", json.Serialize(new { type = "keyUp", key, code = code ?? key, windowsVirtualKeyCode = vk }));
    }

    private static async Task AdjustSlider(CoreWebView2 web, string name, string key, int vk)
    {
        await web.ExecuteScriptAsync("document.querySelector('.video-dialog input[name=" + name + "]').focus()");
        await PressKey(web, key, vk);
    }

    private static void CheckWindowModes(string scratch, string state)
    {
        InBrowser(state, async (form, web) =>
        {
            var initial = await web.ExecuteScriptAsync("innerWidth");
            form.Size = form.MinimumSize;
            await WaitFor(web, "innerWidth < " + initial + " && innerWidth >= 695", "WebView resizes down to the supported minimum");
            await WaitFor(web, "(() => {const launch=document.querySelector('.launch-action').getBoundingClientRect(); " +
                "const field=document.querySelector('.lg-field-box').getBoundingClientRect(); " +
                "return launch.height>34 && launch.bottom<=innerHeight && launch.right<=innerWidth && field.bottom<launch.top;})()",
                "The directory and launch action stay clear of each other at the minimum size");
            await Preview(web, Path.Combine(scratch, "launcher-compact.png"));
            await web.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia", "{\"features\":[" +
                "{\"name\":\"prefers-reduced-transparency\",\"value\":\"reduce\"}," +
                "{\"name\":\"prefers-reduced-motion\",\"value\":\"reduce\"}]}");
            await WaitFor(web, "(() => {const d=document.querySelector('.hero-toolbar').dataset; " +
                "return d.transparency==='opaque' && d.reducedMotion==='true' && d.renderer!=='svg';})()",
                "The library falls back to an opaque surface on reduced transparency and respects reduced motion");
        });
        var maximizedState = Path.Combine(state, "maximized-window");
        InBrowser(maximizedState, async (form, web) =>
        {
            form.WindowState = FormWindowState.Maximized;
            await WaitFor(web, "innerWidth >= 950", "The window maximizes");
        });
        InBrowser(maximizedState, async (form, web) =>
        {
            Require(form.WindowState == FormWindowState.Maximized, "A window closed maximized reopens maximized");
            await Task.Delay(1);
        });
    }

    private static void CheckLarpUpdate(string scratch)
    {
        var tag = "v" + (LarpVersions.Catalog.Latest.Number.Major + 1) + ".0.0";
        var fixture = Path.Combine(scratch, "larp-release-zip");
        var bin = Path.Combine(fixture, "Larp", "bin");
        Directory.CreateDirectory(Path.Combine(bin, "D3D12"));
        Directory.CreateDirectory(Path.Combine(bin, "dlss"));
        Directory.CreateDirectory(Path.Combine(bin, "shader-replace"));
        File.WriteAllText(Path.Combine(bin, "larp.exe"), "test runner");
        File.WriteAllText(Path.Combine(bin, "D3D12", "D3D12Core.dll"), "test D3D12");
        File.WriteAllText(Path.Combine(bin, "dlss", "nvngx_dlss.dll"), "test DLSS");
        var name = "larp-" + tag + "-windows-nvidia-FULL.zip";
        var archive = Path.Combine(scratch, name);
        ZipFile.CreateFromDirectory(fixture, archive);

        var hash = Launcher.Sha256(archive);
        Func<bool, string, GitHubRelease> release = (prerelease, digest) => new GitHubRelease
        {
            tag_name = tag,
            draft = false,
            prerelease = prerelease,
            assets = new[] { new GitHubAsset { name = name, state = "uploaded", size = new FileInfo(archive).Length,
                digest = digest, browser_download_url = LarpVersions.Releases + "/download/" + tag + "/" + name } }
        };
        Require(LarpVersions.ParseLatest(release(true, "sha256:" + hash)) == null, "Preview releases are ignored.");
        Require(LarpVersions.ParseLatest(release(false, "sha256:invalid")) == null, "Invalid release digests are ignored.");
        var offer = LarpVersions.ParseLatest(release(false, "sha256:" + hash));
        Require(offer != null && offer.Tag == tag && offer.Archive.FileName == name, "The NVIDIA stable asset is selected.");
        var html = "<clipboard-copy value=\"sha256:" + new string('f', 64) +
            "\" aria-label=\"Copy to clipboard digest for larp-" + tag + "-amd-windows-amd-FULL.zip\">" +
            "<clipboard-copy aria-label=\"Copy to clipboard digest for " + name + "\" value=\"sha256:" + hash + "\">";
        Require(LarpVersions.FindPublicDigest(html, name) == hash, "The public page digest is matched to the NVIDIA archive.");
        Require(LarpVersions.FindPublicDigest(html, "larp-" + tag + "-windows-FULL.zip") == null,
            "A digest from a different archive is rejected.");

        var state = Path.Combine(scratch, "larp-update-state");
        Directory.CreateDirectory(Path.Combine(state, "data"));
        var save = Path.Combine(state, "data", "save");
        File.WriteAllText(save, "player data");
        Launcher.InstallRuntime(archive, state, version: offer).GetAwaiter().GetResult();
        var installed = Launcher.FindRuntime(state);
        var verified = Launcher.RuntimeVersion(installed, state);
        Require(verified != null && verified.Tag == tag && verified.Number > LarpVersions.Catalog.Latest.Number,
            "A dynamically installed version is recognized from disk without another update check.");
        Require(File.ReadAllText(save) == "player data", "Updating does not replace player data.");
        File.WriteAllText(Path.Combine(installed, "bin", "larp.exe"), "modified");
        Require(Launcher.RuntimeVersion(installed, state) == null, "A modified runner fails verification.");
        Console.WriteLine("Verified stable release selection, update persistence and runner integrity.");
    }

    private static void CheckLauncherUpdate()
    {
        var checksum = new string('a', 64);
        var checksumLine = checksum + "  Xbox-Compatibility-Launcher.exe";
        Require(LauncherUpdates.ReadChecksum(checksumLine + "\r\n") == checksum, "The official checksum file is accepted.");
        Require(LauncherUpdates.ReadChecksum(checksumLine + "\n" + checksumLine) == null, "Duplicate checksum entries are rejected.");
        Require(LauncherUpdates.ReadChecksum(checksum + "  unrelated.exe") == null, "A checksum for another file is rejected.");
        var build = new LauncherBuild { ReleaseTag = "v1.0.2", BuiltAt = new DateTimeOffset(2026, 12, 11, 5, 0, 0, TimeSpan.Zero) };
        var asset = new GitHubAsset { name = "Xbox-Compatibility-Launcher.exe", state = "uploaded", size = 128 };
        var release = new GitHubRelease { published_at = "2026-12-12T05:00:00Z", assets = new[] { asset } };
        Action<string> useTag = tag =>
        {
            release.tag_name = tag;
            asset.browser_download_url = "https://github.com/" + LauncherUpdates.Repo + "/releases/download/" + tag + "/" + asset.name;
        };
        useTag("v1.0.3");
        Require(LauncherUpdates.NewerRelease(release, build) == "v1.0.3", "Newer launcher release is detected.");
        release.prerelease = true;
        Require(LauncherUpdates.NewerRelease(release, build) == null, "Preview releases do not trigger an update.");
        release.prerelease = false;
        useTag("v1.0.2");
        Require(LauncherUpdates.NewerRelease(release, build) == null, "The installed release does not prompt again.");
        useTag("v1.0.1");
        Require(LauncherUpdates.NewerRelease(release, build) == null, "A lower same-family version will not trigger an update.");
        useTag("larp-v1.3.0");
        Require(LauncherUpdates.NewerRelease(release, build) == "larp-v1.3.0", "A later Larp-driven launcher release is detected.");
        release.published_at = "2026-12-10T05:00:00Z";
        Require(LauncherUpdates.NewerRelease(release, build) == null, "A release older than the build does not trigger an update.");
        Require(LauncherUpdates.Current.BuiltAt > new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), "The build contains its own timestamp.");
        Console.WriteLine("Verified launcher release detection and version filtering.");
    }

    private static void CheckLarpUpdateUi(string state, string oldArchive, string newArchive, string expectedTag)
    {
        var older = LarpVersions.Catalog.Versions.Single(version => version.Tag == "v1.2.4");
        Launcher.InstallRuntime(oldArchive, state, version: older).GetAwaiter().GetResult();
        var downloads = Directory.CreateDirectory(Path.Combine(state, ComponentDownloads.FolderName)).FullName;
        File.Copy(newArchive, Path.Combine(downloads, Path.GetFileName(newArchive)));
        const string Offer = "Array.from(document.querySelectorAll('dialog[open] button')).some(b => b.textContent.trim() === '暂不更新')";
        InBrowser(state, async (form, web) =>
        {
            await WaitFor(web, Offer, "Startup offers the newer Larp version.", 12000);
            await web.ExecuteScriptAsync("Array.from(document.querySelectorAll('dialog[open] button')).find(b => b.textContent.trim() === '暂不更新').click()");
            await WaitFor(web, "!(" + Offer + ")", "The startup prompt closes.");
            Require(Launcher.RuntimeVersion(Launcher.FindRuntime(state), state) == older, "Deferring keeps the installed version.");
        });
        InBrowser(state, async (form, web) =>
        {
            await WaitFor(web, Offer, "Restarting offers the update again.", 12000);
            await web.ExecuteScriptAsync("Array.from(document.querySelectorAll('dialog[open] button')).find(b => b.textContent.trim() === '立即更新').click()");
            await WaitFor(web, "document.querySelector('.game-status')?.textContent.includes('Larp " +
                expectedTag + " 已就绪。')", "Accepting the prompt installs the update.", 45000);
        });
        var installed = Launcher.RuntimeVersion(Launcher.FindRuntime(state), state);
        Require(installed != null && installed.Tag == expectedTag, "Launch resolves to the updated runtime.");
        Console.WriteLine("Verified the actual WebView2 prompt, postponement, and installation from the prompt.");
    }

    private static void InBrowser(string state, Func<LauncherWindow, CoreWebView2, Task> check)
    {
        Exception failure = null;
        using (var form = new LauncherWindow(state))
        {
            var view = form.Controls.OfType<WebView2>().Single();
            form.ShowInTaskbar = false;
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(-1800, -1800);
            form.Shown += async delegate
            {
                try
                {
                    var watch = Stopwatch.StartNew();
                    while (view.CoreWebView2 == null && watch.ElapsedMilliseconds < 16000) await Task.Delay(40);
                    Require(view.CoreWebView2 != null, "WebView2 initialized");
                    await WaitFor(view.CoreWebView2, "document.querySelector('.launcher-screen[data-ready=true]') !== null", "React received the real launcher state");
                    await check(form, view.CoreWebView2);
                }
                catch (Exception error) { failure = error; }
                finally { form.Close(); }
            };
            Application.Run(form);
        }
        if (failure != null) throw new InvalidOperationException(failure.Message, failure);
    }

    private static async Task WaitFor(CoreWebView2 web, string predicate, string description, int timeout = 7000)
    {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < timeout)
        {
            if (await web.ExecuteScriptAsync("Boolean(" + predicate + ")") == "true") return;
            await Task.Delay(45);
        }
        throw new InvalidOperationException(description);
    }

    private static async Task<string> ReadText(CoreWebView2 web, string expression)
    {
        return new JavaScriptSerializer().Deserialize<string>(await web.ExecuteScriptAsync(expression));
    }

    private static async Task EnterDirectory(CoreWebView2 web, string path)
    {
        var value = new JavaScriptSerializer().Serialize(path);
        await web.ExecuteScriptAsync("(() => { window.testPath = null; chrome.webview.addEventListener('message', function verify(event) {" +
            "if (event.data.path !== " + value + ") return; window.testPath = event.data.path;" +
            "chrome.webview.removeEventListener('message', verify); });" +
            "const field = document.querySelector('#game-directory');" +
            "Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set.call(field," + value + ");" +
            "field.dispatchEvent(new Event('input',{bubbles:true}));" +
            "field.dispatchEvent(new FocusEvent('focusout',{bubbles:true})); })()");
        if (await web.ExecuteScriptAsync("window.testPath === " + value) != "true")
            await WaitFor(web, "window.testPath === " + value, "The native host acknowledges the edited directory");
    }

    private static async Task DragSwitch(CoreWebView2 web, string name)
    {
        var serializer = new JavaScriptSerializer();
        var position = serializer.Deserialize<double[]>(await web.ExecuteScriptAsync("(() => {const r = " +
            "document.querySelector('input[name=" + name + "]').parentElement.querySelector('.lg-switch-track').getBoundingClientRect();" +
            "return [r.left + 5, r.right - 5, (r.top + r.bottom) / 2];})()"));
        var from = position[0];
        var to = position[1];
        var y = position[2];
        await web.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", serializer.Serialize(new { type = "mouseMoved", x = from, y }));
        await web.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", serializer.Serialize(new { type = "mousePressed", x = from, y, button = "left", buttons = 1, clickCount = 1 }));
        for (var step = 1; step <= 5; step++)
        {
            var x = from + (to - from) * step / 5;
            await web.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", serializer.Serialize(new { type = "mouseMoved", x, y, button = "left", buttons = 1 }));
            await Task.Delay(18);
        }
        await web.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", serializer.Serialize(new { type = "mouseReleased", x = to, y, button = "left", clickCount = 1 }));
    }

    private static async Task Preview(CoreWebView2 web, string destination)
    {
        await Task.Delay(330);
        using (var output = File.Create(destination))
            await web.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, output);
    }

    private static void CheckPreferencesFile(string scratch)
    {
        var directory = Path.Combine(scratch, "preferences-fixture-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var legacy = @"D:\游戏目录";
        File.WriteAllText(Path.Combine(directory, "game-dir.txt"), legacy + Environment.NewLine);
        var path = Path.Combine(directory, "launcher-settings.xml");
        File.WriteAllText(path, "<launcher-settings><preset>bad</preset><play-intro>bad</play-intro><frame-generation>true</frame-generation></launcher-settings>");
        string warning;
        var loaded = LauncherPreferences.Load(directory, out warning);
        Require(warning == null && loaded.GameDirectory == legacy && loaded.Preset == LaunchPreset.Balanced
            && loaded.PlayIntro && loaded.FrameMultiplier == 2 && loaded.PerformanceOverlay && !loaded.NeuralRendering, "Missing and invalid values fall back individually");
        Require(loaded.DlssModel == "L", "Existing settings without a DLSS model default to L");
        var video = VideoOptions.ForPreset(LaunchPreset.Quality).WithFrames(2, 60);
        var defaultModel = Launcher.BuildLaunch(directory, legacy, video, false, true, false, false, directory, loaded.DlssModel);
        loaded.DlssModel = "M";
        loaded.Save(directory);
        loaded = LauncherPreferences.Load(directory, out warning);
        Require(warning == null && loaded.DlssModel == "M", "An explicitly saved DLSS model survives reopening");
        var afterModel = Launcher.BuildLaunch(directory, legacy, video, false, true, false, false, directory, loaded.DlssModel);
        Require(defaultModel.EnvironmentVariables["LARP_DLSS_PRESET"] == "L" && afterModel.EnvironmentVariables["LARP_DLSS_PRESET"] == "M",
            "The DLSS model is sent to Larp for super resolution");
        foreach (var key in new[] { "LARP_RESOLUTION", "LARP_UPSCALER_SCALE", "LARP_FRAME_GENERATOR", "LARP_FRAME_GENERATION" })
            Require(defaultModel.EnvironmentVariables[key] == afterModel.EnvironmentVariables[key], "Selecting a DLSS model leaves " + key + " intact");

        File.WriteAllText(path, "<launcher-settings><preset>HighResolution</preset><frame-generation>true</frame-generation></launcher-settings>");
        loaded = LauncherPreferences.Load(directory, out warning);
        var migrated = loaded.Video(2);
        Require(warning == null && loaded.Preset == LaunchPreset.Custom && migrated.Resolution == "2560x1440" &&
            migrated.Dlss == "0.833333" && migrated.Frames == 2, "A retired preset keeps its original output, scaling, and frame generation");

        File.WriteAllText(path, "<launcher-settings>");
        loaded = LauncherPreferences.Load(directory, out warning);
        Require(warning != null && loaded.GameDirectory == legacy && loaded.PlayIntro, "Malformed settings still load launcher defaults and the legacy folder");
        loaded.Save(directory);
        var persisted = File.ReadAllBytes(path);
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            loaded.PlayIntro = false;
            var blocked = false;
            try { loaded.Save(directory); }
            catch (IOException) { blocked = true; }
            catch (UnauthorizedAccessException) { blocked = true; }
            Require(blocked, "An exclusive destination blocks replacement");
        }
        Require(File.ReadAllBytes(path).SequenceEqual(persisted) && Directory.GetFiles(directory, "*.tmp").Length == 0, "Failed write preserves the previous preferences and removes staging data");
    }

    private static void CheckNeuralRendering(string scratch, string runtime)
    {
        var experiment = NeuralRendering.PortableRunner;
        Require(!NeuralRendering.IsPresent(runtime) && NeuralRendering.IsPresent(experiment), "The two launch paths have separate graphics components");
        Require(Launcher.IsRuntime(experiment), "The experimental path uses the pinned Larp runtime");
        var normal = Launcher.BuildLaunch(runtime, Launcher.DefaultGame, LaunchPreset.Quality, true, true);
        var withNeural = Launcher.BuildLaunch(experiment, Launcher.DefaultGame, LaunchPreset.Quality, true, true, true, true);
        Require(withNeural.EnvironmentVariables["LARP_DATA_DIR"] == normal.EnvironmentVariables["LARP_DATA_DIR"]
            && withNeural.EnvironmentVariables["LARP_CACHE_DIR"] == normal.EnvironmentVariables["LARP_CACHE_DIR"], "The normal and experimental modes use the same saves and shader cache");
        Require(withNeural.EnvironmentVariables["LARP_FG_BACKEND"] == "streamline" && withNeural.EnvironmentVariables["LARP_FRAME_GENERATION"] == "2x", "DLSS 5 does not override the frame generation choice");

        var fixture = Path.Combine(scratch, "reshade-fixture-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(fixture);
        var path = Path.Combine(fixture, "ReShade.ini");
        NeuralRendering.Configure(fixture, fixture);
        var defaults = File.ReadAllText(path);
        Require(defaults.Contains("ResolutionMode=3") && defaults.Contains("ResolutionAfterDlss=3") && defaults.Contains("EnableKey=119"), "Fresh settings use the tested half-resolution mode and toggle key");
        File.WriteAllText(path, defaults.Replace("ResolutionMode=3", "ResolutionMode=2").Replace("Enabled=1", "Enabled=0"));
        NeuralRendering.Configure(fixture, fixture);
        var after = File.ReadAllLines(path);
        Require(after.Contains("ResolutionMode=2") && after.Contains("Enabled=1") && after.Contains("StartEnabled=1") && !after.Contains("Enabled=0"), "Relaunch re-enables neural rendering and preserves custom tuning");
    }

    private static int CheckRealRendering(string runtime, string state, string log)
    {
        Require(Launcher.IsRuntime(runtime) && NeuralRendering.IsPresent(runtime), "Isolated production launch inputs");
        Require(Process.GetProcessesByName("larp").Length == 0, "An existing game must finish before the test");
        NeuralRendering.Prepare(runtime, state);
        var reshape = Path.Combine(runtime, "bin", "ReShade.log");
        var info = Launcher.BuildLaunch(runtime, Launcher.DefaultGame, LaunchPreset.Performance, true, true, false, true, state);
        using (var game = new Process { StartInfo = info })
        {
            var completion = Launcher.RunLogged(game, log);
            if (completion.IsCompleted) return completion.GetAwaiter().GetResult();
            Console.WriteLine("Isolated real game started. PID " + game.Id);
            var elapsed = Stopwatch.StartNew();
            var verified = false;
            try
            {
                while (!completion.IsCompleted && elapsed.Elapsed < TimeSpan.FromSeconds(115))
                {
                    var upl = ReadGrowingFile(reshape);
                    var larp = ReadGrowingFile(log);
                    if (upl.Contains("NR feature created 960x540") && upl.Contains("NR trigger: after DLSS")
                        && upl.Contains("enabled D3D12 evaluation recorded (NGX 0x00000001")
                        && larp.Contains("DLSS Frame Generation switched on=true times=2"))
                    {
                        verified = true;
                        Console.WriteLine("Production settings reached the copies of Larp and Uplift: 960x540 NR and Streamline 2x.");
                        break;
                    }
                    Thread.Sleep(750);
                }
                if (!completion.IsCompleted)
                    Console.WriteLine("Sent exit request to the isolated game window: " + GameExit.Request(game));
                if (completion.Wait(TimeSpan.FromSeconds(7))) Console.WriteLine("Exit code after window request: " + completion.Result);
                else Console.WriteLine("The graceful request did not complete within seven seconds.");
            }
            finally
            {
                if (!game.HasExited) game.Kill();
                completion.Wait(TimeSpan.FromSeconds(8));
            }
            return verified ? 0 : 3;
        }
    }

    private static string ReadGrowingFile(string path)
    {
        if (!File.Exists(path)) return "";
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var reader = new StreamReader(stream)) return reader.ReadToEnd();
    }

    private static void CheckSaveBackups(string scratch)
    {
        var fixture = Path.Combine(scratch, "save-fixture-" + Guid.NewGuid().ToString("N"));
        var saves = Path.Combine(fixture, "saves");
        var backups = Path.Combine(fixture, "save-backups");
        SaveBackups.Create(saves, backups);
        Require(!Directory.Exists(backups), "Missing saves do not produce an archive");

        var slot = Path.Combine(saves, "profile", "slot", "v1");
        Directory.CreateDirectory(slot);
        File.WriteAllText(Path.Combine(fixture, "outside-save-tree.txt"), "exclude this file");
        var manifest = Path.Combine(slot, "manifest");
        var content = Path.Combine(slot, "0");
        File.WriteAllText(manifest, "2 parts");
        File.WriteAllText(content, "progress-1");
        File.WriteAllText(Path.Combine(slot, "1"), "extra part");
        SaveBackups.Create(saves, backups);
        var first = Directory.GetFiles(backups, "GTA6-save-*.zip").Single();
        using (var archive = ZipFile.OpenRead(first))
            Require(archive.GetEntry("saves/profile/slot/v1/manifest") != null, "Archive stores portable ZIP paths");
        var extracted = Path.Combine(fixture, "extracted");
        ZipFile.ExtractToDirectory(first, extracted);
        var extractedSlot = Path.Combine(extracted, "saves", "profile", "slot", "v1");
        Require(File.ReadAllText(Path.Combine(extractedSlot, "manifest")) == "2 parts", "Save manifest preserved in its directory");
        Require(File.ReadAllText(Path.Combine(extractedSlot, "0")) == "progress-1", "Save data can be extracted");
        Require(Directory.GetFiles(extracted, "*", SearchOption.AllDirectories).Length == 3, "Only the save tree is archived");

        File.SetLastWriteTimeUtc(content, DateTime.UtcNow.AddHours(-1));
        SaveBackups.Create(saves, backups);
        Require(Directory.GetFiles(backups, "GTA6-save-*.zip").Single() == first, "Identical content does not use another backup slot");

        var manual = Path.Combine(backups, "GTA6-save-manual.zip");
        File.WriteAllText(manual, "user-managed file");
        for (var version = 2; version <= 7; version++)
        {
            File.WriteAllText(content, "progress-" + version);
            SaveBackups.Create(saves, backups);
        }
        var retained = Directory.GetFiles(backups, "GTA6-save-*.zip").Where(path => path != manual).ToArray();
        Require(retained.Length == 5 && File.Exists(manual), "Only the five latest managed backups are retained");
        var retainedProgress = retained.Select(archivePath =>
        {
            using (var archive = ZipFile.OpenRead(archivePath))
            {
                var entry = archive.Entries.Single(item => item.Name == "0");
                using (var reader = new StreamReader(entry.Open())) return reader.ReadToEnd();
            }
        });
        Require(retainedProgress.OrderBy(value => value).SequenceEqual(Enumerable.Range(3, 5).Select(version => "progress-" + version)), "Old snapshots are pruned only after new ones are complete");

        using (File.Open(content, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var failed = false;
            try { SaveBackups.Create(saves, backups); }
            catch (IOException) { failed = true; }
            Require(failed, "A locked save prevents publication of a partial backup");
        }
        Require(retained.All(File.Exists) && Directory.GetFiles(backups, "*.partial").Length == 0, "An interrupted archive preserves previous backups");
        Require(File.ReadAllText(content) == "progress-7", "Live save data is read-only during backup");
        var legacyName = "GTA6-save-20250209-111213-0000000-abcdef12.zip";
        File.Copy(retained[0], Path.Combine(backups, legacyName));
        Require(SaveBackups.ArchivesIn(backups).Last().Name == legacyName, "Legacy archives use their saved date rather than a copied file timestamp");
        SaveBackups.Restore(saves, backups, legacyName);
        var recovery = SaveBackups.ArchivesIn(Path.Combine(backups, "恢复前备份")).Single();
        using (var zip = ZipFile.OpenRead(recovery.FullName))
            Require(zip.GetEntry("saves/profile/slot/v1/0") != null, "Restoring preserves a recovery archive");
        var activeContents = File.ReadAllText(content);
        var invalidName = "GTA6-save-20250209-111213-0000000-abcdef13.zip";
        using (var zip = ZipFile.Open(Path.Combine(backups, invalidName), ZipArchiveMode.Create))
            zip.CreateEntry("saves/../outside.txt");
        var rejected = false;
        try { SaveBackups.Restore(saves, backups, invalidName); }
        catch (InvalidDataException) { rejected = true; }
        Require(rejected && File.ReadAllText(content) == activeContents && !File.Exists(Path.Combine(fixture, "outside.txt")),
            "Invalid archive entries leave live saves untouched");
        Require(SaveBackups.Prune(backups, 2) && SaveBackups.ArchivesIn(backups).Length == 2 &&
            !File.Exists(Path.Combine(backups, legacyName)) && File.Exists(manual), "Retention removes the oldest managed archives");
    }

    private static void Require(bool test, string message)
    {
        if (!test) throw new InvalidOperationException(message);
    }
}
