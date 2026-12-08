using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Gta6LaptopLauncher
{
    internal static class StreamlineRuntime
    {
        private static readonly ComponentArchive Archive = new ComponentArchive(
            "NVIDIA Streamline 2.14.16",
            "https://github.com/NVIDIA-RTX/Streamline/releases/download/v2.14.16/streamline-sdk-v2.14.16.zip",
            "32041E51DB0CAB709A271B72A352281B690C2ABBD669A827809401A5DD23956B", 276016170);

        private static readonly Dictionary<string, string> Modules = new Dictionary<string, string>
        {
            { "sl.interposer.dll", "B1D7395AEBD7B9722841D64DCF7433680020B6A8E421F851C16D5BA0C2182EDF" },
            { "sl.common.dll", "38EEA3B4209AFC455636EA372B5933D65FCC13BECEC6C84D101DCFC4D8648F75" },
            { "sl.dlss_g.dll", "3ED9538DF724993BEA8A050195A6A78B9C8C8A566D5B05ADE477AAB3C390E90F" },
            { "sl.reflex.dll", "443577E869352436FF7EC8F4D9C90418D3E95368436CE219261E0F4F07A38122" },
            { "sl.pcl.dll", "5698C38E722318681F215C9FE68E45B9BEDD51378ACC699D8EEE26E961E57770" },
            { "nvngx_dlssg.dll", "8D59D49B36410DD6B62FEF2503A5871D347415BD85D943FA0848563A95DD50C7" }
        };
        private static readonly Dictionary<string, string> Licenses = new Dictionary<string, string>
        {
            { "license.txt", "NVIDIA-Streamline-license.txt" },
            { "3rd-party-licenses.md", "NVIDIA-Streamline-third-party-licenses.md" },
            { "bin/x64/nvngx_dlss.license.txt", "NVIDIA-NGX-license.txt" },
            { "bin/x64/reflex.license.txt", "NVIDIA-Reflex-license.txt" }
        };

        internal static string Find(string runtime)
        {
            if (String.IsNullOrEmpty(runtime)) return null;
            var folder = Path.Combine(runtime, "bin", "streamline");
            return Modules.Keys.Select(name => new FileInfo(Path.Combine(folder, name)))
                .All(file => file.Exists && file.Length > 0) ? folder : null;
        }

        internal static void Verify(string runtime)
        {
            VerifyModules(Path.Combine(runtime, "bin", "streamline"));
        }

        private static void VerifyModules(string folder)
        {
            foreach (var module in Modules)
            {
                var path = Path.Combine(folder, module.Key);
                if (!File.Exists(path) || Launcher.Sha256(path) != module.Value)
                    throw new InvalidDataException("Streamline 帧生成组件缺失或校验失败。" + module.Key);
            }
        }

        private static bool CanReuse(string folder)
        {
            if (folder == null) return false;
            try { VerifyModules(folder); return true; }
            catch (InvalidDataException) { return false; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        internal static async Task Install(string state, string runtime, string baseRuntime,
            IProgress<ComponentProgress> progress, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (CanReuse(Find(runtime))) return;

            var existing = Find(baseRuntime);
            var archive = CanReuse(existing) ? null :
                await ComponentDownloads.Get(state, Archive, progress, cancellation).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            ComponentDownloads.Report(progress, "正在校验并安装 NVIDIA Streamline 帧生成组件…");

            var target = Path.Combine(runtime, "bin", "streamline");
            var stage = Directory.CreateDirectory(target + ".install-" + Guid.NewGuid().ToString("N")).FullName;
            try
            {
                if (archive == null)
                {
                    foreach (var name in Modules.Keys.Concat(Licenses.Values))
                    {
                        var source = Path.Combine(existing, name);
                        if (File.Exists(source)) File.Copy(source, Path.Combine(stage, name));
                    }
                }
                else
                {
                    using (var zip = ZipFile.OpenRead(archive))
                    {
                        foreach (var name in Modules.Keys)
                            LauncherData.Extract(zip, "bin/x64/" + name, Path.Combine(stage, name));
                        foreach (var license in Licenses)
                            LauncherData.Extract(zip, license.Key, Path.Combine(stage, license.Value));
                    }
                }
                VerifyModules(stage);
                cancellation.ThrowIfCancellationRequested();
                LauncherData.PublishDirectory(stage, target);
                if (archive != null) ComponentDownloads.Discard(archive);
            }
            finally { LauncherData.CleanStage(stage); }
        }
    }
}
