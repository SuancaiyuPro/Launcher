using System;
using System.IO;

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
