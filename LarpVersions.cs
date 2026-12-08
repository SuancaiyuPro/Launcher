using System;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace Gta6LaptopLauncher
{
    internal sealed class LarpVersion
    {
        public string Tag { get; set; }
        public long Length { get; set; }
        public string ArchiveSha { get; set; }
        public string RunnerSha { get; set; }

        internal string FileName { get { return "larp-" + Tag + "-windows-FULL.zip"; } }
        internal string FolderName { get { return "LarpRuntime-" + Tag; } }
        internal ComponentArchive Archive
        {
            get { return new ComponentArchive("Larp " + Tag, LarpVersions.Releases + "/download/" + Tag + "/" + FileName, ArchiveSha, Length); }
        }
    }

    internal sealed class LarpVersions
    {
        internal const string Releases = "https://github.com/larpcity/larp/releases";
        internal static readonly LarpVersions Catalog = Load();
        public string Stable { get; set; }
        public string Experimental { get; set; }
        public LarpVersion[] Versions { get; set; }

        internal LarpVersion Latest { get { return Versions.Single(version => version.Tag == Stable); } }
        internal LarpVersion ExperimentBase { get { return Versions.Single(version => version.Tag == Experimental); } }

        private static LarpVersions Load()
        {
            using (var reader = new StreamReader(typeof(LarpVersions).Assembly.GetManifestResourceStream("LauncherLarp.versions.json")))
                return new JavaScriptSerializer().Deserialize<LarpVersions>(reader.ReadToEnd());
        }
    }
}
