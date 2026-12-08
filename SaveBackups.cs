using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Gta6LaptopLauncher
{
    internal static class SaveBackups
    {
        internal const int DefaultLimit = 5;
        internal const int MaximumLimit = 50;
        private static readonly Regex ArchiveName = new Regex(
            @"\AGTA6-save-(?:[0-9]{8}-[0-9]{6}|[0-9]{4}-[0-9]{2}-[0-9]{2}_[0-9]{2}-[0-9]{2}-[0-9]{2})-[0-9]{7}-[0-9a-f]{8}\.zip\z", RegexOptions.CultureInvariant);

        internal static string Create(string source, string destination, int keep = DefaultLimit)
        {
            if (!Directory.Exists(source)) return "当前没有可备份的存档。";
            if ((File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0) throw new IOException("存档目录使用了重定向。");
            var sourceRoot = Path.GetFullPath(source).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var sourcePrefix = sourceRoot + Path.DirectorySeparatorChar;
            var files = SaveFiles(sourceRoot).ToArray();
            if (files.Length == 0) return "当前没有可备份的存档。";

            Directory.CreateDirectory(destination);
            var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fffffff", CultureInfo.InvariantCulture);
            var archivePath = Path.Combine(destination, "GTA6-save-" + timestamp + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".zip");
            var stagingPath = archivePath + ".partial";
            try
            {
                using (var archive = ZipFile.Open(stagingPath, ZipArchiveMode.Create))
                {
                    foreach (var path in files)
                    {
                        var relativePath = path.Substring(sourcePrefix.Length).Replace(Path.DirectorySeparatorChar, '/');
                        archive.CreateEntryFromFile(path, "saves/" + relativePath, CompressionLevel.Optimal);
                    }
                }
                var contents = ReadContents(stagingPath);
                var archives = ArchivesIn(destination);
                var unchanged = archives.Length > 0 && SameContents(contents, archives[0].FullName);
                if (!unchanged) File.Move(stagingPath, archivePath);

                var result = unchanged ? "存档内容相同，沿用已有备份。" : "存档已备份，可点击「存档备份」查看。";
                foreach (var old in archives.Skip(unchanged ? keep : keep - 1))
                    if (!TryDelete(old.FullName)) result = "存档备份可用，部分旧备份暂时无法清理。";
                return result;
            }
            finally
            {
                TryDelete(stagingPath);
            }
        }

        private static IEnumerable<string> SaveFiles(string directory)
        {
            foreach (var path in Directory.EnumerateFileSystemEntries(directory))
            {
                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("存档中包含重定向路径。");
                if ((attributes & FileAttributes.Directory) == 0) yield return path;
                else foreach (var nested in SaveFiles(path)) yield return nested;
            }
        }

        internal static FileInfo[] ArchivesIn(string destination)
        {
            if (!Directory.Exists(destination)) return new FileInfo[0];
            return new DirectoryInfo(destination).GetFiles("GTA6-save-*.zip")
                .Where(file => ArchiveName.IsMatch(file.Name) && (file.Attributes & FileAttributes.ReparsePoint) == 0)
                .OrderByDescending(SavedAt)
                .ThenByDescending(file => file.Name, StringComparer.Ordinal)
                .ToArray();
        }

        internal static DateTime SavedAt(FileInfo archive)
        {
            var name = Path.GetFileNameWithoutExtension(archive.Name);
            var stamp = name.Substring("GTA6-save-".Length, name.Length - "GTA6-save-".Length - 9);
            DateTime date;
            return DateTime.TryParseExact(stamp, new[] { "yyyyMMdd-HHmmss-fffffff", "yyyy-MM-dd_HH-mm-ss-fffffff" },
                CultureInfo.InvariantCulture, DateTimeStyles.None, out date) ? date : archive.LastWriteTime;
        }

        internal static bool Prune(string destination, int limit)
        {
            var success = true;
            foreach (var old in ArchivesIn(destination).Skip(limit)) success &= TryDelete(old.FullName);
            return success;
        }

        internal static void Restore(string destination, string source, string archiveName)
        {
            var selected = ArchivesIn(source).FirstOrDefault(file => file.Name == archiveName);
            if (selected == null) throw new FileNotFoundException("所选备份已不存在。");
            var parent = Path.GetDirectoryName(destination);
            Directory.CreateDirectory(parent);
            var staging = Path.Combine(parent, "saves.restore-" + Guid.NewGuid().ToString("N"));
            var original = staging + ".previous";
            var moved = false;
            var restored = false;
            Directory.CreateDirectory(staging);
            try
            {
                using (var archive = ZipFile.OpenRead(selected.FullName))
                {
                    var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var entry in archive.Entries)
                    {
                        var name = entry.FullName.Replace('\\', '/');
                        if (!name.StartsWith("saves/", StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("备份中包含无效的存档路径。");
                        var parts = name.Substring(6).TrimEnd('/').Split('/');
                        if (name.Equals("saves/", StringComparison.OrdinalIgnoreCase)) continue;
                        if (parts.Any(part => part.Length == 0 || part.EndsWith(".") || part.EndsWith(" ") ||
                            part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
                            throw new InvalidDataException("备份中包含无效的存档文件名。");
                        if (name.EndsWith("/")) continue;
                        var target = Path.Combine(staging, Path.Combine(parts));
                        if (!found.Add(target)) throw new InvalidDataException("备份中存在重复的存档文件。");
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        entry.ExtractToFile(target, false);
                    }
                    if (found.Count == 0) throw new InvalidDataException("所选备份没有可恢复的存档。");
                }
                if (Directory.Exists(destination))
                {
                    Create(destination, Path.Combine(source, "恢复前备份"), 1);
                    Directory.Move(destination, original);
                    moved = true;
                }
                try { Directory.Move(staging, destination); restored = true; }
                catch
                {
                    if (moved && !Directory.Exists(destination)) Directory.Move(original, destination);
                    throw;
                }
            }
            finally
            {
                try { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            if (restored && moved)
            {
                try { Directory.Delete(original, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private static Dictionary<string, byte[]> ReadContents(string path)
        {
            using (var archive = ZipFile.OpenRead(path))
            using (var hash = SHA256.Create())
            {
                var contents = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                foreach (var entry in archive.Entries.Where(entry => entry.Name.Length > 0))
                {
                    using (var input = entry.Open()) contents.Add(entry.FullName.Replace('\\', '/'), hash.ComputeHash(input));
                }
                return contents;
            }
        }

        private static bool SameContents(Dictionary<string, byte[]> contents, string latest)
        {
            try
            {
                var previous = ReadContents(latest);
                return contents.Count == previous.Count && contents.All(entry =>
                {
                    byte[] old;
                    return previous.TryGetValue(entry.Key, out old) && entry.Value.SequenceEqual(old);
                });
            }
            catch (InvalidDataException) { return false; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        private static bool TryDelete(string path)
        {
            try { File.Delete(path); return true; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }
}
