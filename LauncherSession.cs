using System;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Gta6LaptopLauncher
{
    internal sealed partial class LauncherWindow : Form
    {
        private readonly string stateDirectory;
        private readonly LauncherPreferences preferences;
        private readonly int maxFrames = VideoOptions.GetMaxFrames();
        private object keyboardBindings;
        private string keyboardFeedback;
        private string path, pathError, status, statusTone, preferencesSaveError;
        private string runtime;
        private LarpVersion runtimeVersion;
        private LarpVersion onlineRuntime;
        private GitHubRelease launcherOffer;
        private string launcherUpdate { get { return launcherOffer == null ? null : launcherOffer.tag_name; } }
        private string updateCheckStatus, updateToken;
        private bool checkingUpdates, checkedUpdates, dismissedRuntimeUpdate, dismissedLauncherUpdate;
        private LarpVersion latestRuntime { get { return onlineRuntime ?? LarpVersions.Catalog.Latest; } }
        private bool runtimeUpdate { get { return runtimeVersion != null && runtimeVersion.Number < latestRuntime.Number; } }
        private bool busy, neuralReady, savedPreferences;
        private string backupStatus;
        private CancellationTokenSource installationCancellation;
        private ComponentProgress installationProgress;
        private string installationJob, installationState;
        private StorageSnapshot storage;
        private bool storageBusy;
        private string storageMessage;
        private bool storageError;
        private FileInfo[] backups = new FileInfo[0];
        private string saves { get { return Path.Combine(stateDirectory, "data", "7952987A", "saves"); } }
        private string backupsDirectory { get { return Path.Combine(stateDirectory, "save-backups"); } }
        private string neuralRuntime
        {
            get
            {
                if (!String.IsNullOrEmpty(preferences.NeuralDirectory)) return preferences.NeuralDirectory;
                var managed = NeuralRendering.InstalledRunner(stateDirectory);
                var portable = NeuralRendering.PortableRunner;
                if (NeuralRendering.IsPresent(managed)) return managed;
                if (NeuralRendering.IsPresent(portable)) return portable;
                return NeuralRendering.HasRunner(managed) ? managed : portable;
            }
        }
        private bool forcedExit, exitPending;
        private Process runningGame;
        private Task<int> gameCompletion;
        private TaskCompletionSource<bool> exitConfirmation;

        internal LauncherWindow(string stateDirectory, string updateToken = null)
        {
            this.stateDirectory = stateDirectory;
            this.updateToken = updateToken;
            string warning;
            preferences = LauncherPreferences.Load(stateDirectory, out warning);
#if CHANNEL_RELEASE
            path = Launcher.DiscoverGame(preferences.GameDirectory, AppDomain.CurrentDomain.BaseDirectory);
#else
            path = preferences.GameDirectory;
#endif
            RefreshState();
            if (warning != null) SetStatus("读取启动器设置时出错。" + warning, "error");
            BuildHost();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (busy && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                WindowState = FormWindowState.Minimized;
            }
            base.OnFormClosing(e);
            if (!e.Cancel && (RememberWindowSize() || preferencesSaveError != null)) SavePreferences();
        }

        internal async Task Dispatch(UiCommand message)
        {
            switch (message.Action)
            {
                case "path":
                    if (!busy && message.Value != null) SetPath(message.Value);
                    break;
                case "preset":
                    if (!busy && (message.Value == "Balanced" || message.Value == "Quality"))
                    {
                        var selected = (LaunchPreset)Enum.Parse(typeof(LaunchPreset), message.Value);
                        if (preferences.Preset != selected)
                        {
                            preferences.Preset = selected;
                            SavePreferences();
                        }
                    }
                    break;
                case "custom-video":
                    if (!busy && message.Video != null && message.Video.IsValid(maxFrames))
                    {
                        preferences.CustomVideo = message.Video;
                        preferences.Preset = LaunchPreset.Custom;
                        preferences.FrameMultiplier = message.Video.Frames;
                        preferences.FrameLimit = message.Video.Limit;
                        SavePreferences();
                    }
                    break;
                case "input-mode":
                    if (!busy && (message.Value == "pad" || message.Value == "mnk"))
                    {
                        preferences.KeyboardMode = message.Value == "mnk";
                        SavePreferences();
                    }
                    break;
                case "key-menu":
                    keyboardFeedback = null;
                    UpdateKeyboardBindings(null);
                    break;
                case "key-binding":
                    if (!busy && preferences.KeyboardMode) UpdateKeyboardBindings(() => KeyboardBindings.Set(stateDirectory, message.Value, message.Key));
                    break;
                case "keyboard-driving":
                    if (!busy && preferences.KeyboardMode && message.Checked.HasValue)
                        UpdateKeyboardBindings(() => KeyboardBindings.SetDriving(stateDirectory, message.Checked.Value));
                    break;
                case "setting":
                    if (message.Checked.HasValue) SetSetting(message.Value, message.Checked.Value);
                    break;
                case "browse":
                    if (!busy) ChooseGame();
                    break;
                case "backups":
                    backupStatus = null;
                    ReloadBackups();
                    PublishState();
                    break;
                case "backup-folder":
                    OpenFolder(backupsDirectory);
                    break;
                case "backup-limit":
                    int limit;
                    if (!busy && int.TryParse(message.Value, NumberStyles.None, CultureInfo.InvariantCulture, out limit)
                        && limit >= 1 && limit <= SaveBackups.MaximumLimit && limit != preferences.BackupLimit)
                    {
                        var previousLimit = preferences.BackupLimit;
                        preferences.BackupLimit = limit;
                        SavePreferences();
                        if (preferencesSaveError != null)
                        {
                            preferences.BackupLimit = previousLimit;
                            backupStatus = "保存保留数量失败。" + preferencesSaveError;
                        }
                        else backupStatus = SaveBackups.Prune(backupsDirectory, limit) ? "保留数量已保存。" : "部分旧备份暂时无法删除。";
                        ReloadBackups();
                        PublishState();
                    }
                    break;
                case "restore-backup":
                    if (!busy && message.Value != null) await RestoreBackup(message.Value);
                    break;
                case "download":
                    if (!busy && (runtimeVersion == null || runtimeUpdate))
                    {
                        dismissedRuntimeUpdate = true;
                        await Install(null);
                    }
                    break;
                case "dismiss-runtime-update":
                    dismissedRuntimeUpdate = true;
                    PublishState();
                    break;
                case "check-updates":
                    await CheckUpdates(true);
                    break;
                case "dismiss-launcher-update":
                    dismissedLauncherUpdate = true;
                    PublishState();
                    break;
                case "install-launcher-update":
                    await UpdateLauncher();
                    break;
                case "install-cancel":
                    if (installationCancellation != null && !installationCancellation.IsCancellationRequested)
                    {
                        installationState = "cancelling";
                        installationProgress = new ComponentProgress("正在取消安装…");
                        PublishState();
                        installationCancellation.Cancel();
                    }
                    break;
                case "install-retry":
                    if (!busy && (installationState == "failed" || installationState == "cancelled"))
                    {
                        if (installationJob == "launcher") await UpdateLauncher();
                        else if (installationJob == "neural") await DownloadNeural();
                        else if (installationJob == "neural-import") await ChooseNeuralLibrary();
                        else if (runtimeVersion == null || runtimeUpdate)
                        {
                            if (installationJob == "import") await ImportZip();
                            else await Install(null, installationJob == "launch" && pathError == null);
                        }
                    }
                    break;
                case "neural-folder":
                    if (!busy) await ChooseNeural();
                    break;
                case "neural-download":
                    if (!busy) await DownloadNeural();
                    break;
                case "neural-library":
                    if (!busy && NeuralRendering.AddonsPresent(stateDirectory)) await ChooseNeuralLibrary();
                    break;
                case "focus-game":
                    if (runningGame != null && !GameExit.Focus(runningGame))
                        SetStatus("游戏窗口暂时无法切换，可从任务栏切回游戏。", "neutral");
                    break;
                case "logs":
                    OpenFolder(stateDirectory);
                    break;
                case "storage":
                    await UpdateStorage(false);
                    break;
                case "clean-old-pipelines":
                    await UpdateStorage(true);
                    break;
                case "release":
                    Process.Start(new ProcessStartInfo(LarpVersions.Releases) { UseShellExecute = true });
                    break;
                case "import":
                    if (!busy && (runtimeVersion == null || runtimeUpdate)) await ImportZip();
                    break;
                case "launch":
                    if (busy) break;
                    if (message.Value != null) SetPath(message.Value);
#if CHANNEL_RELEASE
                    if (pathError != null) break;
                    if (runtime == null) await Install(null, true);
                    else await Play();
#else
                    if (runtime == null) await Install(null);
                    else if (pathError == null) await Play();
#endif
                    break;
                case "exit":
                    if (!exitPending) await ExitGame();
                    break;
                case "answer-exit":
                    if (exitConfirmation != null && message.Checked.HasValue)
                        exitConfirmation.TrySetResult(message.Checked.Value);
                    break;
            }
        }

        private void SetSetting(string name, bool value)
        {
            switch (name)
            {
                case "intro":
                    if (preferences.PlayIntro == value) return;
                    preferences.PlayIntro = value;
                    break;
                case "overlay":
                    if (preferences.PerformanceOverlay == value) return;
                    preferences.PerformanceOverlay = value;
                    break;
                case "neural":
                    if (preferences.NeuralRendering == value || (value && !neuralReady)) return;
                    preferences.NeuralRendering = value;
                    SetIdleStatus();
                    break;
                default:
                    return;
            }
            SavePreferences();
        }

        private void UpdateKeyboardBindings(Action save)
        {
            try
            {
                if (save != null) save();
                keyboardBindings = KeyboardBindings.Read(stateDirectory);
                keyboardFeedback = save == null ? null : "已保存，下次启动游戏时生效。";
            }
            catch (IOException error) { keyboardFeedback = "读取或保存键位失败。" + error.Message; }
            catch (UnauthorizedAccessException error) { keyboardFeedback = "读取或保存键位失败。" + error.Message; }
            PublishState();
        }

        private void SavePreferences()
        {
            try
            {
                preferences.Save(stateDirectory);
                if (preferencesSaveError != null) SetIdleStatus();
                preferencesSaveError = null;
                savedPreferences = true;
            }
            catch (IOException error) { preferencesSaveError = error.Message; }
            catch (UnauthorizedAccessException error) { preferencesSaveError = error.Message; }
            PublishState();
        }

        private void SetPath(string directory)
        {
            var trimmed = directory.Trim();
            if (path == trimmed) return;
            path = trimmed;
            CheckPath();
            SetIdleStatus();
            if (pathError == null && preferences.GameDirectory != path)
            {
                preferences.GameDirectory = path;
                SavePreferences();
            }
            else PublishState();
        }

        private void ChooseGame()
        {
            using (var picker = new FolderBrowserDialog
            {
                Description = "请选择要运行的 Xbox 游戏目录",
                ShowNewFolderButton = false,
                SelectedPath = path
            })
                if (picker.ShowDialog(this) == DialogResult.OK) SetPath(picker.SelectedPath);
        }

        private async Task ImportZip()
        {
            var target = latestRuntime;
            using (var picker = new OpenFileDialog
            {
                Title = "选择 " + target.FileName,
                Filter = "Larp 完整压缩包 (*.zip)|*.zip",
                Multiselect = false
            })
                if (picker.ShowDialog(this) == DialogResult.OK) await Install(picker.FileName, target: target);
        }

        private async Task CheckUpdates(bool manual = false)
        {
            if (checkingUpdates || (!manual && checkedUpdates)) return;
            checkingUpdates = true;
            if (manual) updateCheckStatus = "正在检测更新…";
            PublishState();
            try
            {
                var larp = LarpVersions.TryGetLatest();
                var launcher = LauncherUpdates.TryGetLatest();
                await Task.WhenAll(larp, launcher);
                if (IsDisposed) return;
                if (larp.Result != null)
                    onlineRuntime = larp.Result.Number > LarpVersions.Catalog.Latest.Number ? larp.Result : null;
                if (launcher.Result != null)
                    launcherOffer = LauncherUpdates.NewerRelease(launcher.Result, LauncherUpdates.Current) == null ? null : launcher.Result;
                if (manual)
                {
                    dismissedLauncherUpdate = dismissedRuntimeUpdate = true;
                    var launcherStatus = launcher.Result == null ? "暂时无法检查启动器" :
                        launcherUpdate != null ? "启动器 " + launcherUpdate + " 可下载" : "启动器没有可用更新";
                    var larpStatus = larp.Result == null ? "暂时无法检查 Larp" :
                        runtimeUpdate ? "Larp " + latestRuntime.Tag + " 可更新" :
                        runtimeVersion == null ? "Larp " + latestRuntime.Tag + " 可安装" : "Larp 没有可用更新";
                    updateCheckStatus = launcherStatus + " · " + larpStatus;
                }
            }
            finally { checkingUpdates = false; checkedUpdates = true; }
            if (runtimeVersion == null && statusTone == "neutral") SetIdleStatus();
            PublishState();
        }

        private void RefreshState()
        {
            try
            {
                runtime = Launcher.FindRuntime(stateDirectory);
                runtimeVersion = Launcher.RuntimeVersion(runtime, stateDirectory);
                neuralReady = NeuralRendering.IsPresent(neuralRuntime);
                CheckPath();
                SetIdleStatus();
            }
            catch (Exception error)
            {
                pathError = error.Message;
                status = error.Message;
                statusTone = "error";
            }
        }

        private void CheckPath()
        {
            try { pathError = Launcher.GameIssue(path); }
            catch (Exception error) { pathError = error.Message; }
        }

        private void SetIdleStatus()
        {
            if (busy) return;
            status = pathError ?? (runtimeVersion == null ? "首次使用需安装 Larp " + latestRuntime.Tag + "。" :
                "Larp " + runtimeVersion.Tag + " 已就绪");
            if (pathError == null && runtime != null && preferences.NeuralRendering) status += " · DLSS 5 实验模式";
            statusTone = pathError != null ? "error" : runtime == null ? "neutral" : "ready";
        }

        private void SetStatus(string message, string tone)
        {
            status = message;
            statusTone = tone;
            PublishState();
        }

        private async Task UpdateLauncher()
        {
            if (busy || storageBusy || launcherOffer == null) return;
            dismissedLauncherUpdate = true;
            if (GameIsRunning())
            {
                SetStatus("请退出游戏后再更新启动器。", "error");
                return;
            }

            var offer = launcherOffer;
            var installed = await RunInstallation("launcher", "正在准备启动器更新…", "启动器",
                "校验完成，正在重启启动器…", async (progress, cancellation) =>
                {
                    var download = await LauncherUpdates.GetDownload(offer, cancellation);
                    var path = await ComponentDownloads.Get(stateDirectory, download, progress, cancellation);
                    cancellation.ThrowIfCancellationRequested();
                    LauncherSelfUpdate.Queue(Application.ExecutablePath, path, download);
                });
            if (installed) Close();
        }

        private async Task Install(string zip, bool launch = false, LarpVersion target = null)
        {
            if (GameIsRunning())
            {
                SetStatus("退出游戏后即可安装 Larp 组件。", "error");
                return;
            }
            target = target ?? latestRuntime;
            var installed = await RunInstallation(zip != null ? "import" : launch ? "launch" : "larp",
                "正在准备 Larp 运行组件…", "Larp", "Larp " + target.Tag + " 已就绪。",
                (progress, cancellation) => Task.Run(() => Launcher.InstallRuntime(zip, stateDirectory, progress, cancellation, target)));
            if (installed && launch && runtime != null && pathError == null) await Play();
        }

        private async Task<bool> RunInstallation(string job, string message, string component, string success,
            Func<IProgress<ComponentProgress>, CancellationToken, Task> work)
        {
            using (var cancellation = new CancellationTokenSource())
            {
                busy = true;
                installationJob = job;
                installationState = "running";
                installationCancellation = cancellation;
                installationProgress = new ComponentProgress(message);
                SetStatus(message, "working");
                var progress = new Progress<ComponentProgress>(value =>
                {
                    if (installationCancellation != cancellation || cancellation.IsCancellationRequested) return;
                    installationProgress = value;
                    SetStatus(value.Message, "working");
                });
                string result;
                var tone = "neutral";
                try
                {
                    await work(progress, cancellation.Token);
                    installationState = "success";
                    result = success;
                }
                catch (Exception error)
                {
                    if (error is OperationCanceledException && cancellation.IsCancellationRequested)
                    {
                        installationState = "cancelled";
                        result = component + " 安装已取消。";
                    }
                    else
                    {
                        installationState = "failed";
                        tone = "error";
                        result = component + " 安装未完成。" + error.Message;
                    }
                }
                finally
                {
                    installationCancellation = null;
                    busy = false;
                    RefreshState();
                }
                installationProgress = new ComponentProgress(result);
                SetStatus(result, tone);
                return installationState == "success" && !cancellation.IsCancellationRequested;
            }
        }

        private async Task UpdateStorage(bool clean)
        {
            if (storageBusy || (clean && (busy || storage == null || storage.OldPipelines.Length == 0))) return;
            if (clean && GameIsRunning())
            {
                storageError = true;
                storageMessage = "请退出游戏后再清理旧驱动缓存。";
                PublishState();
                return;
            }
            storageBusy = true;
            storageError = false;
            storageMessage = null;
            if (clean) busy = true;
            PublishState();
            try
            {
                if (clean)
                {
                    var approved = storage.OldPipelines;
                    storage = null;
                    try
                    {
                        var removed = await Task.Run(() => PortableStorage.CleanOldPipelines(stateDirectory, approved));
                        storageMessage = removed == 0 ? "没有需要清理的旧驱动缓存。" : "已清理 " + removed + " 个旧驱动缓存目录。";
                    }
                    catch (Exception error)
                    {
                        storageError = true;
                        storageMessage = "旧驱动缓存未能全部清理。" + error.Message;
                    }
                }
                storage = await Task.Run(() => PortableStorage.Measure(stateDirectory));
            }
            catch (Exception error)
            {
                storage = null;
                storageError = true;
                storageMessage = "读取目录占用失败。" + error.Message;
            }
            finally
            {
                storageBusy = false;
                if (clean) busy = false;
                PublishState();
            }
        }

        private static void OpenFolder(string directory)
        {
            Directory.CreateDirectory(directory);
            Process.Start("explorer.exe", "\"" + directory + "\"");
        }

        private void ReloadBackups()
        {
            try { backups = SaveBackups.ArchivesIn(backupsDirectory); }
            catch (IOException error) { backupStatus = error.Message; }
            catch (UnauthorizedAccessException error) { backupStatus = error.Message; }
        }

        private async Task RestoreBackup(string archiveName)
        {
            if (GameIsRunning())
            {
                backupStatus = "请退出游戏后再恢复存档。";
                PublishState();
                return;
            }
            busy = true;
            backupStatus = "正在恢复所选备份…";
            PublishState();
            try
            {
                await Task.Run(() => SaveBackups.Restore(saves, backupsDirectory, archiveName));
                backupStatus = "存档已恢复，下次启动游戏可读取。";
            }
            catch (Exception error) { backupStatus = "恢复失败。" + error.Message; }
            finally { busy = false; ReloadBackups(); PublishState(); }
        }

        private async Task ChooseNeural()
        {
            string selected;
            using (var picker = new FolderBrowserDialog
            {
                Description = "请选择你已有的 LarpRuntime-DLSS5 文件夹",
                SelectedPath = neuralRuntime, ShowNewFolderButton = false
            })
            {
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                selected = picker.SelectedPath;
            }
            busy = true;
            SetStatus("正在校验 DLSS 5 实验组件…", "working");
            string errorMessage = null;
            try
            {
                await Task.Run(() => NeuralRendering.Verify(selected));
                preferences.NeuralDirectory = selected;
            }
            catch (Exception error) { errorMessage = error.Message; }
            finally { busy = false; RefreshState(); }
            if (errorMessage != null) SetStatus(errorMessage, "error");
            else SavePreferences();
        }

        private async Task DownloadNeural()
        {
            if (GameIsRunning())
            {
                SetStatus("退出游戏后即可安装 DLSS 5 实验组件。", "error");
                return;
            }
            await RunInstallation("neural", "正在检查 DLSS 5 实验组件…", "DLSS 5",
                "DLSS 5 实验组件已就绪，可在设置中开启。", async (progress, cancellation) =>
            {
                var installedByLauncher = NeuralRendering.InstalledRunner(stateDirectory);
                var selected = neuralRuntime;
                var installed = await Task.Run(async () =>
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (NeuralRendering.IsVerified(selected)) return selected;
                    if (NeuralRendering.IsVerified(installedByLauncher)) return installedByLauncher;
                    return await NeuralRendering.InstallOnline(stateDirectory, selected, progress, cancellation).ConfigureAwait(false);
                });
                if (installed.Equals(installedByLauncher, StringComparison.OrdinalIgnoreCase))
                {
                    preferences.NeuralDirectory = "";
                    SavePreferences();
                }
            });
        }

        private async Task ChooseNeuralLibrary()
        {
            string library;
            using (var picker = new OpenFileDialog
            {
                Title = "选择你已有的兼容 NVIDIA DLSS NR 运行库",
                Filter = "NVIDIA DLSS NR (nvngx_dlssnr.dll)|nvngx_dlssnr.dll",
                FileName = "nvngx_dlssnr.dll", Multiselect = false, CheckFileExists = true
            })
            {
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                library = picker.FileName;
            }
            if (GameIsRunning())
            {
                SetStatus("退出游戏后即可安装 DLSS 5 实验组件。", "error");
                return;
            }
            await RunInstallation("neural-import", "正在校验 NVIDIA 运行库并组装 DLSS 5 实验组件…", "DLSS 5",
                "DLSS 5 实验组件已就绪，可在设置中开启。", async (progress, cancellation) =>
                {
                    await Task.Run(() => NeuralRendering.ImportLibrary(stateDirectory, library, progress, cancellation));
                    preferences.NeuralDirectory = "";
                    SavePreferences();
                });
        }

        private static bool GameIsRunning()
        {
            var existing = Process.GetProcessesByName("larp");
            foreach (var process in existing) process.Dispose();
            return existing.Length > 0;
        }

        private async Task Play()
        {
            var game = path;
            var neural = preferences.NeuralRendering;
            var selectedRuntime = neural ? neuralRuntime : runtime;
            var video = preferences.Video(maxFrames);
            var keyboard = preferences.KeyboardMode;
            var overlay = preferences.PerformanceOverlay;
            var intro = preferences.PlayIntro;
            busy = true;
            forcedExit = false;
            SetStatus(neural ? "正在校验 DLSS 5 实验组件…" : "正在启动 Larp。首次启动时请等待着色器编译完成。", "working");
            string result;
            var tone = "neutral";
            try
            {
                if (neural && !NeuralRendering.IsPresent(selectedRuntime))
                    throw new InvalidOperationException("DLSS 5 实验组件不完整。请在「设置 → 运行组件」重新检查并修复。");
                if (Launcher.GameIssue(game) != null || Launcher.RuntimeVersion(selectedRuntime, stateDirectory) == null)
                    throw new InvalidOperationException("游戏或 Larp 文件已变化，请重新检查目录。");
                if (neural) await Task.Run(() => NeuralRendering.Prepare(selectedRuntime, stateDirectory));
                if (GameIsRunning()) throw new InvalidOperationException("已有 Larp 正在运行，请先从该游戏退出。");

                var logs = Path.Combine(stateDirectory, "logs");
                var data = Path.Combine(stateDirectory, "data");
                Directory.CreateDirectory(logs);
                Directory.CreateDirectory(data);
                Directory.CreateDirectory(Path.Combine(stateDirectory, "cache"));
                var startTime = DateTime.Now;
                var log = Path.Combine(logs, startTime.ToString("yyyyMMdd-HHmmss-fff") + ".log");
                if (keyboard) KeyboardBindings.Ensure(stateDirectory);
                var startInfo = Launcher.BuildLaunch(selectedRuntime, game, video, keyboard, overlay, intro, neural, stateDirectory, preferences.DlssModel);
                int exit;
                using (var process = new Process { StartInfo = startInfo })
                {
                    try
                    {
                        gameCompletion = Launcher.RunLogged(process, log);
                        runningGame = process;
                        if (!gameCompletion.IsCompleted)
                            SetStatus(neural ? "游戏正在运行 · DLSS 5 实验模式 · 游戏内按 Home 调整" : "游戏正在运行。", "working");
                        var handoff = FocusOnLaunch(process, gameCompletion);
                        exit = await gameCompletion;
                        await handoff;
                    }
                    finally
                    {
                        runningGame = null;
                        gameCompletion = null;
                        if (exitConfirmation != null) exitConfirmation.TrySetResult(false);
                    }
                }

                result = forcedExit ? "游戏进程已强制结束。" : exit == 0 ? "游戏已退出。" : "Larp 已退出（0x" + exit.ToString("X8") + "）。";
                if (neural)
                {
                    var reshapeLog = Path.Combine(selectedRuntime, "bin", "ReShade.log");
                    try
                    {
                        if (File.Exists(reshapeLog) && File.GetLastWriteTimeUtc(reshapeLog) >= startTime.ToUniversalTime())
                            File.Copy(reshapeLog, Path.ChangeExtension(log, "reshade.log"));
                    }
                    catch (IOException) { result += "本次 ReShade 日志未能归档。"; }
                    catch (UnauthorizedAccessException) { result += "本次 ReShade 日志未能归档。"; }
                }
                if (exit == 0 && !forcedExit)
                {
                    SetStatus("游戏已退出，正在检查存档备份…", "working");
                    try
                    {
                        result += await Task.Run(() => SaveBackups.Create(saves, backupsDirectory, preferences.BackupLimit));
                        ReloadBackups();
                    }
                    catch (Exception ex) { result += "存档备份未完成。" + ex.Message; tone = "error"; }
                }
                else { result += "本次记录可在「设置」的「打开数据目录」中查看。"; tone = "error"; }
            }
            catch (Exception ex) { result = "启动未完成。" + ex.Message; tone = "error"; }
            finally { busy = false; RefreshState(); }
            SetStatus(result, tone);
        }

        private async Task FocusOnLaunch(Process game, Task completion)
        {
            while (!completion.IsCompleted && GameExit.GetForegroundWindow() == Handle)
            {
                if (GameExit.Focus(game)) return;
                await Task.WhenAny(completion, Task.Delay(250));
            }
        }

        private async Task ExitGame()
        {
            var game = runningGame;
            var completion = gameCompletion;
            if (game == null || completion.IsCompleted) return;
            exitPending = true;
            try
            {
                SetStatus("正在请求游戏正常退出…", "working");
                GameExit.Request(game);
                await Task.WhenAny(completion, Task.Delay(TimeSpan.FromSeconds(5)));
                if (runningGame != game || game.HasExited) return;

                exitConfirmation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                PublishState();
                var force = await exitConfirmation.Task;
                if (runningGame != game || game.HasExited) return;
                if (force)
                {
                    game.Kill();
                    forcedExit = true;
                    SetStatus("正在结束游戏进程…", "working");
                }
                else SetStatus("游戏仍在运行。", "working");
            }
            catch (Exception error)
            {
                if (runningGame == game) SetStatus("退出游戏时出错。" + error.Message, "error");
            }
            finally
            {
                exitConfirmation = null;
                exitPending = false;
                PublishState();
            }
        }
    }
}
