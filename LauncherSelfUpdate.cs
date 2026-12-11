using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Gta6LaptopLauncher
{
    internal sealed class LauncherUpdateHandoff
    {
        public int ParentId { get; set; }
        public string TargetName { get; set; }
        public long Length { get; set; }
        public string Sha256 { get; set; }
    }

    internal static class LauncherSelfUpdate
    {
        internal const string ApplyArgument = "--apply-launcher-update";
        internal const string ReadyArgument = "--launcher-update-ready";
        private const string Prefix = ".launcher-update-";
        private const string Helper = "apply.exe";
        private const string Payload = "next.exe";
        private const string Previous = "previous.exe";
        private const string Handoff = "update.json";

        internal static void Queue(string target, string downloaded, ComponentArchive download)
        {
            var directory = Path.GetDirectoryName(target);
            var folder = Path.Combine(directory, Prefix + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                File.Copy(target, Path.Combine(folder, Helper));
                File.Copy(downloaded, Path.Combine(folder, Payload));
                using (var current = Process.GetCurrentProcess())
                {
                    var handoff = new LauncherUpdateHandoff
                    {
                        ParentId = current.Id, TargetName = Path.GetFileName(target), Length = download.Length, Sha256 = download.Sha256
                    };
                    File.WriteAllText(Path.Combine(folder, Handoff), new JavaScriptSerializer().Serialize(handoff));
                }
                using (Start(Path.Combine(folder, Helper), ApplyArgument, directory)) { }
            }
            catch
            {
                Clean(folder);
                throw;
            }
        }

        internal static void Apply()
        {
            var directory = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            Guid id;
            if (directory.Parent == null || !directory.Name.StartsWith(Prefix, StringComparison.Ordinal) ||
                !Guid.TryParseExact(directory.Name.Substring(Prefix.Length), "N", out id)) return;
            var folder = directory.FullName;
            var launcherDirectory = directory.Parent.FullName;
            var previous = Path.Combine(folder, Previous);
            string target = null;
            var parentExited = false;
            var replaced = false;
            Process updated = null;
            try
            {
                var update = new JavaScriptSerializer { MaxJsonLength = 4096 }.Deserialize<LauncherUpdateHandoff>(
                    File.ReadAllText(Path.Combine(folder, Handoff)));
                if (update == null || update.ParentId <= 0 || update.Length <= 0 || !LarpVersions.IsSha256(update.Sha256) ||
                    String.IsNullOrEmpty(update.TargetName) || Path.GetFileName(update.TargetName) != update.TargetName ||
                    !update.TargetName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("更新交接信息无效。");

                target = Path.Combine(launcherDirectory, update.TargetName);
                WaitForParent(update.ParentId, target);
                parentExited = true;
                var helperHash = Launcher.Sha256(Path.Combine(folder, Helper));
                if (!String.Equals(Launcher.Sha256(target), helperHash, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("启动器文件已发生变化，请重新检测更新。");

                var payload = Path.Combine(folder, Payload);
                if (new FileInfo(payload).Length != update.Length ||
                    !String.Equals(Launcher.Sha256(payload), update.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("新版启动器未通过完整性校验。");

                using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, EventName(id)))
                {
                    File.Replace(payload, target, previous);
                    replaced = true;
                    updated = Start(target, ReadyArgument + " " + id.ToString("N"), launcherDirectory);
                    var watch = Stopwatch.StartNew();
                    while (!ready.WaitOne(250))
                    {
                        if (updated.HasExited) throw new IOException("新版启动器在界面就绪前退出。");
                        if (watch.Elapsed >= TimeSpan.FromSeconds(60)) return;
                    }
                }
            }
            catch (Exception error)
            {
                var message = "未能完成启动器更新。\r\n" + error.Message;
                if (parentExited && (updated == null || updated.HasExited))
                {
                    try
                    {
                        if (replaced) File.Replace(previous, target, null);
                        using (Start(target, "", launcherDirectory)) { }
                        message += "\r\n已重新打开原来的启动器。";
                    }
                    catch (Exception recovery)
                    {
                        message += "\r\n无法重新打开原来的启动器。" + recovery.Message;
                        if (File.Exists(previous)) message += "\r\n旧版备份位于 " + previous;
                    }
                }
                MessageBox.Show(message, "Xbox 兼容层启动器", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { if (updated != null) updated.Dispose(); }
        }

        internal static void NotifyReady(string token)
        {
            Guid id;
            if (!Guid.TryParseExact(token, "N", out id)) return;
            EventWaitHandle ready;
            if (!EventWaitHandle.TryOpenExisting(EventName(id), out ready)) return;
            using (ready) ready.Set();
            var folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Prefix + id.ToString("N"));
            Task.Run(() =>
            {
                for (var attempt = 0; attempt < 20 && Directory.Exists(folder); attempt++)
                {
                    Clean(folder);
                    if (Directory.Exists(folder)) Thread.Sleep(250);
                }
            });
        }

        private static void WaitForParent(int id, string target)
        {
            Process process;
            try { process = Process.GetProcessById(id); }
            catch (ArgumentException) { return; }
            using (process)
            {
                try
                {
                    if (!String.Equals(process.MainModule.FileName, target, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("启动器更新交接进程不匹配。");
                }
                catch (InvalidOperationException) { if (!process.HasExited) throw; }
                catch (Win32Exception) { if (!process.HasExited) throw; }
                if (!process.WaitForExit(30000)) throw new IOException("等待原启动器退出超时。");
            }
        }

        private static Process Start(string path, string args, string directory)
        {
            return Process.Start(new ProcessStartInfo(path, args) { WorkingDirectory = directory, UseShellExecute = false });
        }

        private static string EventName(Guid id)
        {
            return @"Local\XboxLauncherUpdate-" + id.ToString("N");
        }

        private static void Clean(string folder)
        {
            try
            {
                // A running helper still owns the handoff. Leave it intact until the helper exits.
                File.Delete(Path.Combine(folder, Helper));
                File.Delete(Path.Combine(folder, Previous));
                File.Delete(Path.Combine(folder, Payload));
                File.Delete(Path.Combine(folder, Handoff));
                Directory.Delete(folder);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
