using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Gta6LaptopLauncher
{
    internal static class NeuralRendering
    {
        internal static readonly string PortableRunner = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "LarpRuntime-DLSS5");
        private const string UpliftUrl = "https://github.com/ghostinthecamera/GITC-Uplift/releases/download/v2.1.0/GITC-Uplift-2.1.0.zip";
        private const string ReShadeUrl = "https://reshade.me/downloads/ReShade_Setup_6.8.0_Addon.exe";
        private const string CommunityRuntimeUrl = "https://github.com/RankFTW/rhi-repo/releases/download/dlssnr-310.9.16/nvngx_dlssnr_310.9.16.zip";
        private const string UpliftSha = "F10F4A6D5F6C1B41B19971172D5B69D26CAD5AD70AFA1E2C2D433097672D73E9";
        private const string ReShadeSha = "AFE4C8F13048306307983B8B3D41D5BF00A86820440B0E57DEA10950E1176445";
        private const string CommunityRuntimeSha = "DBEB1F2790B5C621887DB99B1A56AC8BD5CB35207E8C074CBB806710F7460CAB";
        private static readonly ComponentArchive Uplift = new ComponentArchive("Uplift 2.1.0", UpliftUrl, UpliftSha, 4020953);
        private static readonly ComponentArchive ReShade = new ComponentArchive("ReShade 6.8.0", ReShadeUrl, ReShadeSha, 4318424);
        private static readonly ComponentArchive CommunityRuntime = new ComponentArchive(
            "DLSS NR 310.9.16.0", CommunityRuntimeUrl, CommunityRuntimeSha, 192378839);
        private const string NvidiaLibrary = @"GITC-Uplift\nvngx_dlssnr.dll";
        // The archive starts at this byte in the hash-pinned ReShade 6.8.0 add-on setup.
        private const int ReShadeZipOffset = 153088;

        private static readonly Dictionary<string, string> RequiredFiles = new Dictionary<string, string>
        {
            { "dxgi.dll", "0CEE63F9C9F13F3AC909C5B4903F4DBB4B719A7AB3B4F13B0DEAF83C814B94F7" },
            { "gitc-uplift.addon64", "C8E0DC29ACF9165E47F4E94A7BDB2EF8EDE78BAB11A11D8B0DED2E81C29507EB" },
            { "gitc-uplift-helper64.exe", "95709062C8D34477C66C54018117D79291E2629FFFDB6482A094A4BAF14F1847" },
            { NvidiaLibrary, "CDFA6C1EC784867182164C7836F324F087B5C9F374D0C9FE46F54999FEABF3ED" },
            { @"reshade-shaders\Shaders\Uplift.fx", "488512E79AB257B67499BBA4351815CCF92F3EEF257A39A67CDDC9A43C8C7E43" },
            { @"reshade-shaders\Shaders\UpliftMask.fx", "98C3BFB871D67A6D1EC3A492305B21B45EF46A1667B87060DE1823E36BC0C2D2" }
        };

        private static string Addons(string state) { return Path.Combine(state, "DLSS5", "addons-2.1.0"); }

        internal static string InstalledRunner(string state) { return Path.Combine(state, "DLSS5", "LarpRuntime-DLSS5"); }

        internal static bool AddonsPresent(string state)
        {
            var cache = Addons(state);
            return RequiredFiles.Keys.Where(name => name != NvidiaLibrary).All(name => File.Exists(Path.Combine(cache, name)));
        }

        private static async Task DownloadAddons(string state, IProgress<ComponentProgress> progress, CancellationToken cancellation)
        {
            var cache = Addons(state);
            ComponentDownloads.Report(progress, "正在检查 Uplift 和 ReShade 组件…");
            if (AddonsPresent(state) && RequiredFiles.Where(file => file.Key != NvidiaLibrary)
                .All(file => Launcher.Sha256(Path.Combine(cache, file.Key)) == file.Value)) return;

            var uplift = await ComponentDownloads.Get(state, Uplift, progress, cancellation).ConfigureAwait(false);
            var reshade = await ComponentDownloads.Get(state, ReShade, progress, cancellation).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            ComponentDownloads.Report(progress, "正在解包并校验 Uplift 和 ReShade…");
            var parent = Path.GetDirectoryName(cache);
            var stage = Path.Combine(parent, "download-" + Guid.NewGuid().ToString("N"));
            var payload = Directory.CreateDirectory(Path.Combine(stage, "payload")).FullName;
            try
            {
                var setup = File.ReadAllBytes(reshade);
                using (var zip = new ZipArchive(new MemoryStream(setup, ReShadeZipOffset, setup.Length - ReShadeZipOffset, false)))
                    Extract(zip, "ReShade64.dll", Path.Combine(payload, "dxgi.dll"));
                using (var zip = ZipFile.OpenRead(uplift))
                {
                    Extract(zip, "Addons/gitc-uplift.addon64", Path.Combine(payload, "gitc-uplift.addon64"));
                    Extract(zip, "Addons/gitc-uplift-helper64.exe", Path.Combine(payload, "gitc-uplift-helper64.exe"));
                    Extract(zip, "Shaders/Uplift.fx", Path.Combine(payload, @"reshade-shaders\Shaders\Uplift.fx"));
                    Extract(zip, "Shaders/UpliftMask.fx", Path.Combine(payload, @"reshade-shaders\Shaders\UpliftMask.fx"));
                    Extract(zip, "LICENSE", Path.Combine(payload, @"GITC-Uplift\LICENSE"));
                    Extract(zip, "THIRD_PARTY_NOTICES.md", Path.Combine(payload, @"GITC-Uplift\THIRD_PARTY_NOTICES.md"));
                }
                VerifyFiles(payload, false);
                cancellation.ThrowIfCancellationRequested();
                PublishDirectory(payload, cache);
                ComponentDownloads.Discard(uplift);
                ComponentDownloads.Discard(reshade);
            }
            finally { CleanStage(stage); }
        }

        internal static async Task<string> InstallOnline(string state, string baseRuntime,
            IProgress<ComponentProgress> progress, CancellationToken cancellation)
        {
            await DownloadAddons(state, progress, cancellation).ConfigureAwait(false);
            var archive = await ComponentDownloads.Get(state, CommunityRuntime, progress, cancellation).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            var stage = Directory.CreateDirectory(Path.Combine(state, "DLSS5", "download-" + Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                ComponentDownloads.Report(progress, "正在解包 DLSS NR 运行库…");
                var library = Path.Combine(stage, "nvngx_dlssnr.dll");
                using (var zip = ZipFile.OpenRead(archive))
                    Extract(zip, "nvngx_dlssnr.dll", library);
                ComponentDownloads.Report(progress, "正在校验并安装 DLSS 5 实验组件…");
                var installed = InstallWithLibrary(state, baseRuntime, library, cancellation);
                ComponentDownloads.Discard(archive);
                return installed;
            }
            finally { CleanStage(stage); }
        }

        internal static string InstallWithLibrary(string state, string baseRuntime, string library,
            CancellationToken cancellation = default(CancellationToken))
        {
            cancellation.ThrowIfCancellationRequested();
            if (Launcher.Sha256(library) != RequiredFiles[NvidiaLibrary])
                throw new InvalidDataException("此 NVIDIA 运行库与当前支持的实验版本不匹配。");
            if (Launcher.RuntimeVersion(baseRuntime) != LarpVersions.Catalog.ExperimentBase)
                throw new InvalidDataException("请先下载 Larp 运行组件。");

            var addons = Addons(state);
            VerifyFiles(addons, false);
            var parent = Path.GetDirectoryName(addons);
            var destination = InstalledRunner(state);
            var stage = Path.Combine(parent, "install-" + Guid.NewGuid().ToString("N"));
            var payload = Directory.CreateDirectory(Path.Combine(stage, "runtime", "bin")).Parent.FullName;
            var bin = Path.Combine(payload, "bin");
            try
            {
                var stock = Path.Combine(baseRuntime, "bin");
                foreach (var name in new[] { "larp.exe", "msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll" })
                {
                    var file = Path.Combine(stock, name);
                    if (File.Exists(file)) File.Copy(file, Path.Combine(bin, name));
                }
                foreach (var name in new[] { "D3D12", "dlss", "fsr", "shader-replace", "streamline" })
                {
                    cancellation.ThrowIfCancellationRequested();
                    var directory = Path.Combine(stock, name);
                    if (Directory.Exists(directory)) LauncherData.CopyDirectory(directory, Path.Combine(bin, name));
                }
                foreach (var name in RequiredFiles.Keys.Where(name => name != NvidiaLibrary)
                    .Concat(new[] { @"GITC-Uplift\LICENSE", @"GITC-Uplift\THIRD_PARTY_NOTICES.md" }))
                {
                    var target = Path.Combine(bin, name);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    File.Copy(Path.Combine(addons, name), target);
                }
                File.Copy(library, Path.Combine(bin, NvidiaLibrary));
                var previous = Path.Combine(destination, "bin");
                foreach (var name in new[] { "ReShade.ini", "Uplift.ini" })
                    if (File.Exists(Path.Combine(previous, name))) File.Copy(Path.Combine(previous, name), Path.Combine(bin, name));
                Verify(payload);
                cancellation.ThrowIfCancellationRequested();
                PublishDirectory(payload, destination);
                return destination;
            }
            finally { CleanStage(stage); }
        }

        private static void Extract(ZipArchive zip, string name, string output)
        {
            var entry = zip.GetEntry(name);
            if (entry == null) throw new InvalidDataException("插件包缺少文件。" + name);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            entry.ExtractToFile(output);
        }

        private static void PublishDirectory(string source, string destination)
        {
            var previous = destination + ".previous-" + Guid.NewGuid().ToString("N");
            var hadPrevious = Directory.Exists(destination);
            if (hadPrevious) Directory.Move(destination, previous);
            try { Directory.Move(source, destination); }
            catch
            {
                if (hadPrevious && !Directory.Exists(destination)) Directory.Move(previous, destination);
                throw;
            }
            if (hadPrevious) CleanStage(previous);
        }

        private static void CleanStage(string path)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        internal static bool IsPresent(string runtime)
        {
            var bin = Path.Combine(runtime, "bin");
            return File.Exists(Path.Combine(bin, "larp.exe")) && RequiredFiles.Keys.All(name => File.Exists(Path.Combine(bin, name)));
        }

        internal static bool IsVerified(string runtime)
        {
            if (!IsPresent(runtime)) return false;
            try { Verify(runtime); return true; }
            catch (InvalidDataException) { return false; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        internal static void Prepare(string runtime, string state)
        {
            Verify(runtime);
            var bin = Path.Combine(runtime, "bin");
            var cache = Path.Combine(state, "DLSS5", "ReShadeCache");
            Directory.CreateDirectory(cache);
            Directory.CreateDirectory(Path.Combine(state, "DLSS5", "Uplift"));
            Configure(bin, cache);
        }

        internal static void Verify(string runtime)
        {
            if (Launcher.RuntimeVersion(runtime) != LarpVersions.Catalog.ExperimentBase)
                throw new InvalidDataException("请选择完整的 LarpRuntime-DLSS5 文件夹。");
            VerifyFiles(Path.Combine(runtime, "bin"), true);
        }

        private static void VerifyFiles(string bin, bool requireNvidia)
        {
            foreach (var file in RequiredFiles)
            {
                if (!requireNvidia && file.Key == NvidiaLibrary) continue;
                var path = Path.Combine(bin, file.Key);
                if (!File.Exists(path) || Launcher.Sha256(path) != file.Value)
                    throw new InvalidDataException("DLSS 5 组件校验失败。" + Path.GetFileName(path));
            }
        }

        internal static void Configure(string bin, string cache)
        {
            var path = Path.Combine(bin, "ReShade.ini");
            var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string>
            {
                "[GENERAL]", @"EffectSearchPaths=.\reshade-shaders\Shaders", @"PresetPath=.\Uplift.ini",
                "", "[INPUT]", "KeyOverlay=36,0,0,0", "", "[OVERLAY]", "TutorialProgress=4",
                "", "[Uplift]", "ConfigVersion=3", "EnableKey=119", "Language=1", "Source=0", "PreUpscale=0",
                "ResolutionMode=3", "ResolutionAfterDlss=3", "ResolutionPresent=3", "PassCount=1"
            };
            SetValues(lines, "GENERAL", "IntermediateCachePath=" + cache);
            SetValues(lines, "Uplift", "Enabled=1", "StartEnabled=1");

            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllLines(temporary, lines, new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally
            {
                try { File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }

            var preset = Path.Combine(bin, "Uplift.ini");
            if (!File.Exists(preset)) File.WriteAllLines(preset, new[] { "Techniques=", "TechniqueSorting=" });
        }

        private static void SetValues(List<string> lines, string section, params string[] values)
        {
            var header = lines.FindIndex(line => line.Trim().Equals("[" + section + "]", StringComparison.OrdinalIgnoreCase));
            if (header < 0)
            {
                lines.Add("");
                lines.Add("[" + section + "]");
                lines.AddRange(values);
                return;
            }

            var end = lines.FindIndex(header + 1, line => line.TrimStart().StartsWith("[", StringComparison.Ordinal));
            if (end < 0) end = lines.Count;
            foreach (var value in values)
            {
                var key = value.Substring(0, value.IndexOf('='));
                var index = lines.FindIndex(header + 1, end - header - 1, line =>
                {
                    var split = line.IndexOf('=');
                    return split >= 0 && line.Substring(0, split).Trim().Equals(key, StringComparison.OrdinalIgnoreCase);
                });
                if (index >= 0) lines[index] = value;
                else { lines.Insert(end, value); end++; }
            }
        }
    }
}
