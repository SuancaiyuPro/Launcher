using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Gta6LaptopLauncher
{
    internal enum LaunchPreset
    {
        Balanced,
        Performance,
        Quality,
        HighResolution,
        Custom
    }

    internal static class Launcher
    {
        internal const string DefaultGame = "";
        internal static readonly string State = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "GTA6-4060-Launcher");
        internal static readonly string PortableRunner = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "LarpRuntime");
        internal static readonly string InstalledRunner = Path.Combine(State, "LarpRuntime");

        [STAThread]
        private static void Main(string[] args)
        {
            LauncherData.EnableLongPaths();
            if (args.Length == 1 && args[0] == LauncherSelfUpdate.ApplyArgument)
            {
                LauncherSelfUpdate.Apply();
                return;
            }
            var updateToken = args.Length == 2 && args[0] == LauncherSelfUpdate.ReadyArgument ? args[1] : null;
            bool firstInstance;
            using (var singleton = new Mutex(true, @"Local\GTA6-4060-Launcher", out firstInstance))
            {
                if (!firstInstance)
                {
                    MessageBox.Show("启动器已经打开。", "Xbox 兼容层启动器");
                    return;
                }
                LauncherWebDependencies.Register();
                try { RunDesktop(updateToken); }
                catch (Exception error)
                {
                    MessageBox.Show("启动器界面未能打开。\r\n" + error.Message, "Xbox 兼容层启动器", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunDesktop(string updateToken)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try { Directory.CreateDirectory(State); }
            catch (IOException error) { throw new IOException("无法创建便携数据目录。请确认启动器所在的文件夹可写。\r\n" + error.Message, error); }
            catch (UnauthorizedAccessException error) { throw new IOException("启动器需要对所在目录的写入权限。请解压到可写文件夹后运行。\r\n" + error.Message, error); }
            LauncherWebDependencies.ConfigureLoader();
            Application.Run(new LauncherWindow(State, updateToken));
        }

        internal static string Sha256(string path)
        {
            using (var input = File.OpenRead(path))
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "");
        }

        internal static string GameExe(string folder)
        {
            return Path.Combine(folder, "game_scarlett_master.exe");
        }

        internal static string GameIssue(string folder)
        {
            if (String.IsNullOrWhiteSpace(folder) || !Path.IsPathRooted(folder) || !File.Exists(GameExe(folder)))
                return "请选择含有 game_scarlett_master.exe 的游戏目录。";

            var textures = new FileInfo(Path.Combine(folder, @"data\ttdb\graphics\ttdb_graphics.ttpf"));
            if (!textures.Exists || textures.Length == 0)
                return "游戏目录缺少纹理数据库 data\\ttdb\\graphics\\ttdb_graphics.ttpf。";

            return File.Exists(Path.Combine(folder, "levels.rpf")) ? null : "游戏目录缺少 levels.rpf。";
        }

#if CHANNEL_RELEASE
        internal static string DiscoverGame(string saved, string launcherDirectory)
        {
            var folder = new DirectoryInfo(launcherDirectory);
            var candidates = new[] { saved, folder.FullName, Path.Combine(folder.FullName, "game"),
                folder.Parent == null ? null : folder.Parent.FullName };
            foreach (var candidate in candidates.Where(candidate => !String.IsNullOrWhiteSpace(candidate)))
            {
                try { if (GameIssue(candidate) == null) return candidate; }
                catch (ArgumentException) { }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return saved ?? "";
        }
#endif

        internal static bool IsRuntime(string root)
        {
            return RuntimeVersion(root) != null;
        }

        private static string RuntimeRunner(string root)
        {
            if (String.IsNullOrEmpty(root)) return null;
            var runner = Path.Combine(root, @"bin\larp.exe");
            if (!File.Exists(runner) || !File.Exists(Path.Combine(root, @"bin\D3D12\D3D12Core.dll")) ||
                !File.Exists(Path.Combine(root, @"bin\dlss\nvngx_dlss.dll")) ||
                !Directory.Exists(Path.Combine(root, @"bin\shader-replace"))) return null;
            return runner;
        }

        internal static LarpVersion RuntimeVersion(string root, string state = null)
        {
            var runner = RuntimeRunner(root);
            if (runner == null) return null;
            var hash = Sha256(runner);
            if (state != null && String.Equals(Path.GetDirectoryName(Path.GetFullPath(root)), Path.GetFullPath(state),
                StringComparison.OrdinalIgnoreCase))
            {
                var installed = LarpVersions.ReadInstalled(root);
                if (installed != null && hash.Equals(installed.RunnerSha, StringComparison.OrdinalIgnoreCase)) return installed;
            }
            return LarpVersions.Catalog.Versions.FirstOrDefault(version =>
                hash.Equals(version.RunnerSha, StringComparison.OrdinalIgnoreCase));
        }

        internal static string FindRuntime(string state = null, LarpVersion version = null)
        {
            state = state ?? State;
            var managed = version != null ? new[] { Path.Combine(state, version.FolderName) } :
                Directory.Exists(state) ? Directory.GetDirectories(state, "LarpRuntime-v*").Where(path =>
                    LarpVersions.IsStableTag(Path.GetFileName(path).Substring("LarpRuntime-".Length))) :
                    Enumerable.Empty<string>();
            return managed.Concat(new[] { PortableRunner, Path.Combine(state, "LarpRuntime") })
                .Select(path => new { Path = path, Version = RuntimeVersion(path, state) })
                .Where(candidate => candidate.Version != null && (version == null || candidate.Version == version))
                .OrderByDescending(candidate => candidate.Version.Number)
                .Select(candidate => candidate.Path).FirstOrDefault();
        }

        internal static string FindStreamline(string runtime)
        {
            return StreamlineRuntime.Find(runtime);
        }

        internal static async Task InstallRuntime(string localZip, string stateDirectory = null,
            IProgress<ComponentProgress> progress = null, CancellationToken cancellation = default(CancellationToken),
            LarpVersion version = null)
        {
            var state = stateDirectory ?? State;
            version = version ?? LarpVersions.Catalog.Latest;
            var installed = Path.Combine(state, version.FolderName);
            var archive = localZip ?? await ComponentDownloads.Get(state, version.Archive, progress, cancellation).ConfigureAwait(false);
            if (localZip != null)
            {
                ComponentDownloads.Report(progress, "正在校验 Larp ZIP…");
                if (!Sha256(archive).Equals(version.ArchiveSha, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("ZIP 的 SHA-256 与项目发布页不一致，请重新获取原版完整包。");
            }
            cancellation.ThrowIfCancellationRequested();
            var stage = Directory.CreateDirectory(Path.Combine(state, "install-" + Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                ComponentDownloads.Report(progress, "正在解包 Larp 运行组件…");
                var unpacked = Path.Combine(stage, "unpacked");
                ZipFile.ExtractToDirectory(archive, unpacked);
                cancellation.ThrowIfCancellationRequested();
                var runner = new[] { unpacked }.Concat(Directory.GetDirectories(unpacked)).Select(RuntimeRunner)
                    .FirstOrDefault(path => path != null && (version.RunnerSha == null ||
                        Sha256(path).Equals(version.RunnerSha, StringComparison.OrdinalIgnoreCase)));
                if (runner == null)
                    throw new InvalidDataException("压缩包缺少完整的 Larp Windows NVIDIA 运行组件。");

                var runtimeBin = Path.GetDirectoryName(runner);
                var runtime = Path.GetDirectoryName(runtimeBin);
                var runnerSha = version.RunnerSha ?? Sha256(runner);
                var payload = Path.Combine(stage, "runtime");
                var payloadBin = Directory.CreateDirectory(Path.Combine(payload, "bin")).FullName;
                foreach (var name in new[] { "D3D12", "dlss", "fsr", "shader-replace", "streamline" })
                {
                    var from = Path.Combine(runtimeBin, name);
                    if (Directory.Exists(from)) Directory.Move(from, Path.Combine(payloadBin, name));
                }
                foreach (var name in new[] { "larp.exe", "msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll" })
                {
                    var from = Path.Combine(runtimeBin, name);
                    if (File.Exists(from)) File.Move(from, Path.Combine(payloadBin, name));
                }
                if (File.Exists(Path.Combine(runtime, "BUILD.txt")))
                    File.Copy(Path.Combine(runtime, "BUILD.txt"), Path.Combine(payload, "BUILD.txt"));
                ComponentDownloads.Report(progress, "正在验证并安装 Larp 运行组件…");
                var installedRunner = RuntimeRunner(payload);
                if (installedRunner == null || !Sha256(installedRunner).Equals(runnerSha, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("运行组件安装校验未通过。");
                if (version.RunnerSha == null) LarpVersions.WriteInstalled(payload, version, runnerSha);
                cancellation.ThrowIfCancellationRequested();

                string backup = null;
                if (Directory.Exists(installed))
                {
                    backup = installed + ".backup-" + Guid.NewGuid().ToString("N");
                    Directory.Move(installed, backup);
                }
                try { Directory.Move(payload, installed); }
                catch
                {
                    if (backup != null && !Directory.Exists(installed)) Directory.Move(backup, installed);
                    throw;
                }
                if (localZip == null) ComponentDownloads.Discard(archive);
            }
            finally
            {
                try { Directory.Delete(stage, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        internal static ProcessStartInfo BuildLaunch(string runtime, string game, LaunchPreset preset, bool frames, bool overlay,
            bool playIntro = true, bool neuralRendering = false, string state = null)
        {
            return BuildLaunch(runtime, game, VideoOptions.ForPreset(preset).WithFrames(frames ? 2 : 0, 30),
                false, overlay, playIntro, neuralRendering, state);
        }

        internal static ProcessStartInfo BuildLaunch(string runtime, string game, VideoOptions video, bool keyboard, bool overlay,
            bool playIntro, bool neuralRendering, string state, string dlssModel = null)
        {
            state = state ?? State;
            var profile = new ProcessStartInfo
            {
                FileName = Path.Combine(runtime, @"bin\larp.exe"),
                Arguments = "run \"" + GameExe(game) + "\" --execute --console series-s --stream-budget 2500",
                WorkingDirectory = runtime,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (var key in profile.EnvironmentVariables.Keys.Cast<string>().Where(k =>
                k.StartsWith("LARP_", StringComparison.OrdinalIgnoreCase) || k.StartsWith("UPLIFT_", StringComparison.OrdinalIgnoreCase)).ToArray())
                profile.EnvironmentVariables.Remove(key);

            var settings = new Dictionary<string, string>
            {
                { "LARP_GAME_DIR", game },
                { "LARP_DATA_DIR", Path.Combine(state, "data") },
                { "LARP_CACHE_DIR", Path.Combine(state, "cache") },
                { "LARP_DLSS_PATH", Path.Combine(runtime, @"bin\dlss") },
                { "LARP_FSR_PATH", Path.Combine(runtime, @"bin\fsr") },
                { "LARP_SHADER_REPLACE", Path.Combine(runtime, @"bin\shader-replace") },
                { "LARP_CONTROLS", keyboard ? "mnk" : "pad" },
                { "LARP_RESOLUTION", video.Resolution },
                { "LARP_DISPLAY_MODE", "borderless" },
                { "LARP_FRAME_RATE", video.Limit.ToString(System.Globalization.CultureInfo.InvariantCulture) },
                { "LARP_UPSCALER", "dlss" },
                { "LARP_UPSCALER_SCALE", video.Dlss },
                { "LARP_TEXTURE_DETAIL", video.Texture },
                { "LARP_FRAME_GENERATOR", "dlss" },
                { "LARP_FRAME_GENERATION", video.Frames == 0 ? "off" : video.Frames.ToString(System.Globalization.CultureInfo.InvariantCulture) + "x" },
                { "LARP_PERF_OVERLAY", overlay ? "mini" : "off" },
                { "LARP_REFLEX", "on" },
                { "LARP_SKIP_INTRO", playIntro ? "0" : "1" },
                { "LARP_NO_MODS", "1" },
                { "RUST_LOG", "info" }
            };
            if (dlssModel != null) settings["LARP_DLSS_PRESET"] = dlssModel;
            if (keyboard) settings["LARP_CONTROLS_INI"] = KeyboardBindings.GetPath(state);
            var streamline = video.Frames > 0 ? FindStreamline(runtime) : null;
            if (streamline != null)
            {
                settings["LARP_FG_BACKEND"] = "streamline";
                settings["LARP_STREAMLINE_DIR"] = streamline;
            }
            if (neuralRendering) settings["UPLIFT_STATE_DIR"] = Path.Combine(state, "DLSS5", "Uplift");
            foreach (var setting in settings) profile.EnvironmentVariables[setting.Key] = setting.Value;
            return profile;
        }

        internal static async Task<int> RunLogged(Process process, string log)
        {
            using (var writer = new StreamWriter(new FileStream(log, FileMode.CreateNew, FileAccess.Write, FileShare.Read)))
            {
                var info = process.StartInfo;
                writer.AutoFlush = true;
                var writerLock = new object();
                DataReceivedEventHandler writeLine = delegate(object sender, DataReceivedEventArgs e)
                {
                    if (e.Data == null) return;
                    lock (writerLock) writer.WriteLine(e.Data);
                };
                process.OutputDataReceived += writeLine;
                process.ErrorDataReceived += writeLine;
                writer.WriteLine("Xbox compatibility launcher | " + DateTime.Now.ToString("s"));
                var frameGeneration = info.EnvironmentVariables["LARP_FRAME_GENERATION"];
                if (info.EnvironmentVariables.ContainsKey("LARP_FG_BACKEND"))
                    frameGeneration += " (" + info.EnvironmentVariables["LARP_FG_BACKEND"] + ")";
                writer.WriteLine("Series S | " + info.EnvironmentVariables["LARP_RESOLUTION"]
                    + " | DLSS " + info.EnvironmentVariables["LARP_UPSCALER_SCALE"]
                    + (info.EnvironmentVariables.ContainsKey("LARP_DLSS_PRESET") ? " (model " + info.EnvironmentVariables["LARP_DLSS_PRESET"] + ")" : "")
                    + " | FG " + frameGeneration
                    + " | Controls " + info.EnvironmentVariables["LARP_CONTROLS"]
                    + " | Intro " + (info.EnvironmentVariables["LARP_SKIP_INTRO"] == "0" ? "on" : "off")
                    + " | DLSS 5 " + (info.EnvironmentVariables.ContainsKey("UPLIFT_STATE_DIR") ? "requested" : "off"));
                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                await Task.Run(() => process.WaitForExit());
                writer.WriteLine("Exit: 0x" + process.ExitCode.ToString("X8"));
                return process.ExitCode;
            }
        }
    }
}
