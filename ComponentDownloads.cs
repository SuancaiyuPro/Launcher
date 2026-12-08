using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace Gta6LaptopLauncher
{
    internal sealed class ComponentArchive
    {
        internal readonly string Name, Sha256;
        internal readonly Uri Url;
        internal readonly long Length;
        internal string FileName { get { return Path.GetFileName(Url.AbsolutePath); } }

        internal ComponentArchive(string name, string url, string sha256, long length)
        {
            Name = name;
            Url = new Uri(url);
            Sha256 = sha256;
            Length = length;
        }
    }

    internal sealed class ComponentProgress
    {
        internal readonly string Message;
        internal readonly long? Received, Total;

        internal ComponentProgress(string message, long? received = null, long? total = null)
        {
            Message = message;
            Received = received;
            Total = total;
        }
    }

    internal static class ComponentDownloads
    {
        internal const string FolderName = "downloads";

        internal static async Task<string> Get(string state, ComponentArchive archive,
            IProgress<ComponentProgress> progress, CancellationToken cancellation)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            using (var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan })
            {
                timeout.CancelAfter(TimeSpan.FromMinutes(15));
                try
                {
                    return await Fetch(client, Path.Combine(state, FolderName), archive, progress, timeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    cancellation.ThrowIfCancellationRequested();
                    throw new IOException(archive.Name + " 下载超时，可以重试。");
                }
                catch (HttpRequestException error)
                {
                    throw new IOException("无法下载 " + archive.Name + "。" + error.Message, error);
                }
            }
        }

        internal static async Task<string> Fetch(HttpClient client, string folder, ComponentArchive archive,
            IProgress<ComponentProgress> progress, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            Directory.CreateDirectory(folder);
            var verified = Path.Combine(folder, archive.FileName);
            var partial = verified + ".part";
            if (File.Exists(verified))
            {
                Report(progress, "正在校验已下载的 " + archive.Name + "…");
                if (Matches(verified, archive, cancellation)) return verified;
                File.Delete(verified);
            }

            var file = new FileInfo(partial);
            var offset = file.Exists ? file.Length : 0;
            if (offset > archive.Length)
            {
                File.Delete(partial);
                offset = 0;
            }
            while (true)
            {
                cancellation.ThrowIfCancellationRequested();
                if (offset < archive.Length)
                {
                    var transferOffset = await Transfer(client, partial, archive, offset, progress, cancellation).ConfigureAwait(false);
                    if (!transferOffset.HasValue)
                    {
                        File.Delete(partial);
                        offset = 0;
                        continue;
                    }
                    offset = transferOffset.Value;
                }
                Report(progress, "正在校验 " + archive.Name + "…");
                if (Matches(partial, archive, cancellation))
                {
                    File.Move(partial, verified);
                    return verified;
                }
                File.Delete(partial);
                if (offset == 0) throw new InvalidDataException(archive.Name + " 的 SHA-256 与发布记录不一致。");
                // An earlier partial transfer may be incompatible with the current server copy.
                offset = 0;
            }
        }

        private static bool Matches(string path, ComponentArchive archive, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            var valid = new FileInfo(path).Length == archive.Length &&
                Launcher.Sha256(path).Equals(archive.Sha256, StringComparison.OrdinalIgnoreCase);
            cancellation.ThrowIfCancellationRequested();
            return valid;
        }

        private static async Task<long?> Transfer(HttpClient client, string path, ComponentArchive archive, long offset,
            IProgress<ComponentProgress> progress, CancellationToken cancellation)
        {
            var message = "正在下载 " + archive.Name + "…";
            Report(progress, message, offset, archive.Length);
            try
            {
                using (var request = new HttpRequestMessage(HttpMethod.Get, archive.Url))
                {
                    if (offset > 0) request.Headers.Range = new RangeHeaderValue(offset, null);
                    using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false))
                    using (cancellation.Register(response.Dispose))
                    {
                        if (offset > 0 && response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable) return null;
                        response.EnsureSuccessStatusCode();
                        var headers = response.Content.Headers;
                        if (response.StatusCode == HttpStatusCode.OK) offset = 0;
                        else
                        {
                            var range = headers.ContentRange;
                            if (offset == 0 || response.StatusCode != HttpStatusCode.PartialContent)
                                throw new InvalidDataException(archive.Name + " 的下载响应无效。");
                            if (range == null || range.Unit != "bytes" || range.From != offset ||
                                range.To != archive.Length - 1 || range.Length != archive.Length) return null;
                        }
                        if (headers.ContentLength.HasValue && headers.ContentLength.Value != archive.Length - offset)
                            throw new InvalidDataException(archive.Name + " 的大小与发布记录不一致。");

                        Report(progress, message, offset, archive.Length);
                        using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var output = new FileStream(path, offset == 0 ? FileMode.Create : FileMode.Append,
                            FileAccess.Write, FileShare.None, 81920, true))
                        {
                            var buffer = new byte[81920];
                            var received = offset;
                            var reported = offset * 100 / archive.Length;
                            int count;
                            while ((count = await input.ReadAsync(buffer, 0, buffer.Length, cancellation).ConfigureAwait(false)) > 0)
                            {
                                if (count > archive.Length - received)
                                    throw new InvalidDataException(archive.Name + " 超出预期大小。");
                                await output.WriteAsync(buffer, 0, count, cancellation).ConfigureAwait(false);
                                received += count;
                                var percent = received * 100 / archive.Length;
                                if (percent >= reported + 2 || received == archive.Length)
                                {
                                    reported = percent;
                                    Report(progress, message, received, archive.Length);
                                }
                            }
                            if (received != archive.Length)
                                throw new IOException(archive.Name + " 下载中断，可以从已下载的位置重试。");
                        }
                    }
                }
            }
            catch
            {
                cancellation.ThrowIfCancellationRequested();
                throw;
            }
            return offset;
        }

        internal static void Report(IProgress<ComponentProgress> progress, string message, long? received = null, long? total = null)
        {
            if (progress != null) progress.Report(new ComponentProgress(message, received, total));
        }

        internal static void Discard(string archive)
        {
            try { File.Delete(archive); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
