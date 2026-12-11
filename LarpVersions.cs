using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Gta6LaptopLauncher
{
    internal sealed class LarpVersion
    {
        public string Tag { get; set; }
        public long Length { get; set; }
        public string ArchiveSha { get; set; }
        public string RunnerSha { get; set; }
        public string AssetName { get; set; }

        internal string FileName { get { return AssetName ?? "larp-" + Tag + "-windows-FULL.zip"; } }
        internal string FolderName { get { return "LarpRuntime-" + Tag; } }
        internal Version Number { get { return Version.Parse(Tag.Substring(1)); } }
        internal ComponentArchive Archive
        {
            get { return new ComponentArchive("Larp " + Tag, LarpVersions.Releases + "/download/" + Tag + "/" + FileName, ArchiveSha, Length); }
        }
    }

    internal sealed class LarpVersions
    {
        internal const string Repo = "larpcity/larp";
        internal const string Releases = "https://github.com/larpcity/larp/releases";
        private const string Manifest = "larp-release.json";
        internal static readonly LarpVersions Catalog = Load();
        public string Stable { get; set; }
        public string Experimental { get; set; }
        public LarpVersion[] Versions { get; set; }

        internal LarpVersion Latest { get { return Versions.Single(version => version.Tag == Stable); } }
        internal LarpVersion ExperimentBase { get { return Versions.Single(version => version.Tag == Experimental); } }

        internal static LarpVersion ParseLatest(GitHubRelease release)
        {
            if (release == null || release.draft || release.prerelease || !IsStableTag(release.tag_name) ||
                release.assets == null) return null;
            var asset = release.assets.FirstOrDefault(item => item != null && IsWindowsAsset(release.tag_name, item.name) &&
                item.state == "uploaded" && item.size > 0 && item.digest != null && item.digest.StartsWith("sha256:", StringComparison.Ordinal) &&
                IsSha256(item.digest.Substring(7)) && item.browser_download_url == Releases + "/download/" + release.tag_name + "/" + item.name);
            if (asset == null) return null;
            var version = new LarpVersion { Tag = release.tag_name, Length = asset.size, ArchiveSha = asset.digest.Substring(7),
                AssetName = asset.name };
            return version.Number > Catalog.Latest.Number ? version : null;
        }

        internal static bool IsStableTag(string tag)
        {
            Version parsed;
            return tag != null && Regex.IsMatch(tag, @"\Av(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\z") &&
                Version.TryParse(tag.Substring(1), out parsed);
        }

        private static bool IsWindowsAsset(string tag, string name)
        {
            return name == "larp-" + tag + "-windows-FULL.zip" || name == "larp-" + tag + "-windows-nvidia-FULL.zip";
        }

        private static bool IsSha256(string value)
        {
            return value != null && Regex.IsMatch(value, @"\A[0-9a-fA-F]{64}\z");
        }

        internal static LarpVersion ReadInstalled(string folder)
        {
            try
            {
                var path = Path.Combine(folder, Manifest);
                if (!File.Exists(path) || new FileInfo(path).Length > 4096) return null;
                var version = new JavaScriptSerializer().Deserialize<LarpVersion>(File.ReadAllText(path));
                return version != null && IsStableTag(version.Tag) && IsWindowsAsset(version.Tag, version.FileName) &&
                    version.Length > 0 && IsSha256(version.ArchiveSha) && IsSha256(version.RunnerSha) &&
                    version.FolderName == Path.GetFileName(folder) && Catalog.Versions.All(known => known.Tag != version.Tag) ? version : null;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        internal static void WriteInstalled(string folder, LarpVersion version, string runnerSha)
        {
            File.WriteAllText(Path.Combine(folder, Manifest), new JavaScriptSerializer().Serialize(new
            {
                version.Tag, version.Length, version.ArchiveSha, version.AssetName, RunnerSha = runnerSha
            }));
        }

        private static LarpVersions Load()
        {
            using (var reader = new StreamReader(typeof(LarpVersions).Assembly.GetManifestResourceStream("LauncherLarp.versions.json")))
                return new JavaScriptSerializer().Deserialize<LarpVersions>(reader.ReadToEnd());
        }
    }
}
