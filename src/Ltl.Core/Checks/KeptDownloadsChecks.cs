// Checks of the kept downloads (KeptDownloads.cs), in a folder of their own: a build is added from a packed file, deleted, and put back
// from the kept one by the same steps a person's build goes through. Run by --selftest and --regression.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace Ltl
{
    static class KeptDownloadsChecks
    {
        static void Must(bool ok, string what) { if (!ok) throw new Exception(what); }

        // kept, builds and the files to add, with Settings.txt of its own; all gone afterwards
        static void InFolder(Action<string> work)
        {
            var root = Path.Combine(Path.GetTempPath(), "ltl-kept-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(Path.Combine(root, "Builds")); var cfg = Lab.CfgFile;
            KeptDownloads.FolderForChecks = Path.Combine(root, "Kept downloads"); Lab.CfgFile = Path.Combine(root, "Settings.txt");
            try { work(root); } finally { KeptDownloads.FolderForChecks = null; Lab.CfgFile = cfg; Directory.Delete(root, true); }
        }
        static string Zip(string root, string name, string says)
        {
            var from = Path.Combine(root, "from-" + Guid.NewGuid().ToString("N"), "game"); Directory.CreateDirectory(from); File.WriteAllText(Path.Combine(from, "readme.txt"), says);
            var zip = Path.Combine(root, name); ZipFile.CreateFromDirectory(Path.GetDirectoryName(from), zip); return zip;
        }

        internal static void Run(Action<string, Action> step)
        {
            step("a build's download is kept, and the build put back from it once its own file is gone", () => InFolder(root =>
            {
                string zip = Zip(root, "Some Game #1 50%.zip", "one"), dest = Path.Combine(root, "Builds", "some-game"), status = Path.Combine(root, "status.txt"); var bytes = File.ReadAllBytes(zip);
                Runner.FetchForChecks(zip, dest, status); var k = KeptDownloads.All().Single();
                Must(k.Build == "some-game" && k.Link == zip && k.Compile && Path.GetFileName(k.File) == Path.GetFileName(zip) && File.ReadAllBytes(k.File).SequenceEqual(bytes) && File.Exists(zip), "kept as " + k.File);
                Must(Data.NameFrom(k.File) == "some-game" && AddBuildSays.Of(k.File, new List<KnownBuild>()).StartsWith("The download kept on "), "Add a build says: " + AddBuildSays.Of(k.File, new List<KnownBuild>()));
                Directory.Delete(dest, true); File.Delete(zip); Runner.FetchForChecks(k.File, dest, status);
                Must(File.ReadAllText(Path.Combine(dest, "readme.txt")) == "one" && U.Lines(Path.Combine(dest, "downloaded-from.txt")).Contains("link: " + zip), "not put back as it was");
                Must(KeptDownloads.All().Count == 1 && File.ReadAllBytes(k.File).SequenceEqual(bytes), "putting it back changed what is kept");
                Must(!Directory.GetDirectories(Path.Combine(root, "Builds"), "_download-*").Any(), "a download was left beside the build");
            }));
            step("another version of a build is kept beside the first, the same file only once, and none when it is turned off", () => InFolder(root =>
            {
                void Keep(string file, string commit = "") => KeptDownloads.Keep(file, false, Path.GetFileName(file), "b", "https://x/y", commit, false, s => { });
                string one = Zip(root, "one.zip", "one"), two = Zip(root, "two.zip", "two, longer"); Keep(one); Keep(one); Must(KeptDownloads.All().Count == 1, "the same file twice"); Keep(two); Must(KeptDownloads.All().Count == 2 && KeptDownloads.All().All(k => k.Build == "b"), "the second version");
                Keep(one, "abc"); Must(KeptDownloads.All().Count == 2, "a file that is there already, by its contents"); var three = Zip(root, "three.zip", "three, the longest"); Keep(three, "def"); Keep(Zip(root, "again.zip", "the same code, packed again"), "def"); Must(KeptDownloads.All().Count == 3, "the same commit twice");
                Lab.Set("KeepDownloads", "0"); Keep(Zip(root, "off.zip", "four, longer than any other")); Must(KeptDownloads.All().Count == 3, "kept though turned off");
            }));
            step("a download over the limit is not kept, nothing that is kept goes for it, and Settings says why", () => InFolder(root =>
            {
                var small = Zip(root, "small.zip", "x"); KeptDownloads.Keep(small, false, "small.zip", "small", "l", "", false, s => { }); Lab.Set("KeepDownloadsGB", "1");
                var big = Path.Combine(root, "big.zip"); using (var f = File.Create(big)) { if (OperatingSystem.IsWindows()) return; f.SetLength((1L << 30) + 1); }   // (an empty stretch takes no room on Linux, but does on Windows)
                var said = ""; KeptDownloads.Keep(big, true, "big.zip", "big", "l", "", false, s => said = s);
                Must(KeptDownloads.All().Single().Build == "small" && File.Exists(big) && said.Contains("over their limit of 1 GB") && KeptDownloads.Status().Contains("big, because"), said + " / " + KeptDownloads.Status());
                KeptDownloads.Keep(Zip(root, "next.zip", "yy"), true, "next.zip", "next", "l", "", false, s => { }); Must(KeptDownloads.All().Count == 2 && !KeptDownloads.Status().Contains("not kept"), "after one that fits: " + KeptDownloads.Status());
                Must(!Directory.GetDirectories(KeptDownloads.Folder, "_part-*").Any(), "a half one was left");
            }));
            step("source code that is no single file is kept as a .zip of all of it", () => InFolder(root =>
            {
                var tree = Path.Combine(root, "tree"); Directory.CreateDirectory(Path.Combine(tree, "src", "nested")); File.WriteAllText(Path.Combine(tree, "src", "nested", "a.rs"), "code");
                var zip = KeptDownloads.Pack(tree, Path.Combine(root, "keep.zip"), "b", s => { }); KeptDownloads.Keep(zip, true, "b.zip", "b", "https://x/y", "abc", true, s => { }); var into = Path.Combine(root, "into"); ZipFile.ExtractToDirectory(KeptDownloads.All().Single().File, into);
                Must(File.ReadAllText(Path.Combine(into, "src", "nested", "a.rs")) == "code" && !File.Exists(zip), "not all of it");
                Lab.Set("KeepDownloads", "0"); Must(KeptDownloads.Pack(tree, Path.Combine(root, "off.zip"), "b", s => { }) == null && !File.Exists(Path.Combine(root, "off.zip")), "packed though turned off");
            }));
            step("a kept file's name comes from its link, and a commit's source code gets the build's", () =>
            {
                foreach (var (from, want) in new[] { ("https://x.y/o/r/releases/download/v1/My%20Game.zip?a=1", "My Game.zip"), ("https://codeload.github.com/o/r/zip/0123abcd", "b.zip"), (Path.Combine(Path.GetTempPath(), "a b.zip"), "a b.zip") })
                    Must(KeptDownloads.NameOf(from, "b", BuildFile.Kind.Zip) == want, from + " gives " + KeptDownloads.NameOf(from, "b", BuildFile.Kind.Zip));
            });
        }
    }
}
