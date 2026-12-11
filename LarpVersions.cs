using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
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

        internal static async Task<LarpVersion> TryGetLatest()
        {
            var release = ParseLatest(await GitHubRelease.TryGetLatest(Repo).ConfigureAwait(false));
            return release ?? await ReadPublicLatest().ConfigureAwait(false);
        }

        internal static LarpVersion ParseLatest(GitHubRelease release)
        {
            if (release == null || release.draft || release.prerelease || !IsStableTag(release.tag_name) ||
                release.assets == null) return null;
            var asset = release.assets.FirstOrDefault(item => item != null && IsWindowsAsset(release.tag_name, item.name) &&
                item.state == "uploaded" && item.size > 0 && item.digest != null && item.digest.StartsWith("sha256:", StringComparison.Ordinal) &&
                IsSha256(item.digest.Substring(7)) && item.browser_download_url == Releases + "/download/" + release.tag_name + "/" + item.name);
            if (asset == null) return null;
            return Catalog.Versions.FirstOrDefault(known => known.Tag == release.tag_name) ??
                new LarpVersion { Tag = release.tag_name, Length = asset.size, ArchiveSha = asset.digest.Substring(7), AssetName = asset.name };
        }

        private static async Task<LarpVersion> ReadPublicLatest()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (var client = new HttpClient { MaxResponseContentBufferSize = 1024 * 1024 })
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd("Xbox-Compatibility-Launcher");
                var cancellation = timeout.Token;
                try
                {
                    const string tagPrefix = Releases + "/tag/";
                    string tag;
                    using (var request = new HttpRequestMessage(HttpMethod.Head, Releases + "/latest"))
                    using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false))
                    {
                        var finalUrl = response.RequestMessage.RequestUri.AbsoluteUri;
                        if (!response.IsSuccessStatusCode || !finalUrl.StartsWith(tagPrefix, StringComparison.Ordinal))
                            return null;
                        tag = finalUrl.Substring(tagPrefix.Length);
                    }
                    if (!IsStableTag(tag)) return null;
                    var pinned = Catalog.Versions.FirstOrDefault(known => known.Tag == tag);
                    if (pinned != null) return pinned;

                    string html;
                    using (var response = await client.GetAsync(Releases + "/expanded_assets/" + tag, cancellation).ConfigureAwait(false))
                    {
                        if (!response.IsSuccessStatusCode) return null;
                        html = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    }
                    foreach (var name in new[] { "larp-" + tag + "-windows-nvidia-FULL.zip", "larp-" + tag + "-windows-FULL.zip" })
                    {
                        var sha = FindPublicDigest(html, name);
                        if (sha == null) continue;
                        using (var request = new HttpRequestMessage(HttpMethod.Head, Releases + "/download/" + tag + "/" + name))
                        using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false))
                        {
                            var length = response.Content.Headers.ContentLength.GetValueOrDefault();
                            if (response.IsSuccessStatusCode && length > 0)
                                return new LarpVersion { Tag = tag, Length = length, ArchiveSha = sha, AssetName = name };
                        }
                    }
                }
                catch (HttpRequestException) { }
                catch (OperationCanceledException) { }
                return null;
            }
        }

        internal static string FindPublicDigest(string html, string name)
        {
            var label = Regex.Escape("Copy to clipboard digest for " + name);
            var match = Regex.Match(html, "<clipboard-copy\\b(?=[^>]*\\saria-label=\"" + label +
                "\")[^>]*\\svalue=\"sha256:([0-9a-fA-F]{64})\"");
            return match.Success ? match.Groups[1].Value : null;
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
