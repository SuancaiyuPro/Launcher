using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Gta6LaptopLauncher
{
    internal sealed class StorageSnapshot
    {
        internal long Total, Cache, Logs, Backups, GameData, Downloads, OldCache;
        internal string[] OldPipelines;
        internal bool DriverKnown;
    }

    internal static class PortableStorage
    {
        private static readonly Regex DriverFolder = new Regex(
            @"\Ablobs-windows-v1-[0-9a-f]{64}-([0-9a-f]{16})-(?:plain|pix)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static StorageSnapshot Measure(string state)
        {
            var drivers = CurrentDrivers();
            var old = OldPipelineDirectories(state, drivers);
            var root = LocalDirectory(state);
            var sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            if (root != null)
                foreach (var entry in root.EnumerateFileSystemInfos()) sizes[entry.Name] = EntrySize(entry);
            return new StorageSnapshot
            {
                Total = sizes.Values.Sum(),
                Cache = MeasuredSize(sizes, "cache") + Size(Child(Child(root, "DLSS5"), "ReShadeCache")),
                Logs = MeasuredSize(sizes, "logs"),
                Backups = MeasuredSize(sizes, "save-backups"),
                GameData = MeasuredSize(sizes, "data"),
                Downloads = MeasuredSize(sizes, ComponentDownloads.FolderName),
                OldCache = old.Sum(directory => Size(directory)),
                OldPipelines = old.Select(directory => directory.Name).ToArray(),
                DriverKnown = drivers.Count > 0
            };
        }

        internal static int CleanOldPipelines(string state, string[] confirmed)
        {
            var candidates = OldPipelineDirectories(state, CurrentDrivers());
            var removed = 0;
            foreach (var directory in candidates)
            {
                if (!confirmed.Contains(directory.Name, StringComparer.OrdinalIgnoreCase) ||
                    LocalDirectory(directory.FullName) == null) continue;
                directory.Delete(true);
                removed++;
            }
            return removed;
        }

        internal static DirectoryInfo[] OldPipelineDirectories(string state, HashSet<string> drivers)
        {
            var pipelines = Child(Child(LocalDirectory(state), "cache"), "pipelines");
            if (pipelines == null || drivers.Count == 0) return new DirectoryInfo[0];
            return pipelines.GetDirectories("blobs-windows-v1-*").Where(directory =>
            {
                var name = DriverFolder.Match(directory.Name);
                return name.Success && !drivers.Contains(name.Groups[1].Value) &&
                    String.Equals(directory.Parent.FullName, pipelines.FullName, StringComparison.OrdinalIgnoreCase) &&
                    (directory.Attributes & FileAttributes.ReparsePoint) == 0;
            }).ToArray();
        }

        private static DirectoryInfo Child(DirectoryInfo parent, string name)
        {
            return parent == null ? null : LocalDirectory(Path.Combine(parent.FullName, name));
        }

        private static DirectoryInfo LocalDirectory(string path)
        {
            var directory = new DirectoryInfo(Path.GetFullPath(path));
            return directory.Exists && (directory.Attributes & FileAttributes.ReparsePoint) == 0 ? directory : null;
        }

        private static long Size(DirectoryInfo directory)
        {
            if (directory == null) return 0;
            var bytes = 0L;
            try
            {
                foreach (var entry in directory.EnumerateFileSystemInfos()) bytes += EntrySize(entry);
            }
            catch (DirectoryNotFoundException) { }
            return bytes;
        }

        private static long EntrySize(FileSystemInfo entry)
        {
            try
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) return 0;
                var child = entry as DirectoryInfo;
                return child == null ? ((FileInfo)entry).Length : Size(child);
            }
            catch (FileNotFoundException) { return 0; }
        }

        private static long MeasuredSize(Dictionary<string, long> sizes, string name)
        {
            long bytes;
            return sizes.TryGetValue(name, out bytes) ? bytes : 0;
        }

        [DllImport("dxgi.dll", ExactSpelling = true)]
        private static extern int CreateDXGIFactory1(ref Guid interfaceId, out Factory factory);

        [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface Factory
        {
            [PreserveSig] int SetPrivateData(ref Guid name, uint size, IntPtr data);
            [PreserveSig] int SetPrivateDataInterface(ref Guid name, IntPtr unknown);
            [PreserveSig] int GetPrivateData(ref Guid name, ref uint size, IntPtr data);
            [PreserveSig] int GetParent(ref Guid interfaceId, out IntPtr parent);
            [PreserveSig] int EnumAdapters(uint index, out IntPtr adapter);
            [PreserveSig] int MakeWindowAssociation(IntPtr window, uint flags);
            [PreserveSig] int GetWindowAssociation(out IntPtr window);
            [PreserveSig] int CreateSwapChain(IntPtr device, IntPtr description, out IntPtr swapChain);
            [PreserveSig] int CreateSoftwareAdapter(IntPtr module, out IntPtr adapter);
            [PreserveSig] int EnumAdapters1(uint index, out Adapter adapter);
        }

        [ComImport, Guid("29038f61-3839-4626-91fd-086879011a05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface Adapter
        {
            [PreserveSig] int SetPrivateData(ref Guid name, uint size, IntPtr data);
            [PreserveSig] int SetPrivateDataInterface(ref Guid name, IntPtr unknown);
            [PreserveSig] int GetPrivateData(ref Guid name, ref uint size, IntPtr data);
            [PreserveSig] int GetParent(ref Guid interfaceId, out IntPtr parent);
            [PreserveSig] int EnumOutputs(uint index, out IntPtr output);
            [PreserveSig] int GetDesc(IntPtr description);
            [PreserveSig] int CheckInterfaceSupport(ref Guid interfaceId, out long version);
            [PreserveSig] int GetDesc1(out AdapterDescription description);
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct AdapterDescription
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Name;
            internal uint Vendor, Device, Subsystem, Revision;
            internal UIntPtr VideoMemory, SystemMemory, SharedMemory;
            internal long Luid;
            internal uint Flags;
        }

        // Use the same DXGI driver version as Larp. Keep every version reported by a hardware adapter.
        internal static HashSet<string> CurrentDrivers()
        {
            var drivers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var factoryId = typeof(Factory).GUID;
            var deviceId = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
            Factory factory;
            if (CreateDXGIFactory1(ref factoryId, out factory) != 0 || factory == null) return drivers;
            try
            {
                for (uint index = 0; ; index++)
                {
                    Adapter adapter;
                    var result = factory.EnumAdapters1(index, out adapter);
                    if (result == unchecked((int)0x887A0002)) return drivers; // DXGI_ERROR_NOT_FOUND
                    if (result != 0 || adapter == null) break;
                    try
                    {
                        AdapterDescription description;
                        if (adapter.GetDesc1(out description) != 0) break;
                        if ((description.Flags & 2) != 0) continue; // DXGI_ADAPTER_FLAG_SOFTWARE
                        long version;
                        if (adapter.CheckInterfaceSupport(ref deviceId, out version) != 0 || version == 0) break;
                        drivers.Add(unchecked((ulong)version).ToString("x16"));
                    }
                    finally { Marshal.ReleaseComObject(adapter); }
                }
                drivers.Clear();
                return drivers;
            }
            finally { Marshal.ReleaseComObject(factory); }
        }
    }
}
