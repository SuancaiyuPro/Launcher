using System;
using System.IO;
using System.Xml;
using System.Xml.Linq;

namespace Gta6LaptopLauncher
{
    internal sealed class LauncherPreferences
    {
        private const string FileName = "launcher-settings.xml";

        internal LaunchPreset Preset = LaunchPreset.Balanced;
        internal string GameDirectory = Launcher.DefaultGame;
        internal VideoOptions CustomVideo;
        internal string DlssModel = "L";
        internal int FrameMultiplier;
        internal int FrameLimit = 30;
        internal bool KeyboardMode;
        internal int WindowWidth = 940;
        internal int WindowHeight = 664;
        internal bool WindowMaximized;
        internal bool PerformanceOverlay = true;
        internal bool PlayIntro = true;
        internal bool NeuralRendering;
        internal string NeuralDirectory = "";
        internal int BackupLimit = SaveBackups.DefaultLimit;

        internal VideoOptions Video(int maxFrames)
        {
            var mode = Preset == LaunchPreset.Custom ? CustomVideo : VideoOptions.ForPreset(Preset);
            return (mode ?? VideoOptions.ForPreset(LaunchPreset.Balanced)).WithFrames(Math.Min(maxFrames, FrameMultiplier), FrameLimit);
        }

        internal static LauncherPreferences Load(string directory, out string warning)
        {
            var preferences = new LauncherPreferences();
            warning = null;
            string game = null;
            var path = Path.Combine(directory, FileName);
            try
            {
                if (File.Exists(path))
                {
                    XElement root;
                    var readerSettings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
                    using (var input = File.OpenRead(path))
                    using (var reader = XmlReader.Create(input, readerSettings)) root = XElement.Load(reader);
                    if (root.Name != "launcher-settings") throw new XmlException("无法识别设置文件的格式。");

                    LaunchPreset preset;
                    if (Enum.TryParse((string)root.Element("preset"), true, out preset) && Enum.IsDefined(typeof(LaunchPreset), preset))
                        preferences.Preset = preset;
                    game = ReadGameDirectory((string)root.Element("game-directory"));
                    var dlssModel = (string)root.Element("dlss-model");
                    if (dlssModel == "L" || dlssModel == "M") preferences.DlssModel = dlssModel;
                    var legacyFrames = ReadBool(root, "frame-generation", false) ? 2 : 0;
                    var frames = ReadInt(root, "frame-multiplier", legacyFrames);
                    preferences.FrameMultiplier = frames == 0 || (frames >= 2 && frames <= 6) ? frames : legacyFrames;
                    var fps = ReadInt(root, "frame-limit", 30);
                    preferences.FrameLimit = fps == 40 || fps == 60 ? fps : 30;
                    preferences.KeyboardMode = (string)root.Element("input-mode") == "mnk";
                    preferences.WindowWidth = Math.Max(704, Math.Min(10000, ReadInt(root, "window-width", 940)));
                    preferences.WindowHeight = Math.Max(518, Math.Min(10000, ReadInt(root, "window-height", 664)));
                    preferences.WindowMaximized = ReadBool(root, "window-maximized", false);
                    var video = root.Element("custom-video");
                    if (video != null)
                    {
                        var options = new VideoOptions
                        {
                            Resolution = (string)video.Element("resolution"),
                            Dlss = (string)video.Element("dlss"),
                            Texture = (string)video.Element("texture"),
                            Limit = 30
                        };
                        if (options.IsValid(6)) preferences.CustomVideo = options;
                    }
                    if (preferences.Preset == LaunchPreset.Performance || preferences.Preset == LaunchPreset.HighResolution)
                    {
                        preferences.CustomVideo = VideoOptions.ForPreset(preferences.Preset);
                        preferences.Preset = LaunchPreset.Custom;
                    }
                    if (preferences.Preset == LaunchPreset.Custom && preferences.CustomVideo == null)
                        preferences.Preset = LaunchPreset.Balanced;
                    preferences.PerformanceOverlay = ReadBool(root, "performance-overlay", preferences.PerformanceOverlay);
                    preferences.PlayIntro = ReadBool(root, "play-intro", preferences.PlayIntro);
                    preferences.NeuralRendering = ReadBool(root, "neural-rendering", preferences.NeuralRendering);
                    preferences.NeuralDirectory = ReadGameDirectory((string)root.Element("neural-directory")) ?? "";
                    int limit;
                    if (int.TryParse((string)root.Element("backup-limit"), out limit) && limit >= 1 && limit <= SaveBackups.MaximumLimit)
                        preferences.BackupLimit = limit;
                }
            }
            catch (XmlException error) { warning = error.Message; }
            catch (IOException error) { warning = error.Message; }
            catch (UnauthorizedAccessException error) { warning = error.Message; }

            if (game == null)
            {
                var legacy = Path.Combine(directory, "game-dir.txt");
                try
                {
                    if (File.Exists(legacy)) game = ReadGameDirectory(File.ReadAllText(legacy));
                }
                catch (IOException error) { warning = warning ?? error.Message; }
                catch (UnauthorizedAccessException error) { warning = warning ?? error.Message; }
            }
            preferences.GameDirectory = game ?? preferences.GameDirectory;
            return preferences;
        }

        internal void Save(string directory)
        {
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, FileName);
            var staging = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var root = new XElement("launcher-settings",
                    new XElement("preset", Preset),
                    new XElement("game-directory", GameDirectory),
                    new XElement("dlss-model", DlssModel),
                    new XElement("frame-generation", FrameMultiplier > 0),
                    new XElement("frame-multiplier", FrameMultiplier),
                    new XElement("frame-limit", FrameLimit),
                    new XElement("input-mode", KeyboardMode ? "mnk" : "pad"),
                    new XElement("window-width", WindowWidth),
                    new XElement("window-height", WindowHeight),
                    new XElement("window-maximized", WindowMaximized),
                    CustomVideo == null ? null : new XElement("custom-video",
                        new XElement("resolution", CustomVideo.Resolution), new XElement("dlss", CustomVideo.Dlss),
                        new XElement("texture", CustomVideo.Texture)),
                    new XElement("performance-overlay", PerformanceOverlay),
                    new XElement("play-intro", PlayIntro),
                    new XElement("neural-rendering", NeuralRendering),
                    new XElement("neural-directory", NeuralDirectory),
                    new XElement("backup-limit", BackupLimit));
                using (var file = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    root.Save(file);
                    file.Flush(true);
                }

                if (File.Exists(path)) File.Replace(staging, path, null);
                else File.Move(staging, path);
            }
            finally
            {
                try { File.Delete(staging); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private static bool ReadBool(XElement root, string name, bool fallback)
        {
            bool value;
            return bool.TryParse((string)root.Element(name), out value) ? value : fallback;
        }

        private static int ReadInt(XElement root, string name, int fallback)
        {
            int value;
            return int.TryParse((string)root.Element(name), out value) ? value : fallback;
        }

        private static string ReadGameDirectory(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return null;
            var directory = value.Trim();
            return directory.IndexOfAny(Path.GetInvalidPathChars()) < 0 && Path.IsPathRooted(directory) ? directory : null;
        }
    }
}
