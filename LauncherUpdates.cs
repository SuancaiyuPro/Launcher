using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Gta6LaptopLauncher
{
    internal sealed class LauncherBuild
    {
        public string ReleaseTag { get; set; }
        public DateTimeOffset BuiltAt { get; set; }
    }

    internal static class LauncherUpdates
    {
        internal const string Repo = "SuancaiyuPro/Launcher";
        private const string Releases = "https://github.com/" + Repo + "/releases";
        private const string FileName = "Xbox-Compatibility-Launcher.exe";
        internal static readonly LauncherBuild Current = LoadBuild();

        internal static async Task<GitHubRelease> TryGetLatest()
        {
            var release = await GitHubRelease.TryGetLatest(Repo).ConfigureAwait(false);
            return release ?? await GitHubRelease.ReadJson(Releases + "/latest/download/launcher-release.json").ConfigureAwait(false);
        }

        internal static string NewerRelease(GitHubRelease release, LauncherBuild current)
        {
            if (release == null || release.draft || release.prerelease || release.assets == null ||
                !IsLauncherTag(release.tag_name) || release.tag_name == current.ReleaseTag) return null;
            DateTimeOffset published;
            if (!DateTimeOffset.TryParse(release.published_at, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out published) || published <= current.BuiltAt)
                return null;
            if (FindAsset(release) == null) return null;

            var installed = current.ReleaseTag ?? "";
            var incoming = release.tag_name;
            if (IsLauncherTag(installed) && installed.StartsWith("larp-") == incoming.StartsWith("larp-"))
            {
                var prefixLength = installed.StartsWith("larp-") ? 6 : 1;
                if (Version.Parse(incoming.Substring(prefixLength)) <= Version.Parse(installed.Substring(prefixLength))) return null;
            }
            return incoming;
        }

        internal static async Task<ComponentArchive> GetDownload(GitHubRelease release, CancellationToken cancellation)
        {
            var asset = FindAsset(release);
            if (asset == null || NewerRelease(release, Current) == null)
                throw new InvalidDataException("此版本已不可用，请重新检测更新。");
            var sha = asset.digest != null && asset.digest.StartsWith("sha256:", StringComparison.Ordinal)
                ? asset.digest.Substring(7) : null;
            if (!LarpVersions.IsSha256(sha))
            {
                var checksums = await GitHubRelease.ReadText(Releases + "/download/" + release.tag_name + "/SHA256SUMS.txt").ConfigureAwait(false);
                cancellation.ThrowIfCancellationRequested();
                sha = ReadChecksum(checksums);
            }
            if (sha == null) throw new InvalidDataException("无法获取此版本的 SHA-256 校验值，可以重试。");
            return new ComponentArchive("启动器 " + release.tag_name, asset.browser_download_url, sha, asset.size);
        }

        internal static string ReadChecksum(string checksums)
        {
            if (checksums == null) return null;
            var matches = Regex.Matches(checksums, @"^([0-9a-fA-F]{64}) [ *]" + Regex.Escape(FileName) + @"\r?$", RegexOptions.Multiline);
            return matches.Count == 1 ? matches[0].Groups[1].Value : null;
        }

        private static GitHubAsset FindAsset(GitHubRelease release)
        {
            if (release == null || !IsLauncherTag(release.tag_name) || release.assets == null) return null;
            var assetUrl = Releases + "/download/" + release.tag_name + "/" + FileName;
            return release.assets.FirstOrDefault(asset => asset != null && asset.name == FileName &&
                asset.state == "uploaded" && asset.size > 0 && asset.browser_download_url == assetUrl);
        }

        private static bool IsLauncherTag(string tag)
        {
            return tag != null && LarpVersions.IsStableTag(tag.StartsWith("larp-", StringComparison.Ordinal) ? tag.Substring(5) : tag);
        }

        private static LauncherBuild LoadBuild()
        {
            using (var reader = new StreamReader(typeof(LauncherUpdates).Assembly.GetManifestResourceStream("Launcher.Build.json")))
            {
                var values = new JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string, string>>(reader.ReadToEnd());
                return new LauncherBuild
                {
                    ReleaseTag = values["releaseTag"],
                    BuiltAt = DateTimeOffset.Parse(values["builtAt"], CultureInfo.InvariantCulture)
                };
            }
        }
    }
}
