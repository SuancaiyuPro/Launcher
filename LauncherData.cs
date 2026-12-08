using System;
using System.IO;
using System.IO.Compression;

namespace Gta6LaptopLauncher
{
    internal static class LauncherData
    {
        internal static void EnableLongPaths()
        {
            AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
            AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
        }

        internal static void CopyDirectory(string source, string destination)
        {
            CopyTree(ExtendedPath(source), ExtendedPath(destination));
        }

        internal static void Extract(ZipArchive zip, string name, string output)
        {
            var entry = zip.GetEntry(name);
            if (entry == null) throw new InvalidDataException("组件包缺少文件。" + name);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            entry.ExtractToFile(output);
        }

        internal static void PublishDirectory(string source, string destination)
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

        internal static void CleanStage(string path)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static string ExtendedPath(string path)
        {
            var absolute = Path.GetFullPath(path);
            if (absolute.StartsWith(@"\\?\", StringComparison.Ordinal)) return absolute;
            if (absolute.StartsWith(@"\\", StringComparison.Ordinal)) return @"\\?\UNC\" + absolute.Substring(2);
            return @"\\?\" + absolute;
        }

        private static void CopyTree(string source, string destination)
        {
            if ((File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("目录包含重定向路径。" + Path.GetFileName(source));
            Directory.CreateDirectory(destination);
            foreach (var path in Directory.GetFileSystemEntries(source))
            {
                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("目录包含重定向路径。" + Path.GetFileName(path));
                var target = Path.Combine(destination, Path.GetFileName(path));
                if ((attributes & FileAttributes.Directory) != 0) CopyTree(path, target);
                else File.Copy(path, target);
            }
        }
    }
}
