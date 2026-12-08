using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Gta6LaptopLauncher
{
    internal static class GameExit
    {
        private const uint SystemCommand = 0x0112;
        private const int SystemClose = 0xF060;
        private delegate bool VisitWindow(IntPtr window, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(VisitWindow visit, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool PostMessage(IntPtr window, uint message, IntPtr command, IntPtr parameter);

        [DllImport("user32.dll")]
        internal static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool ShowWindowAsync(IntPtr window, int command);

        internal static bool Focus(Process game)
        {
            var window = FindWindow(game);
            if (window == IntPtr.Zero) return false;
            if (IsIconic(window)) ShowWindowAsync(window, 9);
            return SetForegroundWindow(window);
        }

        internal static bool Request(Process game)
        {
            var window = FindWindow(game);
            return window != IntPtr.Zero && PostMessage(window, SystemCommand, new IntPtr(SystemClose), IntPtr.Zero);
        }

        private static IntPtr FindWindow(Process game)
        {
            if (game.HasExited) return IntPtr.Zero;
            var gameId = (uint)game.Id;
            var title = IntPtr.Zero;
            var name = new StringBuilder(128);
            EnumWindows(delegate(IntPtr window, IntPtr parameter)
            {
                uint processId;
                GetWindowThreadProcessId(window, out processId);
                if (processId != gameId) return true;
                if (GetClassName(window, name, name.Capacity) == 0 || !name.ToString().Equals("sgaWindowClass", StringComparison.OrdinalIgnoreCase))
                    return true;
                title = window;
                return false;
            }, IntPtr.Zero);
            if (title == IntPtr.Zero)
            {
                game.Refresh();
                title = game.MainWindowHandle;
            }
            if (title == IntPtr.Zero) return IntPtr.Zero;

            uint owner;
            GetWindowThreadProcessId(title, out owner);
            return owner == gameId ? title : IntPtr.Zero;
        }
    }
}
