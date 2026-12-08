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
        private static string Bin(string runtime) { return Path.Combine(runtime, "bin"); }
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

        private static readonly Dictionary<string, string> BaseDlss = new Dictionary<string, string>
        {
            { @"dlss\nvngx_dlss.dll", "D00B5B0AB29C3CA101B70C3A5ECB3A01B7EF33766A3383A28A18623083E6123E" },
            { @"dlss\nvngx_dlssd.dll", "B49435AE346F227FEAFE7BBE937D88277EA0EE7323975EC06488F377FDB46CEE" },
            { @"dlss\nvngx_dlssg.dll", "8D59D49B36410DD6B62FEF2503A5871D347415BD85D943FA0848563A95DD50C7" }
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
                    LauncherData.Extract(zip, "ReShade64.dll", Path.Combine(payload, "dxgi.dll"));
                using (var zip = ZipFile.OpenRead(uplift))
                {
                    LauncherData.Extract(zip, "Addons/gitc-uplift.addon64", Path.Combine(payload, "gitc-uplift.addon64"));
                    LauncherData.Extract(zip, "Addons/gitc-uplift-helper64.exe", Path.Combine(payload, "gitc-uplift-helper64.exe"));
                    LauncherData.Extract(zip, "Shaders/Uplift.fx", Path.Combine(payload, @"reshade-shaders\Shaders\Uplift.fx"));
                    LauncherData.Extract(zip, "Shaders/UpliftMask.fx", Path.Combine(payload, @"reshade-shaders\Shaders\UpliftMask.fx"));
                    LauncherData.Extract(zip, "LICENSE", Path.Combine(payload, @"GITC-Uplift\LICENSE"));
                    LauncherData.Extract(zip, "THIRD_PARTY_NOTICES.md", Path.Combine(payload, @"GITC-Uplift\THIRD_PARTY_NOTICES.md"));
                }
                VerifyFiles(payload, RequiredFiles.Where(file => file.Key != NvidiaLibrary));
                cancellation.ThrowIfCancellationRequested();
                LauncherData.PublishDirectory(payload, cache);
                ComponentDownloads.Discard(uplift);
                ComponentDownloads.Discard(reshade);
            }
            finally { LauncherData.CleanStage(stage); }
        }

        internal static async Task<string> InstallOnline(string state, string previousRuntime,
            IProgress<ComponentProgress> progress, CancellationToken cancellation)
        {
            var destination = InstalledRunner(state);
            if (IsVerified(destination, false))
            {
                var stock = Launcher.FindRuntime(state, LarpVersions.Catalog.ExperimentBase);
                await StreamlineRuntime.Install(state, destination, stock, progress, cancellation).ConfigureAwait(false);
                return destination;
            }

            var baseRuntime = await EnsureBase(state, progress, cancellation).ConfigureAwait(false);
            await DownloadAddons(state, progress, cancellation).ConfigureAwait(false);
            foreach (var runtime in new[] { destination, previousRuntime }.Where(path => !String.IsNullOrEmpty(path)).Distinct())
            {
                var installedLibrary = Path.Combine(Bin(runtime), NvidiaLibrary);
                if (File.Exists(installedLibrary) && Launcher.Sha256(installedLibrary) == RequiredFiles[NvidiaLibrary])
                    return await InstallWithLibrary(state, baseRuntime, installedLibrary, progress, cancellation).ConfigureAwait(false);
            }

            var archive = await ComponentDownloads.Get(state, CommunityRuntime, progress, cancellation).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            var stage = Directory.CreateDirectory(Path.Combine(state, "DLSS5", "download-" + Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                ComponentDownloads.Report(progress, "正在解包 DLSS NR 运行库…");
                var library = Path.Combine(stage, "nvngx_dlssnr.dll");
                using (var zip = ZipFile.OpenRead(archive))
                    LauncherData.Extract(zip, "nvngx_dlssnr.dll", library);
                ComponentDownloads.Report(progress, "正在校验并安装 DLSS 5 实验组件…");
                var installed = await InstallWithLibrary(state, baseRuntime, library, progress, cancellation).ConfigureAwait(false);
                ComponentDownloads.Discard(archive);
                return installed;
            }
            finally { LauncherData.CleanStage(stage); }
        }

        internal static async Task<string> ImportLibrary(string state, string library,
            IProgress<ComponentProgress> progress, CancellationToken cancellation)
        {
            VerifyLibrary(library);
            var stock = await EnsureBase(state, progress, cancellation).ConfigureAwait(false);
            return await InstallWithLibrary(state, stock, library, progress, cancellation).ConfigureAwait(false);
        }

        private static async Task<string> EnsureBase(string state, IProgress<ComponentProgress> progress, CancellationToken cancellation)
        {
            var version = LarpVersions.Catalog.ExperimentBase;
            var stock = Launcher.FindRuntime(state, version);
            if (stock != null)
            {
                try
                {
                    VerifyFiles(Bin(stock), BaseDlss);
                    return stock;
                }
                catch (InvalidDataException)
                {
                    ComponentDownloads.Report(progress, "正在修复基础 DLSS 组件…");
                }
            }
            await Launcher.InstallRuntime(null, state, progress, cancellation, version).ConfigureAwait(false);
            return Path.Combine(state, version.FolderName);
        }

        private static async Task<string> InstallWithLibrary(string state, string baseRuntime, string library,
            IProgress<ComponentProgress> progress, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            VerifyLibrary(library);
            if (Launcher.RuntimeVersion(baseRuntime) != LarpVersions.Catalog.ExperimentBase)
                throw new InvalidDataException("请先下载 Larp 运行组件。");

            var addons = Addons(state);
            VerifyFiles(addons, RequiredFiles.Where(file => file.Key != NvidiaLibrary));
            VerifyFiles(Bin(baseRuntime), BaseDlss);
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
                foreach (var name in new[] { "D3D12", "dlss", "fsr", "shader-replace" })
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
                await StreamlineRuntime.Install(state, payload, baseRuntime, progress, cancellation).ConfigureAwait(false);
                Verify(payload);
                cancellation.ThrowIfCancellationRequested();
                LauncherData.PublishDirectory(payload, destination);
                return destination;
            }
            finally { LauncherData.CleanStage(stage); }
        }

        private static void VerifyLibrary(string library)
        {
            if (!File.Exists(library) || Launcher.Sha256(library) != RequiredFiles[NvidiaLibrary])
                throw new InvalidDataException("此 NVIDIA 运行库与当前支持的实验版本不匹配。");
        }

        internal static bool IsPresent(string runtime)
        {
            if (StreamlineRuntime.Find(runtime) == null) return false;
            var bin = Bin(runtime);
            return HasRunner(runtime) && RequiredFiles.Keys.Concat(BaseDlss.Keys).Select(name => new FileInfo(Path.Combine(bin, name)))
                    .All(file => file.Exists && file.Length > 0);
        }

        internal static bool HasRunner(string runtime)
        {
            return !String.IsNullOrEmpty(runtime) && File.Exists(Path.Combine(Bin(runtime), "larp.exe"));
        }

        internal static bool IsVerified(string runtime, bool requireStreamline = true)
        {
            try
            {
                if (requireStreamline) Verify(runtime);
                else VerifyCore(runtime);
                return true;
            }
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
            VerifyCore(runtime);
            StreamlineRuntime.Verify(runtime);
        }

        private static void VerifyCore(string runtime)
        {
            if (Launcher.RuntimeVersion(runtime) != LarpVersions.Catalog.ExperimentBase)
                throw new InvalidDataException("请选择完整的 LarpRuntime-DLSS5 文件夹。");
            VerifyFiles(Bin(runtime), RequiredFiles.Concat(BaseDlss));
        }

        private static void VerifyFiles(string bin, IEnumerable<KeyValuePair<string, string>> files)
        {
            foreach (var file in files)
            {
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
