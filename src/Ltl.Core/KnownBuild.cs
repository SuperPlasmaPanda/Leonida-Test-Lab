// A build the BUILD menu lists (Data.KnownBuilds).
namespace Ltl
{
    public class KnownBuild
    {
        public string Name { get; set; } public string Label { get; set; } public string Info { get; set; }
        public string Dir { get; set; } public string Exe { get; set; } public string Args { get; set; } public string[] Settings { get; set; }
        public string Folder { get; set; }   // (its own folder's name: the shader cache is kept under it)
        public bool Source { get; set; }   // (a second folder of a build, its source tree: listed last, dimmed)
        public string Title => U.Pretty(Name)[0]; public string Version => U.Pretty(Name)[1];
        public double Dim => Source ? 0.55 : 1;
        public bool New { get; set; } public string Tip => Name + (string.IsNullOrEmpty(Info) ? "" : "\n" + Info);
        public override string ToString() => Name;
    }
}
