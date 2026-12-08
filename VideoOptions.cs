using System;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Gta6LaptopLauncher
{
    internal sealed class VideoOptions
    {
        internal static readonly string[] Resolutions =
            { "1280x720", "1664x936", "1920x1080", "1920x1200", "2560x1440", "2560x1600", "3440x1440", "3840x2160" };
        internal static readonly string[] DlssModes = { "performance", "balanced", "quality", "0.833333" };
        internal static readonly string[] Textures = { "2 levels down", "1 level down", "full" };

        public string Resolution { get; set; }
        public string Dlss { get; set; }
        public string Texture { get; set; }
        public int Frames { get; set; }
        public int Limit { get; set; }

        internal bool IsValid(int maxFrames)
        {
            return Array.IndexOf(Resolutions, Resolution) >= 0 && Array.IndexOf(DlssModes, Dlss) >= 0 &&
                Array.IndexOf(Textures, Texture) >= 0 && (Frames == 0 || (Frames >= 2 && Frames <= maxFrames)) &&
                (Limit == 30 || Limit == 40 || Limit == 60);
        }

        internal VideoOptions WithFrames(int multiplier, int limit)
        {
            return new VideoOptions { Resolution = Resolution, Dlss = Dlss, Texture = Texture, Frames = multiplier, Limit = limit };
        }

        internal static VideoOptions ForPreset(LaunchPreset preset)
        {
            var high = preset == LaunchPreset.HighResolution;
            return new VideoOptions
            {
                Resolution = high ? "2560x1440" : "1920x1080",
                Dlss = high ? "0.833333" : preset.ToString().ToLowerInvariant(),
                Texture = preset == LaunchPreset.Quality ? "full" : "1 level down",
                Limit = 30
            };
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DisplayDevice
        {
            internal int Size;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] internal string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Description;
            internal int State;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Key;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplayDevices(string parent, int index, ref DisplayDevice device, int flags);

        internal static int GetMaxFrames()
        {
            var capacity = 0;
            var identified = false;
            // Windows may expose both the integrated and discrete adapters on a hybrid laptop.
            for (var index = 0; ; index++)
            {
                var device = new DisplayDevice { Size = Marshal.SizeOf(typeof(DisplayDevice)) };
                if (!EnumDisplayDevices(null, index, ref device, 0)) break;
                if (Regex.IsMatch(device.Description, @"\bRTX\s+50\d{2}\b", RegexOptions.IgnoreCase)) return 6;
                if (Regex.IsMatch(device.Description, @"\bRTX\s+40\d{2}\b", RegexOptions.IgnoreCase)) capacity = 2;
                if (Regex.IsMatch(device.Description, @"\bRTX\s+[234]0\d{2}\b", RegexOptions.IgnoreCase)) identified = true;
            }
            return identified ? capacity : 2;
        }
    }
}
