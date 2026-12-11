using System;
using System.Globalization;
using System.IO;
using System.Linq;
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
            var name = "Xbox-Compatibility-Launcher.exe";
            var assetUrl = Releases + "/download/" + release.tag_name + "/" + name;
            if (!release.assets.Any(asset => asset != null && asset.name == name && asset.state == "uploaded" &&
                asset.size > 0 && asset.browser_download_url == assetUrl)) return null;

            var installed = current.ReleaseTag ?? "";
            var incoming = release.tag_name;
            if (IsLauncherTag(installed) && installed.StartsWith("larp-") == incoming.StartsWith("larp-"))
            {
                var prefixLength = installed.StartsWith("larp-") ? 6 : 1;
                if (Version.Parse(incoming.Substring(prefixLength)) <= Version.Parse(installed.Substring(prefixLength))) return null;
            }
            return incoming;
        }

        internal static string ReleasePage(string tag)
        {
            return Releases + "/tag/" + tag;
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
