using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Gta6LaptopLauncher
{
    internal sealed class GitHubRelease
    {
        public string tag_name { get; set; }
        public string published_at { get; set; }
        public bool draft { get; set; }
        public bool prerelease { get; set; }
        public GitHubAsset[] assets { get; set; }

        internal static Task<GitHubRelease> TryGetLatest(string repo)
        {
            return ReadJson("https://api.github.com/repos/" + repo + "/releases/latest");
        }

        internal static async Task<GitHubRelease> ReadJson(string url)
        {
            var json = await ReadText(url).ConfigureAwait(false);
            if (json == null) return null;
            try { return new JavaScriptSerializer().Deserialize<GitHubRelease>(json); }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        internal static HttpClient CreateClient()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 1024 * 1024 };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Xbox-Compatibility-Launcher");
            return client;
        }

        internal static async Task<string> ReadText(string url)
        {
            using (var client = CreateClient())
            {
                try { return await client.GetStringAsync(url).ConfigureAwait(false); }
                catch (HttpRequestException) { return null; }
                catch (OperationCanceledException) { return null; }
            }
        }
    }

    internal sealed class GitHubAsset
    {
        public string name { get; set; }
        public string state { get; set; }
        public long size { get; set; }
        public string digest { get; set; }
        public string browser_download_url { get; set; }
    }
}
